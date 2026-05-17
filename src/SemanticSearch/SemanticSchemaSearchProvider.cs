using System.Collections.Frozen;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;

namespace HotChocolate.SemanticSearch;

internal sealed class SemanticSchemaSearchProvider(
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    VectorStore vectorStore,
    IOptionsMonitor<SemanticSchemaSearchOptions> optionsMonitor
) : ISchemaSearchProvider
{
    private const int MaxPaths = 5;

    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator =
        embeddingGenerator ?? throw new ArgumentNullException(nameof(embeddingGenerator));
    private readonly VectorStore _vectorStore =
        vectorStore ?? throw new ArgumentNullException(nameof(vectorStore));
    private readonly IOptionsMonitor<SemanticSchemaSearchOptions> _optionsMonitor =
        optionsMonitor ?? throw new ArgumentNullException(nameof(optionsMonitor));
    private volatile SchemaIndexSnapshot? _snapshot;

    internal async Task EnsureIndexAsync(ISchemaDefinition schema, CancellationToken ct)
    {
        var options = _optionsMonitor.CurrentValue;
        var fingerprint = SchemaFingerprinter.ComputeFingerprint(schema);
        var indexResult = SchemaIndexer.Index(schema);

        var dims = options.Dimensions;
        var collectionName = $"hc_embeddings__{dims}";

        var definition = new VectorStoreCollectionDefinition
        {
            Properties =
            [
                new VectorStoreKeyProperty("Id", typeof(string)),
                new VectorStoreDataProperty("Fingerprint", typeof(string)) { IsIndexed = true },
                new VectorStoreDataProperty("Coordinate", typeof(string)),
                new VectorStoreDataProperty("Text", typeof(string)),
                new VectorStoreVectorProperty("Embedding", typeof(ReadOnlyMemory<float>), dims),
            ],
        };

        var collection = _vectorStore.GetCollection<string, SchemaEmbeddingRecord>(
            collectionName,
            definition
        );
        await collection.EnsureCollectionExistsAsync(ct).ConfigureAwait(false);

        var documents = indexResult.Documents;
        var semaphore = new SemaphoreSlim(options.MaxConcurrency);
        var tasks = new List<Task>();

        foreach (var batch in Chunk(documents, options.BatchSize))
        {
            await semaphore.WaitAsync(ct).ConfigureAwait(false);

            tasks.Add(
                Task.Run(
                    async () =>
                    {
                        try
                        {
                            var texts = batch.Select(d => d.Text).ToList();
                            var embeddings = await _embeddingGenerator
                                .GenerateAsync(texts, cancellationToken: ct)
                                .ConfigureAwait(false);

                            var records = batch
                                .Zip(
                                    embeddings,
                                    (doc, emb) =>
                                        new SchemaEmbeddingRecord
                                        {
                                            Id = $"{fingerprint}|{doc.Coordinate}",
                                            Fingerprint = fingerprint,
                                            Coordinate = doc.Coordinate.ToString(),
                                            Text = doc.Text,
                                            Embedding = emb.Vector,
                                        }
                                )
                                .ToList();

                            await collection.UpsertAsync(records, ct).ConfigureAwait(false);
                        }
                        finally
                        {
                            semaphore.Release();
                        }
                    },
                    ct
                )
            );
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);

        var rootTypeNames = new HashSet<string>(StringComparer.Ordinal) { schema.QueryType.Name };
        if (schema.MutationType is not null)
        {
            rootTypeNames.Add(schema.MutationType.Name);
        }
        if (schema.SubscriptionType is not null)
        {
            rootTypeNames.Add(schema.SubscriptionType.Name);
        }

        var frozenOptions = new SemanticSchemaSearchOptions
        {
            WarmupFailureMode = options.WarmupFailureMode,
            WarmupTimeout = options.WarmupTimeout,
            MaxQueryLength = options.MaxQueryLength,
            ScoreNormalization = options.ScoreNormalization,
            BatchSize = options.BatchSize,
            MaxConcurrency = options.MaxConcurrency,
            Dimensions = options.Dimensions,
        };

        var newSnapshot = new SchemaIndexSnapshot(
            fingerprint,
            indexResult.ReverseMap.ToFrozenDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value.ToArray(),
                StringComparer.Ordinal
            ),
            rootTypeNames.ToFrozenSet(StringComparer.Ordinal),
            collection,
            frozenOptions
        );

        var old = Interlocked.Exchange(ref _snapshot, newSnapshot);
        if (old is not null)
        {
            _ = DisposeAfterGraceAsync(old, TimeSpan.FromSeconds(30));
        }
    }

    public async ValueTask<IReadOnlyList<SchemaSearchResult>> SearchAsync(
        string query,
        int first,
        string? after,
        float? minScore,
        CancellationToken ct = default
    )
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(first);

        var snapshot =
            _snapshot
            ?? throw new InvalidOperationException(
                "Semantic search provider has not been initialized."
            );

        if (query.Length > snapshot.FrozenOptions.MaxQueryLength)
        {
            throw new SearchQueryTooLargeException();
        }

        if (after is { Length: 0 })
        {
            throw new ArgumentException("Cursor must not be empty.", nameof(after));
        }

        var queryEmbeddings = await _embeddingGenerator
            .GenerateAsync([query], cancellationToken: ct)
            .ConfigureAwait(false);
        var queryVector = queryEmbeddings[0].Vector;

        var offset = after is not null ? SearchCursor.Decode(after, int.MaxValue) : 0;
        var k = Math.Min(150, (offset + first) * 2 + 10);

        var fp = snapshot.Fingerprint;
        var searchOptions = new VectorSearchOptions<SchemaEmbeddingRecord>
        {
            Filter = r => r.Fingerprint == fp,
        };

        var hits = new List<(string Coordinate, float Score)>();
        await foreach (
            var result in snapshot
                .Collection.SearchAsync(queryVector, k, searchOptions, ct)
                .ConfigureAwait(false)
        )
        {
            if (result.Score.HasValue)
            {
                hits.Add((result.Record.Coordinate, Math.Max(0f, (float)result.Score.Value)));
            }
        }

        if (hits.Count == 0)
        {
            return Array.Empty<SchemaSearchResult>();
        }

        switch (snapshot.FrozenOptions.ScoreNormalization)
        {
            case ScoreNormalization.TopRelative:
            {
                var maxScore = hits[0].Score;
                var results = new List<SchemaSearchResult>(Math.Min(first, hits.Count));

                for (var i = offset; i < hits.Count && results.Count < first; i++)
                {
                    var normalizedScore = maxScore > 0f ? hits[i].Score / maxScore : 0f;
                    if (minScore.HasValue && normalizedScore < minScore.Value)
                    {
                        break;
                    }
                    results.Add(
                        new SchemaSearchResult(
                            SchemaCoordinate.Parse(hits[i].Coordinate),
                            normalizedScore,
                            SearchCursor.Encode(i + 1)
                        )
                    );
                }
                return results;
            }

            case ScoreNormalization.CosineAbsolute:
            {
                var results = new List<SchemaSearchResult>(Math.Min(first, hits.Count));

                for (var i = offset; i < hits.Count && results.Count < first; i++)
                {
                    if (minScore.HasValue && hits[i].Score < minScore.Value)
                    {
                        continue;
                    }
                    results.Add(
                        new SchemaSearchResult(
                            SchemaCoordinate.Parse(hits[i].Coordinate),
                            hits[i].Score,
                            SearchCursor.Encode(i + 1)
                        )
                    );
                }
                return results;
            }

            default:
                return Array.Empty<SchemaSearchResult>();
        }
    }

    public ValueTask<IReadOnlyList<SchemaCoordinatePath>> GetPathsToRootAsync(
        SchemaCoordinate coordinate,
        CancellationToken ct = default
    )
    {
        var snapshot =
            _snapshot
            ?? throw new InvalidOperationException(
                "Semantic search provider has not been initialized."
            );

        var paths = snapshot.FindPathsToRoot(coordinate, MaxPaths, ct);
        return ValueTask.FromResult<IReadOnlyList<SchemaCoordinatePath>>(paths);
    }

    private static async Task DisposeAfterGraceAsync(SchemaIndexSnapshot snapshot, TimeSpan grace)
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
}
