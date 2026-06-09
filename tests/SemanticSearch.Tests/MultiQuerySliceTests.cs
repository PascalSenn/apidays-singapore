using HotChocolate.Execution;
using HotChocolate.SemanticSearch;
using HotChocolate.SemanticSearch.InMemory;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace SemanticSearch.Tests;

/// <summary>
/// Multiple queries are max-signal merged: one expansion in which each field's
/// cosine is the max over the queries, so the single schema covers every query
/// while paying the shared structural breadth once. Deterministic keyword embeddings.
/// </summary>
public class MultiQuerySliceTests
{
    private const string Sdl = """
        type Query {
            products(first: Int): [Product!]!
            orders(first: Int): [Order!]!
        }
        type Product { id: ID! title: String! }
        type Order { id: ID! total: Float! }
        """;

    [Fact]
    public async Task SliceAsync_Should_CoverAllQueries_When_GivenMultipleQueries()
    {
        var generator = new KeywordEmbeddingGenerator();
        var options = new SchemaSliceOptions
        {
            Dimensions = KeywordEmbeddingGenerator.Dimensions,
            CompactionEnabled = false, // keep this test about selection, not pruning
        };
        var provider = new SchemaSliceProvider(generator, new InMemoryVectorStore(), new StaticMonitor(options));

        var executor = await new ServiceCollection()
            .AddGraphQLServer()
            .ModifyOptions(o => o.StrictValidation = false)
            .AddDocumentFromString(Sdl)
            .UseField(_ => _ => default)
            .BuildRequestExecutorAsync();

        await provider.EnsureIndexAsync(executor.Schema, CancellationToken.None);

        // Two unrelated searches: one hits the Product domain, one hits Order.
        var result = await provider.SliceAsync(
            executor.Schema, ["title", "total"], CancellationToken.None);

        Assert.Equal("sliced", result.Mode);

        // Both domains are present in the single returned schema...
        Assert.Contains("type Product", result.Sdl);
        Assert.Contains("title: String!", result.Sdl);
        Assert.Contains("type Order", result.Sdl);
        Assert.Contains("total: Float!", result.Sdl);

        // ...reachable from both root entries.
        Assert.Contains("products", result.Sdl);
        Assert.Contains("orders", result.Sdl);

        Assert.NotNull(HotChocolate.Language.Utf8GraphQLParser.Parse(result.Sdl));
    }

    [Fact]
    public async Task SliceAsync_Should_MatchSingleQuery_When_OneQueryGiven()
    {
        var generator = new KeywordEmbeddingGenerator();
        var options = new SchemaSliceOptions
        {
            Dimensions = KeywordEmbeddingGenerator.Dimensions,
            CompactionEnabled = false,
        };
        var provider = new SchemaSliceProvider(generator, new InMemoryVectorStore(), new StaticMonitor(options));
        var executor = await new ServiceCollection()
            .AddGraphQLServer()
            .ModifyOptions(o => o.StrictValidation = false)
            .AddDocumentFromString(Sdl)
            .UseField(_ => _ => default)
            .BuildRequestExecutorAsync();
        await provider.EnsureIndexAsync(executor.Schema, CancellationToken.None);

        var result = await provider.SliceAsync(executor.Schema, ["title"], CancellationToken.None);

        Assert.Equal("sliced", result.Mode);
        Assert.Contains("type Product", result.Sdl);
        // The unrelated Order domain is not pulled in by a single Product query.
        Assert.DoesNotContain("total: Float!", result.Sdl);
    }

    private sealed class KeywordEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        private static readonly string[] _keywords =
            ["title", "total", "id", "product", "order", "first", "float"];

        public const int Dimensions = 7;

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
                    v[^1] = 0.01f;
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
