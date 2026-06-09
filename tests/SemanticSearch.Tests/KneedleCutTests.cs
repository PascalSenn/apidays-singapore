using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class KneedleCutTests
{
    private static TypeHit[] Hits(params float[] scores)
    {
        var hits = new TypeHit[scores.Length];
        for (var i = 0; i < scores.Length; i++)
        {
            hits[i] = new TypeHit($"T{i}", scores[i]);
        }
        return hits;
    }

    [Fact]
    public void KneedleCut_Should_KeepAll_When_FewerThanThree()
    {
        Assert.Equal(2, SeededTypeTreeStrategy.KneedleCut(Hits(0.9f, 0.1f), 0.05f));
    }

    [Fact]
    public void KneedleCut_Should_KeepAll_When_CurveIsLinear()
    {
        // A straight descending line has no excess above the diagonal.
        var hits = Hits(1.0f, 0.8f, 0.6f, 0.4f, 0.2f);
        Assert.Equal(5, SeededTypeTreeStrategy.KneedleCut(hits, 0.05f));
    }

    [Fact]
    public void KneedleCut_Should_CutAtElbow_When_ScoresDropSharply()
    {
        // Three strong anchors then a long flat tail — elbow at index 2.
        var hits = Hits(1.0f, 0.95f, 0.9f, 0.2f, 0.18f, 0.16f, 0.15f, 0.14f);
        var keep = SeededTypeTreeStrategy.KneedleCut(hits, 0.05f);
        Assert.InRange(keep, 3, 4);
        Assert.True(keep < hits.Length);
    }

    [Fact]
    public void KneedleCut_Should_KeepAll_When_AllScoresEqual()
    {
        var hits = Hits(0.5f, 0.5f, 0.5f, 0.5f);
        Assert.Equal(4, SeededTypeTreeStrategy.KneedleCut(hits, 0.05f));
    }
}
