using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class TrigramIndexTests
{
    [Fact]
    public void TokenTrigrams_Should_AnchorWithCaretAndDollar_When_TokenIsShort()
    {
        var tris = TrigramIndex.TokenTrigrams("go");
        // padded "^go$" → "^go", "go$"
        Assert.Equal(new[] { "^go", "go$" }, tris);
    }

    [Fact]
    public void TokenTrigrams_Should_DecomposeWithAnchors_When_TokenIsLong()
    {
        var tris = TrigramIndex.TokenTrigrams("stars");
        Assert.Equal(new[] { "^st", "sta", "tar", "ars", "rs$" }, tris);
    }

    [Fact]
    public void QueryTokens_Should_DropShortTokens_When_BelowFloor()
    {
        var tokens = TrigramIndex.QueryTokens("a bb ccc dddd");
        Assert.Contains("ccc", tokens);
        Assert.Contains("dddd", tokens);
        Assert.DoesNotContain("a", tokens);
        Assert.DoesNotContain("bb", tokens);
    }

    [Fact]
    public void Search_Should_FindPartialWordMatches_When_QueryIsSubword()
    {
        // Document tokens: "stargazerCount" related; query "stars" should still hit.
        var docs = new List<KeyValuePair<string, IReadOnlyCollection<string>>>
        {
            new("repo.stargazerCount", new[] { "repo", "stargazercount", "stargazer", "count" }),
            new("user.email", new[] { "user", "email" }),
        };
        var idx = TrigramIndex.Build(docs);

        var hits = idx.Search("stars");
        Assert.NotEmpty(hits);
        Assert.Equal("repo.stargazerCount", hits[0].Key);
    }

    [Fact]
    public void Search_Should_ReturnEmpty_When_NoTrigramsMatch()
    {
        var docs = new List<KeyValuePair<string, IReadOnlyCollection<string>>>
        {
            new("a", new[] { "hello", "world" }),
        };
        var idx = TrigramIndex.Build(docs);
        var hits = idx.Search("xyzqrt");
        Assert.Empty(hits);
    }

    [Fact]
    public void Search_Should_RankByTrigramOverlap_When_MultipleTokensShareGrams()
    {
        var docs = new List<KeyValuePair<string, IReadOnlyCollection<string>>>
        {
            new("perfect", new[] { "dengue", "cluster" }),
            new("partial", new[] { "dengueesque" }),
            new("none", new[] { "weather", "humidity" }),
        };
        var idx = TrigramIndex.Build(docs);
        var hits = idx.Search("dengue");
        Assert.NotEmpty(hits);
        Assert.Equal("perfect", hits[0].Key);
    }
}
