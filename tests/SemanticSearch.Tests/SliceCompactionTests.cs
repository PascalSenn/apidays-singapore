using HotChocolate.Language;
using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class SliceCompactionTests
{
    private const string Sdl = """
        type Query {
            products(
                first: Int!
                after: String
                query: String
                where: WhereInput
                filter: ProductFilter
                sortKey: SortKeys
            ): [Product!]!
        }

        type Product {
            id: ID!
            status: ProductStatus
        }

        input WhereInput { tag: String }
        input ProductFilter { title: String }

        enum SortKeys { TITLE CREATED_AT }
        enum ProductStatus { ACTIVE DRAFT ARCHIVED }
        """;

    private static readonly string[] Selected = ["Query.products", "Product.id", "Product.status"];

    private static SliceCompaction Compaction(Dictionary<string, float> relevance)
        => new() { Relevance = k => relevance.GetValueOrDefault(k, -1f) };

    private static string Slice(SliceCompaction? compaction)
    {
        var doc = Utf8GraphQLParser.Parse(Sdl);
        var rewriter = new SchemaSliceRewriter(Selected, "Query", compaction: compaction);
        return rewriter.Rewrite(doc).ToString(true);
    }

    [Fact]
    public void Compaction_Should_KeepPaginationArgs_RelevanceGateOtherArgs()
    {
        var sliced = Slice(Compaction(new Dictionary<string, float>
        {
            ["arg:Query.products(where)"] = 0.8f,   // input arg, own cosine relevant -> keep
            ["arg:Query.products(filter)"] = 0.0f,  // input arg, irrelevant         -> drop
            ["arg:Query.products(sortKey)"] = 0.0f, // enum arg, own cosine low ...
            ["enum:SortKeys.TITLE"] = 0.7f,         // ... but a value is relevant    -> keep (propagation)
            ["enum:ProductStatus.ACTIVE"] = 0.9f,
        }));

        // Required + pagination args always kept.
        Assert.Contains("first: Int!", sliced);
        Assert.Contains("after: String", sliced);

        // A non-pagination optional scalar arg is relevance-gated — irrelevant here, so dropped.
        Assert.DoesNotContain("query: String", sliced);

        // Input-object arg kept only when its own cosine is relevant.
        Assert.Contains("where: WhereInput", sliced);
        Assert.Contains("input WhereInput", sliced);
        Assert.DoesNotContain("filter", sliced);
        Assert.DoesNotContain("ProductFilter", sliced);

        // §7 enum-value propagation: the enum arg inherits its value's relevance.
        Assert.Contains("sortKey: SortKeys", sliced);
        Assert.Contains("enum SortKeys", sliced);
        Assert.Contains("TITLE", sliced);
        Assert.DoesNotContain("CREATED_AT", sliced);

        // Enum reached via a selected field's return type — values relevance-gated.
        Assert.Contains("status: ProductStatus", sliced);
        Assert.Contains("ACTIVE", sliced);
        Assert.DoesNotContain("DRAFT", sliced);

        Assert.NotNull(Utf8GraphQLParser.Parse(sliced));
    }

    [Fact]
    public void Compaction_Should_KeepEverything_When_NoCompactionProvided()
    {
        var sliced = Slice(compaction: null);

        // Without compaction even the relevance-gated args survive.
        Assert.Contains("query: String", sliced);
        Assert.Contains("filter", sliced);
        Assert.Contains("sortKey", sliced);
        Assert.Contains("input ProductFilter", sliced);
        Assert.Contains("CREATED_AT", sliced);
        Assert.Contains("DRAFT", sliced);
    }

    [Fact]
    public void Compaction_Should_KeepTopEnumValue_When_NoneClearTheFloor()
    {
        var sliced = Slice(Compaction(new Dictionary<string, float>
        {
            ["enum:ProductStatus.ACTIVE"] = 0.10f,
            ["enum:ProductStatus.DRAFT"] = 0.25f,   // highest, still below 0.30 floor
            ["enum:ProductStatus.ARCHIVED"] = 0.05f,
        }));

        Assert.Contains("enum ProductStatus", sliced);
        Assert.Contains("DRAFT", sliced);          // single most-relevant always kept
        Assert.DoesNotContain("ACTIVE", sliced);
        Assert.DoesNotContain("ARCHIVED", sliced);
        Assert.NotNull(Utf8GraphQLParser.Parse(sliced));
    }
}
