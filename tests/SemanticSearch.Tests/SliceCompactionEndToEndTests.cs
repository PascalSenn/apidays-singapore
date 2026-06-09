using HotChocolate.Execution;
using HotChocolate.SemanticSearch;
using HotChocolate.SemanticSearch.InMemory;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace SemanticSearch.Tests;

/// <summary>
/// End-to-end: a real schema is chunked + embedded through the provider's warmup,
/// the snapshot's <c>ElementEmbeddings</c> is populated, and rendering with
/// cosine-aware compaction produces a smaller, still-valid slice than without.
/// Uses a deterministic keyword embedding generator so relevance is controllable.
/// </summary>
public class SliceCompactionEndToEndTests
{
    private const string Sdl = """
        type Query {
            products(first: Int!, after: String, query: String, sortKey: SortKeys, filter: ProductFilter): [Product!]!
        }
        type Product { id: ID! title: String! }
        input ProductFilter { vendor: String available: Boolean }
        enum SortKeys { TITLE CREATED_AT }
        """;

    [Fact]
    public async Task Warmup_Should_PopulateElementEmbeddings_AndCompactionShrinksSlice()
    {
        var generator = new KeywordEmbeddingGenerator();
        var options = new SchemaSliceOptions { Dimensions = KeywordEmbeddingGenerator.Dimensions };
        var provider = new SchemaSliceProvider(generator, new InMemoryVectorStore(), new StaticMonitor(options));

        var executor = await new ServiceCollection()
            .AddGraphQLServer()
            .ModifyOptions(o => o.StrictValidation = false)
            .AddDocumentFromString(Sdl)
            .UseField(_ => _ => default)
            .BuildRequestExecutorAsync();

        await provider.EnsureIndexAsync(executor.Schema, CancellationToken.None);
        var snapshot = provider.Snapshot!;

        // Warmup embedded the sub-element axis (args / input fields / enum values).
        Assert.NotEmpty(snapshot.ElementEmbeddings);
        Assert.Contains("arg:Query.products(sortKey)", snapshot.ElementEmbeddings.Keys);
        Assert.Contains("enum:SortKeys.TITLE", snapshot.ElementEmbeddings.Keys);

        var queryVector = (await generator.GenerateAsync(["title"]))[0].Vector;
        var compaction = new SliceCompaction
        {
            Relevance = key => snapshot.ElementRelevance(queryVector, key),
        };

        string[] coords = ["Query.products", "Product.id", "Product.title"];
        var full = Render(snapshot, coords, compaction: null);
        var compact = Render(snapshot, coords, compaction);

        Assert.True(compact.Length < full.Length, "compact slice should be smaller");
        Assert.Contains("first: Int!", compact);        // required arg always kept
        Assert.Contains("after: String", compact);      // pagination arg always kept
        Assert.DoesNotContain("query: String", compact); // non-pagination scalar, irrelevant to "title" -> dropped
        Assert.DoesNotContain("filter", compact);       // irrelevant input-object arg dropped
        Assert.DoesNotContain("ProductFilter", compact); // orphaned input type cascades out
        // §7 enum propagation: "title" relevance flows from SortKeys.TITLE to the
        // sortKey arg even though the arg's own cosine is low.
        Assert.Contains("sortKey", compact);
        Assert.NotNull(HotChocolate.Language.Utf8GraphQLParser.Parse(compact));

        // Full render keeps everything.
        Assert.Contains("ProductFilter", full);
    }

    private static string Render(
        SchemaSliceIndexSnapshot snapshot,
        string[] coords,
        SliceCompaction? compaction)
        => new SchemaSliceRewriter(coords, snapshot.QueryRoot, snapshot.MutationRoot, snapshot.SubscriptionRoot, compaction)
            .Rewrite(snapshot.ParsedDocument.Value)
            .ToString(true);

    /// <summary>Vector = multi-hot over keywords found in the (lowercased) text.</summary>
    private sealed class KeywordEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        private static readonly string[] _keywords =
            ["title", "vendor", "available", "sort", "filter", "query", "first", "id", "product", "created"];

        public const int Dimensions = 10;

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = new List<Embedding<float>>();
            foreach (var value in values)
            {
                var lower = value.ToLowerInvariant();
                var v = new float[Dimensions];
                var any = false;
                for (var i = 0; i < _keywords.Length; i++)
                {
                    if (lower.Contains(_keywords[i], StringComparison.Ordinal))
                    {
                        v[i] = 1f;
                        any = true;
                    }
                }
                if (!any)
                {
                    v[^1] = 0.01f; // avoid a zero vector
                }
                list.Add(new Embedding<float>(v));
            }
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class StaticMonitor(SchemaSliceOptions value) : IOptionsMonitor<SchemaSliceOptions>
    {
        public SchemaSliceOptions CurrentValue => value;
        public SchemaSliceOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<SchemaSliceOptions, string?> listener) => null;
    }
}
