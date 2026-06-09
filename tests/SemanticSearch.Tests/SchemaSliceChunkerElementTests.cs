using HotChocolate.Execution;
using HotChocolate.SemanticSearch;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace SemanticSearch.Tests;

/// <summary>
/// Locks the element-embedding axis: one Element chunk per argument / input field
/// / enum value, keyed identically to what <see cref="SchemaSliceRewriter"/>
/// queries for §7 compaction relevance.
/// </summary>
public class SchemaSliceChunkerElementTests
{
    private const string Sdl = """
        type Query {
            products(first: Int!, query: String, sortKey: SortKeys, filter: ProductFilter): [Product!]!
        }
        type Product { id: ID! title: String! }
        input ProductFilter { title: String available: Boolean }
        enum SortKeys { TITLE CREATED_AT }
        """;

    private static async Task<SchemaSliceChunkResult> BuildChunksAsync(bool includeElements = true)
    {
        var executor = await new ServiceCollection()
            .AddGraphQLServer()
            .ModifyOptions(o => o.StrictValidation = false)
            .AddDocumentFromString(Sdl)
            .UseField(_ => _ => default)
            .BuildRequestExecutorAsync();
        return SchemaSliceChunker.Build(executor.Schema, includeElements);
    }

    [Fact]
    public async Task Build_Should_EmitElementChunks_KeyedToMatchTheRenderer()
    {
        var chunks = await BuildChunksAsync();
        var elements = chunks.Documents
            .Where(d => d.Kind == "Element")
            .ToDictionary(d => d.Coordinate, d => d.Text, StringComparer.Ordinal);

        // One key per argument, input field, and enum value.
        Assert.Contains("arg:Query.products(sortKey)", elements.Keys);
        Assert.Contains("in:ProductFilter.title", elements.Keys);
        Assert.Contains("enum:SortKeys.TITLE", elements.Keys);

        // Embedding text carries the coordinate WITH its GraphQL type.
        Assert.Equal("Query.products(first: Int!)", elements["arg:Query.products(first)"]);
        Assert.Equal("ProductFilter.title: String", elements["in:ProductFilter.title"]);
        Assert.Equal("SortKeys.TITLE", elements["enum:SortKeys.TITLE"]);
    }

    [Fact]
    public async Task Build_Should_SkipElementChunks_When_CompactionDisabled()
    {
        var chunks = await BuildChunksAsync(includeElements: false);

        Assert.DoesNotContain(chunks.Documents, d => d.Kind == "Element");
        Assert.Contains(chunks.Documents, d => d.Kind == "Field");
        Assert.Contains(chunks.Documents, d => d.Kind == "Type");
    }
}
