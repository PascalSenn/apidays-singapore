using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class Bm25IndexTests
{
    [Fact]
    public void Tokenize_Should_SplitCamelCase_When_GivenCompoundIdentifier()
    {
        var tokens = Bm25Index.Tokenize("Repository.stargazerCount");
        Assert.Equal(new[] { "repository", "stargazer", "count" }, tokens);
    }

    [Fact]
    public void Tokenize_Should_SplitOnNonAlnum_When_GivenSnakeCase()
    {
        var tokens = Bm25Index.Tokenize("active_dengue_clusters");
        Assert.Equal(new[] { "active", "dengue", "clusters" }, tokens);
    }

    [Fact]
    public void Tokenize_Should_DropShortTokens_When_BelowLengthFloor()
    {
        var tokens = Bm25Index.Tokenize("a.b cdef");
        // 'a' and 'b' filtered (< 2 chars), 'cdef' kept
        Assert.Equal(new[] { "cdef" }, tokens);
    }

    [Fact]
    public void Tokenize_Should_HandleAcronyms_When_AcronymPrecedesPascalCase()
    {
        var tokens = Bm25Index.Tokenize("HTTPServer");
        Assert.Equal(new[] { "http", "server" }, tokens);
    }

    [Fact]
    public void Search_Should_ReturnEmpty_When_QueryHasNoTokens()
    {
        var idx = Bm25Index.Build(new[]
        {
            new KeyValuePair<string, string>("a", "hello world"),
        });
        var hits = idx.Search("");
        Assert.Empty(hits);
    }

    [Fact]
    public void Search_Should_RankExactMatchFirst_When_QueryMatchesOneDocument()
    {
        var idx = Bm25Index.Build(new[]
        {
            new KeyValuePair<string, string>("a", "dengue cluster reported in central singapore"),
            new KeyValuePair<string, string>("b", "weather forecast humidity high low"),
            new KeyValuePair<string, string>("c", "school enrollment near central"),
        });
        var hits = idx.Search("dengue cluster");
        Assert.NotEmpty(hits);
        Assert.Equal("a", hits[0].Key);
    }

    [Fact]
    public void Search_Should_ScoreMultipleHits_When_QueryHasOverlappingTokens()
    {
        var idx = Bm25Index.Build(new[]
        {
            new KeyValuePair<string, string>("a", "dengue cluster reported"),
            new KeyValuePair<string, string>("b", "dengue cluster reported in central singapore"),
            new KeyValuePair<string, string>("c", "weather forecast"),
        });
        var hits = idx.Search("dengue");
        Assert.Equal(2, hits.Count);
        Assert.Contains(hits, h => h.Key == "a");
        Assert.Contains(hits, h => h.Key == "b");
        Assert.DoesNotContain(hits, h => h.Key == "c");
    }

    [Fact]
    public void Search_Should_RespectTopK_When_ResultsExceedLimit()
    {
        var idx = Bm25Index.Build(Enumerable.Range(0, 10)
            .Select(i => new KeyValuePair<string, string>($"doc{i}", "shared term here")));
        var hits = idx.Search("shared", topK: 3);
        Assert.Equal(3, hits.Count);
    }

    [Fact]
    public void Search_Should_BeDescending_When_MultipleHitsPresent()
    {
        var idx = Bm25Index.Build(new[]
        {
            new KeyValuePair<string, string>("a", "dengue"),
            new KeyValuePair<string, string>("b", "dengue dengue dengue"),
            new KeyValuePair<string, string>("c", "dengue dengue"),
        });
        var hits = idx.Search("dengue");
        for (var i = 1; i < hits.Count; i++)
        {
            Assert.True(hits[i - 1].Score >= hits[i].Score);
        }
    }
}
