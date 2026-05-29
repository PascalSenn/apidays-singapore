using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class FieldScoringTests
{
    [Fact]
    public void ComputeLexBonus_Should_ReturnZero_When_NeitherRankIsSet()
    {
        Assert.Equal(0f, SeededTypeTreeStrategy.ComputeLexBonus(0, 0));
    }

    [Fact]
    public void ComputeLexBonus_Should_DecreaseWithRank_When_BetterRankProvided()
    {
        var topRank = SeededTypeTreeStrategy.ComputeLexBonus(1, 0);
        var lowRank = SeededTypeTreeStrategy.ComputeLexBonus(50, 0);
        Assert.True(topRank > lowRank);
    }

    [Fact]
    public void ComputeLexBonus_Should_TakeMax_When_BothChannelsHit()
    {
        // BM25 rank=50, trigram rank=2 → trigram wins.
        var bonus = SeededTypeTreeStrategy.ComputeLexBonus(50, 2);
        var triOnly = SeededTypeTreeStrategy.ComputeLexBonus(0, 2);
        Assert.Equal(triOnly, bonus);
    }

    [Fact]
    public void ComputeFieldScore_Should_UseAddFormula_When_ScoreModeIsAdd()
    {
        var config = new SeededTypeTreeConfig { ScoreMode = ScoreMode.Add, ParentCosFloor = 0f };
        // score = 1 * 0.5² + 5 * 0.4 = 0.25 + 2.0 = 2.25
        var score = SeededTypeTreeStrategy.ComputeFieldScore(0.5f, 0.4f, 0f, config);
        Assert.Equal(2.25f, score, precision: 4);
    }

    [Fact]
    public void ComputeFieldScore_Should_UseCosGatedFormula_When_ScoreModeIsCosGated()
    {
        var config = new SeededTypeTreeConfig { ScoreMode = ScoreMode.CosGated, ParentCosFloor = 0f };
        // score = 0.5 * (1*0.5 + 5*0.4) = 0.5 * (0.5 + 2.0) = 1.25
        var score = SeededTypeTreeStrategy.ComputeFieldScore(0.5f, 0.4f, 0f, config);
        Assert.Equal(1.25f, score, precision: 4);
    }

    [Fact]
    public void ComputeFieldScore_Should_LiftWeakFieldCos_When_ParentCosFloorIsHigh()
    {
        var config = new SeededTypeTreeConfig { ScoreMode = ScoreMode.Add, ParentCosFloor = 1.0f };
        var without = SeededTypeTreeStrategy.ComputeFieldScore(0.1f, 0f, 0f, config);
        var withFloor = SeededTypeTreeStrategy.ComputeFieldScore(0.1f, 0f, 0.7f, config);
        Assert.True(withFloor > without);
        // With floor: effCos = max(0.1, 1.0 * 0.7) = 0.7; score = 0.7² = 0.49
        Assert.Equal(0.49f, withFloor, precision: 4);
    }

    [Fact]
    public void ComputeFieldScore_Should_KeepFieldCos_When_ParentCosBelowFloorThreshold()
    {
        var config = new SeededTypeTreeConfig { ScoreMode = ScoreMode.Add, ParentCosFloor = 1.0f };
        // field cos > parent floor → field cos dominates
        var score = SeededTypeTreeStrategy.ComputeFieldScore(0.9f, 0f, 0.3f, config);
        Assert.Equal(0.81f, score, precision: 4);
    }

    [Fact]
    public void ComputeFieldScore_Should_ReturnZero_When_BothInputsZero()
    {
        var config = new SeededTypeTreeConfig { ScoreMode = ScoreMode.Add, ParentCosFloor = 0f };
        Assert.Equal(0f, SeededTypeTreeStrategy.ComputeFieldScore(0f, 0f, 0f, config));
    }

    [Fact]
    public void ComputeFieldScore_Should_AddLexBonus_When_CosineIsZero()
    {
        var config = new SeededTypeTreeConfig { ScoreMode = ScoreMode.Add, ParentCosFloor = 0f };
        // score = 0 + 5 * 0.6 = 3.0
        Assert.Equal(3.0f, SeededTypeTreeStrategy.ComputeFieldScore(0f, 0.6f, 0f, config));
    }
}
