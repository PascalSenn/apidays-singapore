using System.Collections.Frozen;
using HotChocolate.Language;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;

namespace HotChocolate.SemanticSearch;

internal sealed class SchemaSliceProvider(
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    VectorStore vectorStore,
    IOptionsMonitor<SchemaSliceOptions> optionsMonitor,
    ILogger<SchemaSliceProvider>? logger = null)
{
    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator =
        embeddingGenerator ?? throw new ArgumentNullException(nameof(embeddingGenerator));
    private readonly VectorStore _vectorStore =
        vectorStore ?? throw new ArgumentNullException(nameof(vectorStore));
    private readonly IOptionsMonitor<SchemaSliceOptions> _optionsMonitor =
        optionsMonitor ?? throw new ArgumentNullException(nameof(optionsMonitor));
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;
    private volatile SchemaSliceIndexSnapshot? _snapshot;

    internal SchemaSliceIndexSnapshot? Snapshot => _snapshot;

    public async Task EnsureIndexAsync(ISchemaDefinition schema, CancellationToken ct)
    {
        var options = _optionsMonitor.CurrentValue;
        var fingerprint = SchemaFingerprinter.ComputeFingerprint(schema);

        if (string.Equals(_snapshot?.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            return;
        }

        var warmupStarted = DateTimeOffset.UtcNow;
        _logger.LogInformation(
            "schema-slice warmup starting (fingerprint={Fingerprint})", fingerprint);

        var chunks = SchemaSliceChunker.Build(schema);
        var dims = options.Dimensions;
        var collectionName = $"hc_schema_slice__{dims}";

        var definition = new VectorStoreCollectionDefinition
        {
            Properties =
            [
                new VectorStoreKeyProperty("Id", typeof(string)),
                new VectorStoreDataProperty("Fingerprint", typeof(string)) { IsIndexed = true },
                new VectorStoreDataProperty("Kind", typeof(string)) { IsIndexed = true },
                new VectorStoreDataProperty("ParentTypeName", typeof(string)) { IsIndexed = true },
                new VectorStoreDataProperty("IsRootChild", typeof(bool)) { IsIndexed = true },
                new VectorStoreDataProperty("Coordinate", typeof(string)),
                new VectorStoreDataProperty("Text", typeof(string)),
                new VectorStoreDataProperty("TextHash", typeof(string)),
                new VectorStoreVectorProperty("Embedding", typeof(ReadOnlyMemory<float>), dims),
            ],
        };

        var collection = _vectorStore.GetCollection<string, SchemaSliceEmbeddingRecord>(
            collectionName,
            definition);
        await collection.EnsureCollectionExistsAsync(ct).ConfigureAwait(false);

        var embeddingMaps = await UpsertChunksAsync(
            collection, chunks.Documents, fingerprint, options, ct)
            .ConfigureAwait(false);

        var anchors = SchemaForwardWalker.ComputeAnchors(schema);

        var queryRoot = schema.QueryType.Name;
        var mutationRoot = schema.MutationType?.Name;
        var subscriptionRoot = schema.SubscriptionType?.Name;

        var rootTypeNames = new HashSet<string>(StringComparer.Ordinal) { queryRoot };
        if (mutationRoot is not null)
        {
            rootTypeNames.Add(mutationRoot);
        }
        if (subscriptionRoot is not null)
        {
            rootTypeNames.Add(subscriptionRoot);
        }

        var rootPreference = new List<string> { queryRoot };
        if (subscriptionRoot is not null)
        {
            rootPreference.Add(subscriptionRoot);
        }
        if (mutationRoot is not null)
        {
            rootPreference.Add(mutationRoot);
        }

        var frozenCoordToParent = chunks.CoordinateToParent
            .ToFrozenDictionary(StringComparer.Ordinal);

        var frozenTypeToFields = chunks.TypeToFields.ToFrozenDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.ToFrozenSet(StringComparer.Ordinal),
            StringComparer.Ordinal);

        var frozenReverseMap = chunks.ReverseMap.ToFrozenDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.ToArray(),
            StringComparer.Ordinal);

        var frozenOptions = new SchemaSliceOptions
        {
            K = options.K,
            MaxRootFields = options.MaxRootFields,
            MaxQueryLength = options.MaxQueryLength,
            MinAbsoluteScore = options.MinAbsoluteScore,
            MinRelativeScore = options.MinRelativeScore,
            Dimensions = options.Dimensions,
            BatchSize = options.BatchSize,
            MaxConcurrency = options.MaxConcurrency,
            WarmupTimeout = options.WarmupTimeout,
            FailExecutorOnWarmupError = options.FailExecutorOnWarmupError,
        };

        var schemaString = schema.ToString();
        var parsedDoc = new Lazy<DocumentNode>(() => Utf8GraphQLParser.Parse(schemaString));

        var newSnapshot = new SchemaSliceIndexSnapshot(
            fingerprint,
            collection,
            parsedDoc,
            rootTypeNames.ToFrozenSet(StringComparer.Ordinal),
            rootPreference,
            queryRoot,
            mutationRoot,
            subscriptionRoot,
            frozenCoordToParent,
            frozenTypeToFields,
            anchors.TypeAnchors,
            anchors.CoordinateAnchors,
            frozenReverseMap,
            chunks.Edges,
            chunks.TypeKindByName,
            chunks.TypeDescriptions,
            chunks.FieldDescriptions,
            embeddingMaps.Coordinates,
            embeddingMaps.Types,
            frozenOptions);

        var old = Interlocked.Exchange(ref _snapshot, newSnapshot);
        if (old is not null)
        {
            _ = DisposeAfterGraceAsync(old, TimeSpan.FromSeconds(30));
        }

        _logger.LogInformation(
            "schema-slice warmup completed in {Elapsed:mm\\:ss} (fingerprint={Fingerprint}, types={Types}, coords={Coords})",
            DateTimeOffset.UtcNow - warmupStarted,
            fingerprint,
            embeddingMaps.Types.Count,
            embeddingMaps.Coordinates.Count);
    }

    public async Task<SliceResult> SliceAsync(
        ISchemaDefinition schema,
        string query,
        CancellationToken ct,
        float? minScore = null,
        int? budgetOverride = null,
        bool includeDescriptions = false)
    {
        query = NormalizeQuery(query);

        var options = _optionsMonitor.CurrentValue;
        if (query.Length > options.MaxQueryLength)
        {
            throw new SearchQueryTooLargeException();
        }

        if (query.Length == 0)
        {
            return new SliceResult(
                SchemaDescriptionStripper.ToSdl(schema, includeDescriptions), "full", [], 0);
        }

        var fingerprint = SchemaFingerprinter.ComputeFingerprint(schema);
        var snapshot = _snapshot;
        if (snapshot is null
            || !string.Equals(snapshot.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            return new SliceResult(
                SchemaDescriptionStripper.ToSdl(schema, includeDescriptions), "warming", [], 0);
        }

        GeneratedEmbeddings<Embedding<float>> queryEmbeddings;
        try
        {
            queryEmbeddings = await _embeddingGenerator
                .GenerateAsync([query], cancellationToken: ct)
                .ConfigureAwait(false);
        }
        catch
        {
            return new SliceResult(
                SchemaDescriptionStripper.ToSdl(schema, includeDescriptions), "embed-failed", [], 0);
        }

        var queryVector = queryEmbeddings[0].Vector;

        var effectiveBudget = budgetOverride is > 0
            ? budgetOverride.Value
            : options.PerVariantBudget;

        var config = new SeededTypeTreeConfig
        {
            PerVariantBudget = effectiveBudget,
            TypesTopK = options.TypesTopK,
            ParentCosBlend = options.ParentCosBlend,
            MaxExpandedTypes = options.MaxExpandedTypes,
            RelevanceFloor = options.RelevanceFloor,
            MaxOverlap = options.MaxOverlap,
            MergeMaxVariants = options.MergeMaxVariants,
        };
        var result = SliceWithSnapshot(snapshot, query, queryVector, config, includeDescriptions);
        LogDiagnostics(query, effectiveBudget, result);
        return result;
    }

    private void LogDiagnostics(string query, int budget, SliceResult result)
    {
        if (!_logger.IsEnabled(LogLevel.Information) || result.Diagnostics is null)
        {
            return;
        }
        var d = result.Diagnostics;
        var winner = d.Variants.FirstOrDefault(v => v.MergeDecision == "winner");
        var mergedCount = d.Variants.Count(v => v.MergeDecision == "merged");

        _logger.LogInformation(
            "schema-slice query={Query} mode={Mode} budget={Budget} variants={VariantCount} winner={Winner} merged={Merged} roots={Roots}",
            query,
            result.Mode,
            budget,
            d.Variants.Count,
            winner?.Anchor ?? "(none)",
            mergedCount,
            string.Join(",", result.Roots));

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            foreach (var v in d.Variants)
            {
                _logger.LogDebug(
                    "schema-slice variant anchor={Anchor} typeCos={TypeCos:F3} score={Score:F3} picks={Picks} coords={Coords} decision={Decision} jaccard={Jaccard:F2}",
                    v.Anchor, v.AnchorTypeCos, v.Score, v.NumPicked, v.CoordCount, v.MergeDecision, v.JaccardWithMerged);
                foreach (var p in v.Picks)
                {
                    _logger.LogDebug(
                        "schema-slice   pick {Decision} coord={Coord} score={Score:F3} cost={Cost:F1} eff={Eff:F3}",
                        p.Decision, p.Coord, p.Score, p.Cost, p.Efficiency);
                }
            }
        }
    }

    /// <summary>
    /// Pure, deterministic slice execution against an already-warm snapshot.
    /// Exposed for tests that provide a recorded query embedding.
    /// </summary>
    internal static SliceResult SliceWithSnapshot(
        SchemaSliceIndexSnapshot snapshot,
        string query,
        ReadOnlyMemory<float> queryEmbedding,
        SeededTypeTreeConfig? config = null,
        bool includeDescriptions = false)
    {
        config ??= new SeededTypeTreeConfig();
        var strategyResult = SeededTypeTreeStrategy.Run(snapshot, query, queryEmbedding, config);

        // Determine which Query.* root fields the strategy selected.
        var rootFieldNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var coord in strategyResult.SelectedCoordinates)
        {
            var dot = coord.IndexOf('.');
            if (dot < 0)
            {
                continue;
            }
            var parent = coord[..dot];
            if (!string.Equals(parent, snapshot.QueryRoot, StringComparison.Ordinal))
            {
                continue;
            }
            rootFieldNames.Add(coord[(dot + 1)..]);
        }

        if (rootFieldNames.Count == 0)
        {
            // No root field — fall back to schema as-is so the caller can decide.
            var fallback = snapshot.ParsedDocument.Value;
            if (!includeDescriptions)
            {
                fallback = SchemaDescriptionStripper.Strip(fallback);
            }
            return new SliceResult(fallback.ToString(true), "no-hits", [], 0, strategyResult.Diagnostics);
        }

        var rootCoords = rootFieldNames
            .Select(f => $"{snapshot.QueryRoot}.{f}")
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();

        // Forward-closure over the picked root fields plus any other anchor types
        // surfaced by the strategy (so the rewriter keeps the surrounding types).
        var rootFieldList = rootFieldNames.OrderBy(s => s, StringComparer.Ordinal).ToList();
        var closure = ComputeReachableTypes(snapshot, rootFieldList, strategyResult.SelectedCoordinates);

        var rewriter = new SchemaSliceRewriter(
            queryFieldsToKeep: rootFieldNames,
            reachableTypes: closure,
            usedDirectiveNames: new HashSet<string>(StringComparer.Ordinal),
            queryTypeName: snapshot.QueryRoot,
            mutationTypeName: snapshot.MutationRoot,
            subscriptionTypeName: snapshot.SubscriptionRoot);

        var rewritten = rewriter.Rewrite(snapshot.ParsedDocument.Value);
        if (!includeDescriptions)
        {
            rewritten = SchemaDescriptionStripper.Strip(rewritten);
        }
        var sdl = rewritten.ToString(true);
        return new SliceResult(sdl, "sliced", rootCoords, strategyResult.SeedCount, strategyResult.Diagnostics);
    }

    private static HashSet<string> ComputeReachableTypes(
        SchemaSliceIndexSnapshot snapshot,
        IReadOnlyList<string> rootFieldNames,
        IReadOnlyList<string> selectedCoords)
    {
        // BFS forward over the edge graph from the chosen root fields, gathering
        // every type touched. Augment with types touched by selected coordinates
        // (parent + return type) so we never drop a type the strategy explicitly
        // chose.
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();

        foreach (var rootField in rootFieldNames)
        {
            var coord = $"{snapshot.QueryRoot}.{rootField}";
            if (snapshot.Edges.TryGetValue(coord, out var edge))
            {
                EnqueueType(edge.ReturnType, snapshot, reachable, queue);
            }
        }

        foreach (var coord in selectedCoords)
        {
            if (snapshot.Edges.TryGetValue(coord, out var edge))
            {
                EnqueueType(edge.Parent, snapshot, reachable, queue);
                EnqueueType(edge.ReturnType, snapshot, reachable, queue);
            }
        }

        while (queue.Count > 0)
        {
            var typeName = queue.Dequeue();
            if (!snapshot.TypeToFields.TryGetValue(typeName, out var fields))
            {
                continue;
            }
            foreach (var coord in fields)
            {
                if (!snapshot.Edges.TryGetValue(coord, out var edge))
                {
                    continue;
                }
                EnqueueType(edge.ReturnType, snapshot, reachable, queue);
            }
        }

        return reachable;
    }

    private static void EnqueueType(
        string typeName,
        SchemaSliceIndexSnapshot snapshot,
        HashSet<string> reachable,
        Queue<string> queue)
    {
        if (string.IsNullOrEmpty(typeName))
        {
            return;
        }
        if (snapshot.RootTypeNames.Contains(typeName)
            && !string.Equals(typeName, snapshot.QueryRoot, StringComparison.Ordinal))
        {
            // Skip mutation / subscription roots — they are intentionally pruned.
            return;
        }
        if (!reachable.Add(typeName))
        {
            return;
        }
        if (!snapshot.TypeKindByName.TryGetValue(typeName, out var kind))
        {
            return;
        }
        if (kind is SemanticTypeKind.Scalar)
        {
            return;
        }
        // Already a known type — enqueue for further expansion of its fields.
        if (snapshot.TypeToFields.ContainsKey(typeName))
        {
            queue.Enqueue(typeName);
        }
    }

    private async Task<EmbeddingMaps> UpsertChunksAsync(
        VectorStoreCollection<string, SchemaSliceEmbeddingRecord> collection,
        IReadOnlyList<SliceChunkDocument> documents,
        string fingerprint,
        SchemaSliceOptions options,
        CancellationToken ct)
    {
        var chunks = documents
            .Select(d => new ChunkWork(
                Id: SchemaSliceChunker.BuildChunkId(d),
                Document: d,
                TextHash: SchemaChunkTextBuilder.ComputeTextHash(d.Text)))
            .ToList();

        var existingRecords = new Dictionary<string, SchemaSliceEmbeddingRecord>(StringComparer.Ordinal);
        var ids = chunks.Select(c => c.Id).ToArray();
        await foreach (var existing in collection.GetAsync(ids, cancellationToken: ct).ConfigureAwait(false))
        {
            existingRecords[existing.Id] = existing;
        }

        var toReuse = new List<SchemaSliceEmbeddingRecord>();
        var toEmbed = new List<ChunkWork>();
        foreach (var chunk in chunks)
        {
            if (existingRecords.TryGetValue(chunk.Id, out var existing)
                && string.Equals(existing.TextHash, chunk.TextHash, StringComparison.Ordinal))
            {
                toReuse.Add(new SchemaSliceEmbeddingRecord
                {
                    Id = existing.Id,
                    Fingerprint = fingerprint,
                    Kind = existing.Kind,
                    ParentTypeName = existing.ParentTypeName,
                    IsRootChild = existing.IsRootChild,
                    Coordinate = existing.Coordinate,
                    Text = existing.Text,
                    TextHash = existing.TextHash,
                    Embedding = existing.Embedding,
                });
            }
            else
            {
                toEmbed.Add(chunk);
            }
        }

        if (toReuse.Count > 0)
        {
            await collection.UpsertAsync(toReuse, ct).ConfigureAwait(false);
        }

        _logger.LogInformation(
            "schema-slice warmup: {Total} chunks total, {Reused} reused (text unchanged), {ToEmbed} need embedding (batch={Batch}, concurrency={Concurrency})",
            chunks.Count, toReuse.Count, toEmbed.Count, options.BatchSize, options.MaxConcurrency);

        var newRecords = new List<SchemaSliceEmbeddingRecord>(toEmbed.Count);
        if (toEmbed.Count > 0)
        {
            var semaphore = new SemaphoreSlim(options.MaxConcurrency);
            var tasks = new List<Task<List<SchemaSliceEmbeddingRecord>>>();
            var totalBatches = (toEmbed.Count + options.BatchSize - 1) / options.BatchSize;
            var completedBatches = 0;
            var embeddedSoFar = 0;
            var startedAt = DateTimeOffset.UtcNow;

            foreach (var batch in Chunk(toEmbed, options.BatchSize))
            {
                await semaphore.WaitAsync(ct).ConfigureAwait(false);

                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        var texts = batch.Select(c => c.Document.Text).ToList();
                        var embeddings = await _embeddingGenerator
                            .GenerateAsync(texts, cancellationToken: ct)
                            .ConfigureAwait(false);

                        var records = batch
                            .Zip(embeddings, (chunk, emb) => new SchemaSliceEmbeddingRecord
                            {
                                Id = chunk.Id,
                                Fingerprint = fingerprint,
                                Kind = chunk.Document.Kind,
                                ParentTypeName = chunk.Document.ParentTypeName,
                                IsRootChild = chunk.Document.IsRootChild,
                                Coordinate = chunk.Document.Coordinate,
                                Text = chunk.Document.Text,
                                TextHash = chunk.TextHash,
                                Embedding = emb.Vector,
                            })
                            .ToList();

                        var done = Interlocked.Increment(ref completedBatches);
                        var embedded = Interlocked.Add(ref embeddedSoFar, batch.Count);
                        var pct = toEmbed.Count == 0 ? 100 : embedded * 100 / toEmbed.Count;
                        var elapsed = DateTimeOffset.UtcNow - startedAt;
                        var eta = embedded == 0
                            ? "?"
                            : TimeSpan.FromTicks(elapsed.Ticks * (toEmbed.Count - embedded) / Math.Max(embedded, 1))
                                .ToString(@"mm\:ss");
                        _logger.LogInformation(
                            "schema-slice warmup: batch {Done}/{Total} ({Embedded}/{ToEmbed} chunks, {Pct}%, elapsed {Elapsed:mm\\:ss}, eta {Eta})",
                            done, totalBatches, embedded, toEmbed.Count, pct, elapsed, eta);

                        await collection.UpsertAsync(records, ct).ConfigureAwait(false);
                        return records;
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                }, ct));
            }

            var batchResults = await Task.WhenAll(tasks).ConfigureAwait(false);
            foreach (var batchRecords in batchResults)
            {
                newRecords.AddRange(batchRecords);
            }
        }

        var liveIds = new HashSet<string>(chunks.Select(c => c.Id), StringComparer.Ordinal);
        var orphaned = new List<string>();
        await foreach (var record in collection
            .GetAsync(r => r.Fingerprint != fingerprint, int.MaxValue, cancellationToken: ct)
            .ConfigureAwait(false))
        {
            if (!liveIds.Contains(record.Id))
            {
                orphaned.Add(record.Id);
            }
        }

        if (orphaned.Count > 0)
        {
            await collection.DeleteAsync(orphaned, ct).ConfigureAwait(false);
        }

        // Build in-memory embedding maps.
        // - coordinateEmbeddings: Field / InputField records, keyed by coordinate.
        //   Used by the strategy's field-level cosine.
        // - typeEmbeddings: Type records, keyed by type name (Coordinate == type name
        //   for Type chunks). Used by TypeIndex's type-level cosine channel — without
        //   this, type retrieval falls back to BM25+trigram only and natural-language
        //   queries get drowned in stop-word matches.
        var coordinateEmbeddings = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        var typeEmbeddings = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        foreach (var record in toReuse.Concat(newRecords))
        {
            switch (record.Kind)
            {
                case "Field":
                case "InputField":
                    coordinateEmbeddings[record.Coordinate] = record.Embedding;
                    break;
                case "Type":
                    typeEmbeddings[record.Coordinate] = record.Embedding;
                    break;
            }
        }
        return new EmbeddingMaps(coordinateEmbeddings, typeEmbeddings);
    }

    private readonly record struct EmbeddingMaps(
        Dictionary<string, ReadOnlyMemory<float>> Coordinates,
        Dictionary<string, ReadOnlyMemory<float>> Types);

    private static string NormalizeQuery(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return string.Empty;
        }

        var span = query.AsSpan().Trim();
        return string.Join(' ', span.ToString().Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries));
    }

    private static async Task DisposeAfterGraceAsync(SchemaSliceIndexSnapshot snapshot, TimeSpan grace)
    {
        await Task.Delay(grace).ConfigureAwait(false);
        snapshot.Dispose();
    }

    private static IEnumerable<List<T>> Chunk<T>(List<T> source, int size)
    {
        for (var i = 0; i < source.Count; i += size)
        {
            yield return source.GetRange(i, Math.Min(size, source.Count - i));
        }
    }

    private readonly record struct ChunkWork(
        string Id,
        SliceChunkDocument Document,
        string TextHash);
}
