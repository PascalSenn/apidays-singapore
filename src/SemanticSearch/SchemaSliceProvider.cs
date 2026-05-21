using System.Collections.Frozen;
using HotChocolate.Language;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;

namespace HotChocolate.SemanticSearch;

internal sealed class SchemaSliceProvider(
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    VectorStore vectorStore,
    IOptionsMonitor<SchemaSliceOptions> optionsMonitor)
{
    private const int MaxPaths = 5;

    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator =
        embeddingGenerator ?? throw new ArgumentNullException(nameof(embeddingGenerator));
    private readonly VectorStore _vectorStore =
        vectorStore ?? throw new ArgumentNullException(nameof(vectorStore));
    private readonly IOptionsMonitor<SchemaSliceOptions> _optionsMonitor =
        optionsMonitor ?? throw new ArgumentNullException(nameof(optionsMonitor));
    private volatile SchemaSliceIndexSnapshot? _snapshot;

    public async Task EnsureIndexAsync(ISchemaDefinition schema, CancellationToken ct)
    {
        var options = _optionsMonitor.CurrentValue;
        var fingerprint = SchemaFingerprinter.ComputeFingerprint(schema);

        if (string.Equals(_snapshot?.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            return;
        }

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

        await UpsertChunksAsync(collection, chunks.Documents, fingerprint, options, ct)
            .ConfigureAwait(false);

        var anchors = SchemaForwardWalker.ComputeAnchors(schema);

        var rootTypeNames = new HashSet<string>(StringComparer.Ordinal) { schema.QueryType.Name };
        if (schema.MutationType is not null)
        {
            rootTypeNames.Add(schema.MutationType.Name);
        }
        if (schema.SubscriptionType is not null)
        {
            rootTypeNames.Add(schema.SubscriptionType.Name);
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
            frozenCoordToParent,
            frozenTypeToFields,
            anchors.TypeAnchors,
            anchors.CoordinateAnchors,
            frozenReverseMap,
            frozenOptions);

        var old = Interlocked.Exchange(ref _snapshot, newSnapshot);
        if (old is not null)
        {
            _ = DisposeAfterGraceAsync(old, TimeSpan.FromSeconds(30));
        }
    }

    public async Task<SliceResult> SliceAsync(
        ISchemaDefinition schema,
        string query,
        CancellationToken ct)
    {
        query = NormalizeQuery(query);

        var options = _optionsMonitor.CurrentValue;
        if (query.Length > options.MaxQueryLength)
        {
            throw new SearchQueryTooLargeException();
        }

        if (query.Length == 0)
        {
            return new SliceResult(schema.ToString(), "full", [], 0);
        }

        var fingerprint = SchemaFingerprinter.ComputeFingerprint(schema);
        var snapshot = _snapshot;
        if (snapshot is null
            || !string.Equals(snapshot.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            return new SliceResult(schema.ToString(), "warming", [], 0);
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
            return new SliceResult(schema.ToString(), "embed-failed", [], 0);
        }

        var queryVector = queryEmbeddings[0].Vector;
        var fp = snapshot.Fingerprint;
        var searchOptions = new VectorSearchOptions<SchemaSliceEmbeddingRecord>
        {
            Filter = r => r.Fingerprint == fp,
        };

        var rootScores = new Dictionary<string, (float Score, int HitCount)>(StringComparer.Ordinal);
        var totalHits = 0;

        await foreach (var result in snapshot.Collection
            .SearchAsync(queryVector, options.K, searchOptions, ct)
            .ConfigureAwait(false))
        {
            if (!result.Score.HasValue)
            {
                continue;
            }

            var score = Math.Max(0f, (float)result.Score.Value);
            if (score < options.MinAbsoluteScore)
            {
                continue;
            }

            totalHits++;
            var coord = result.Record.Coordinate;

            IEnumerable<string> anchors;
            if (snapshot.CoordinateAnchors.TryGetValue(coord, out var anchorSet))
            {
                anchors = anchorSet;
            }
            else
            {
                var parsedCoord = SchemaCoordinate.Parse(coord);
                var paths = snapshot.FindPathsToRoot(parsedCoord, MaxPaths, ct);
                anchors = paths
                    .Where(p => p.Count > 0)
                    .Select(p => p[0].ToString());
            }

            foreach (var root in anchors)
            {
                if (rootScores.TryGetValue(root, out var existing))
                {
                    rootScores[root] = (Math.Max(existing.Score, score), existing.HitCount + 1);
                }
                else
                {
                    rootScores[root] = (score, 1);
                }
            }
        }

        if (rootScores.Count == 0)
        {
            return new SliceResult(schema.ToString(), "no-hits", [], 0);
        }

        var sortedRoots = rootScores
            .OrderByDescending(kvp => kvp.Value.Score)
            .ThenByDescending(kvp => kvp.Value.HitCount)
            .ThenBy(kvp => kvp.Key, StringComparer.Ordinal)
            .ToList();

        var topScore = sortedRoots[0].Value.Score;
        var chosenRoots = new List<string>();
        foreach (var entry in sortedRoots)
        {
            if (chosenRoots.Count >= options.MaxRootFields)
            {
                break;
            }
            if (chosenRoots.Count > 0 && entry.Value.Score < topScore * options.MinRelativeScore)
            {
                break;
            }
            chosenRoots.Add(entry.Key);
        }

        if (chosenRoots.Count == 0 && sortedRoots.Count > 0)
        {
            chosenRoots.Add(sortedRoots[0].Key);
        }

        var rootFieldNames = chosenRoots
            .Select(c =>
            {
                var dot = c.IndexOf('.');
                return dot >= 0 ? c[(dot + 1)..] : c;
            })
            .ToList();

        var closure = SchemaForwardWalker.ComputeClosure(schema, rootFieldNames);

        var queryTypeName = schema.QueryType.Name;
        var queryFieldsToKeep = new HashSet<string>(rootFieldNames, StringComparer.Ordinal);

        var rewriter = new SchemaSliceRewriter(
            queryFieldsToKeep,
            closure.ReachableTypes,
            closure.UsedDirectiveNames,
            queryTypeName);

        var rewrittenDoc = rewriter.Rewrite(snapshot.ParsedDocument.Value);
        var sdl = rewrittenDoc.ToString(true);

        return new SliceResult(sdl, "sliced", chosenRoots, totalHits);
    }

    private async Task UpsertChunksAsync(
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

        if (toEmbed.Count > 0)
        {
            var semaphore = new SemaphoreSlim(options.MaxConcurrency);
            var tasks = new List<Task>();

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

                        await collection.UpsertAsync(records, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                }, ct));
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);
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
    }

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
