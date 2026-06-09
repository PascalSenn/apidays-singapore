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

        var chunks = SchemaSliceChunker.Build(schema, includeElements: options.CompactionEnabled);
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
            MaxQueryLength = options.MaxQueryLength,
            Dimensions = options.Dimensions,
            TypesTopK = options.TypesTopK,
            KneedleSensitivity = options.KneedleSensitivity,
            PerVariantBudget = options.PerVariantBudget,
            ParentCosBlend = options.ParentCosBlend,
            MaxExpandedTypes = options.MaxExpandedTypes,
            RelevanceFloor = options.RelevanceFloor,
            MergeMaxVariants = options.MergeMaxVariants,
            MaxPathsPerType = options.MaxPathsPerType,
            MaxDepth = options.MaxDepth,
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
            embeddingMaps.Elements,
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

    /// <summary>
    /// Slice for one or more queries. Each query is embedded and run through the
    /// strategy independently (a separate cosine search); the selected coordinates
    /// are unioned and rendered as a single schema. Element-compaction relevance is
    /// the max over the queries, so a sub-element relevant to ANY query survives.
    /// </summary>
    public async Task<SliceResult> SliceAsync(
        ISchemaDefinition schema,
        IReadOnlyList<string> queries,
        CancellationToken ct,
        bool includeDescriptions = false,
        int? budgetOverride = null,
        bool? compactOverride = null)
    {
        var options = _optionsMonitor.CurrentValue;

        var normalized = new List<string>(queries.Count);
        foreach (var raw in queries)
        {
            var q = NormalizeQuery(raw);
            if (q.Length > options.MaxQueryLength)
            {
                throw new SearchQueryTooLargeException();
            }
            if (q.Length > 0)
            {
                normalized.Add(q);
            }
        }

        if (normalized.Count == 0)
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
                .GenerateAsync(normalized, cancellationToken: ct)
                .ConfigureAwait(false);
        }
        catch
        {
            return new SliceResult(
                SchemaDescriptionStripper.ToSdl(schema, includeDescriptions), "embed-failed", [], 0);
        }

        var vectors = new ReadOnlyMemory<float>[normalized.Count];
        for (var i = 0; i < normalized.Count; i++)
        {
            vectors[i] = queryEmbeddings[i].Vector;
        }

        var config = new SeededTypeTreeConfig
        {
            TypesTopK = options.TypesTopK,
            KneedleSensitivity = options.KneedleSensitivity,
            PerVariantBudget = budgetOverride is > 0 ? budgetOverride.Value : options.PerVariantBudget,
            ParentCosBlend = options.ParentCosBlend,
            MaxExpandedTypes = options.MaxExpandedTypes,
            RelevanceFloor = options.RelevanceFloor,
            MergeMaxVariants = options.MergeMaxVariants,
            PathsMaxPerType = options.MaxPathsPerType,
            PathsMaxDepth = options.MaxDepth,
        };

        // Max-signal merge: a single coherent expansion where each field's cosine
        // is the max over the queries — the shared structural breadth is paid once
        // rather than per query. (Slicing each then unioning costs ~2× the tokens.)
        var strategyResult = SeededTypeTreeStrategy.Run(snapshot, normalized, vectors, config);

        SliceCompaction? compaction = null;
        // Only compact when the element axis was actually indexed.
        if ((compactOverride ?? options.CompactionEnabled) && snapshot.ElementEmbeddings.Count > 0)
        {
            compaction = new SliceCompaction
            {
                // An element is kept if it is relevant to ANY of the queries.
                Relevance = key =>
                {
                    var max = -1f;
                    foreach (var v in vectors)
                    {
                        var rel = snapshot.ElementRelevance(v, key);
                        if (rel > max)
                        {
                            max = rel;
                        }
                    }
                    return max;
                },
                ArgFloor = options.ArgFloor,
                InputFloor = options.InputFloor,
                EnumFloor = options.EnumFloor,
            };
        }

        var result = RenderSlice(
            snapshot,
            strategyResult.SelectedCoordinates,
            strategyResult.SeedCount,
            strategyResult.Diagnostics,
            includeDescriptions,
            compaction);
        LogDiagnostics(string.Join(" | ", normalized), result);
        return result;
    }

    private void LogDiagnostics(string query, SliceResult result)
    {
        if (!_logger.IsEnabled(LogLevel.Information) || result.Diagnostics is null)
        {
            return;
        }
        var d = result.Diagnostics;
        var winner = d.Variants.FirstOrDefault(v => v.MergeDecision == "winner");
        var mergedCount = d.Variants.Count(v => v.MergeDecision == "merged");

        _logger.LogInformation(
            "schema-slice query={Query} mode={Mode} anchors={Anchors} winner={Winner} merged={Merged} roots={Roots}",
            query,
            result.Mode,
            d.Variants.Count,
            winner?.Anchor ?? "(none)",
            mergedCount,
            string.Join(",", result.Roots));

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            foreach (var v in d.Variants)
            {
                _logger.LogDebug(
                    "schema-slice variant anchor={Anchor} typeCos={TypeCos:F3} score={Score:F3} picks={Picks} coords={Coords} decision={Decision}",
                    v.Anchor, v.AnchorTypeCos, v.Score, v.NumPicked, v.CoordCount, v.MergeDecision);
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
        bool includeDescriptions = false,
        SliceCompaction? compaction = null)
    {
        config ??= new SeededTypeTreeConfig();
        var strategyResult = SeededTypeTreeStrategy.Run(snapshot, query, queryEmbedding, config);
        return RenderSlice(
            snapshot,
            strategyResult.SelectedCoordinates,
            strategyResult.SeedCount,
            strategyResult.Diagnostics,
            includeDescriptions,
            compaction);
    }

    /// <summary>
    /// Render a final coordinate set (from one or several queries) into an SDL
    /// slice. Coordinate-driven: every type is pruned to its selected fields,
    /// referenced types leaf-completed for validity. No transitive forward walk.
    /// </summary>
    private static SliceResult RenderSlice(
        SchemaSliceIndexSnapshot snapshot,
        IReadOnlyCollection<string> selectedCoordinates,
        int hitCount,
        SliceDiagnostics? diagnostics,
        bool includeDescriptions,
        SliceCompaction? compaction)
    {
        // Determine which Query.* root fields are present.
        var rootFieldNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var coord in selectedCoordinates)
        {
            var dot = coord.IndexOf('.');
            if (dot < 0)
            {
                continue;
            }
            if (!string.Equals(coord[..dot], snapshot.QueryRoot, StringComparison.Ordinal))
            {
                continue;
            }
            rootFieldNames.Add(coord[(dot + 1)..]);
        }

        if (rootFieldNames.Count == 0)
        {
            // No root field — fall back to schema as-is so the caller can decide.
            var fallback = SchemaDescriptionStripper.Strip(
                snapshot.ParsedDocument.Value, stripDescriptions: !includeDescriptions);
            return new SliceResult(fallback.ToString(true), "no-hits", [], hitCount, diagnostics);
        }

        var rootCoords = rootFieldNames
            .Select(f => $"{snapshot.QueryRoot}.{f}")
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();

        var rewriter = new SchemaSliceRewriter(
            selectedCoordinates: selectedCoordinates,
            queryTypeName: snapshot.QueryRoot,
            mutationTypeName: snapshot.MutationRoot,
            subscriptionTypeName: snapshot.SubscriptionRoot,
            compaction: compaction);

        var rewritten = SchemaDescriptionStripper.Strip(
            rewriter.Rewrite(snapshot.ParsedDocument.Value), stripDescriptions: !includeDescriptions);
        return new SliceResult(rewritten.ToString(true), "sliced", rootCoords, hitCount, diagnostics);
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
        //   Drives the per-variant field cosine (and the pure-kNN baseline).
        // - typeEmbeddings: Type records, keyed by type name. Load-bearing for the
        //   per-type-variant strategy: feeds TypeIndex's RRF cosine channel, the
        //   parent-cos blend (effCos), and the relevance-gated merge floor.
        var coordinateEmbeddings = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        var typeEmbeddings = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        // - elementEmbeddings: Argument / input-field / enum-value records, keyed by
        //   arg:/in:/enum: element keys. Drives cosine-aware render compaction.
        var elementEmbeddings = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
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
                case "Element":
                    elementEmbeddings[record.Coordinate] = record.Embedding;
                    break;
            }
        }
        return new EmbeddingMaps(coordinateEmbeddings, typeEmbeddings, elementEmbeddings);
    }

    private readonly record struct EmbeddingMaps(
        Dictionary<string, ReadOnlyMemory<float>> Coordinates,
        Dictionary<string, ReadOnlyMemory<float>> Types,
        Dictionary<string, ReadOnlyMemory<float>> Elements);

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
