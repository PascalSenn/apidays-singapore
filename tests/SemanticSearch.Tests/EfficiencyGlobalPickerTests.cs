using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class EfficiencyGlobalPickerTests
{
    private static (FieldCostCalculator Cost, Dictionary<string, EdgeMetadata> Edges) MakeCostCalc()
    {
        var edges = new Dictionary<string, EdgeMetadata>(StringComparer.Ordinal)
        {
            // Query.areaByName → Area (object, new)
            ["Query.areaByName"] = new("Query", "areaByName", "Query.areaByName",
                "Area", false, false, 1, 1),
            // Query.regions → Region (object, new)
            ["Query.regions"] = new("Query", "regions", "Query.regions",
                "Region", true, true, 0, 0),
            // Area.dengueRiskLevel → DengueRiskLevel (enum)
            ["Area.dengueRiskLevel"] = new("Area", "dengueRiskLevel", "Area.dengueRiskLevel",
                "DengueRiskLevel", false, true, 0, 0),
            // Area.name → String (scalar)
            ["Area.name"] = new("Area", "name", "Area.name",
                "String", false, true, 0, 0),
            // Region.airQuality → AirQualityReading (object)
            ["Region.airQuality"] = new("Region", "airQuality", "Region.airQuality",
                "AirQualityReading", false, false, 0, 0),
        };
        var kinds = new Dictionary<string, SemanticTypeKind>(StringComparer.Ordinal)
        {
            ["Area"] = SemanticTypeKind.Object,
            ["Region"] = SemanticTypeKind.Object,
            ["AirQualityReading"] = SemanticTypeKind.Object,
            ["DengueRiskLevel"] = SemanticTypeKind.Enum,
            ["String"] = SemanticTypeKind.Scalar,
        };
        var calc = new FieldCostCalculator(
            edges,
            kinds,
            new HashSet<string>(StringComparer.Ordinal) { "Query" },
            mutationRoot: null,
            subscriptionRoot: null,
            unwrapConnections: true);
        return (calc, edges);
    }

    [Fact]
    public void RunGlobalPick_Should_PickByEfficiencyDescending_When_AllFitInBudget()
    {
        var (cost, edges) = MakeCostCalc();
        // Each candidate has score=1.0 — efficiency just = 1/cost.
        var candidates = new List<SeededTypeTreeStrategy.GlobalCandidate>
        {
            new("Area", "Area.name", 1.0f, 1f, 1.0f),                  // scalar, eff=1.0
            new("Area", "Area.dengueRiskLevel", 1.0f, 2f, 0.5f),        // enum, eff=0.5
            new("Query", "Query.areaByName", 1.0f, 8f, 0.125f),         // new object, eff=0.125
        };
        var selected = new HashSet<string>(StringComparer.Ordinal);
        SeededTypeTreeStrategy.RunGlobalPick(
            candidates, cost, edges, selected,
            efficiencyThreshold: 0.0f, globalTokenBudget: 100f);
        Assert.Contains("Area.name", selected);
        Assert.Contains("Area.dengueRiskLevel", selected);
        Assert.Contains("Query.areaByName", selected);
    }

    [Fact]
    public void RunGlobalPick_Should_RespectGlobalTokenBudget_When_Exceeded()
    {
        var (cost, edges) = MakeCostCalc();
        var candidates = new List<SeededTypeTreeStrategy.GlobalCandidate>
        {
            new("Area", "Area.name", 1.0f, 1f, 1.0f),
            new("Query", "Query.regions", 1.0f, 8f, 0.125f),
            new("Query", "Query.areaByName", 1.0f, 8f, 0.125f),
        };
        var selected = new HashSet<string>(StringComparer.Ordinal);
        // Budget too small for both new-object picks.
        SeededTypeTreeStrategy.RunGlobalPick(
            candidates, cost, edges, selected,
            efficiencyThreshold: 0.0f, globalTokenBudget: 9f);
        Assert.Contains("Area.name", selected);
        // Either the second or third pick can fit (cost 8 each, only one fits after the cheap scalar).
        var newObjectPicks = new[] { "Query.regions", "Query.areaByName" }
            .Count(c => selected.Contains(c));
        Assert.True(newObjectPicks <= 1, "Budget must prevent both new-object picks from being chosen.");
    }

    [Fact]
    public void RunGlobalPick_Should_DropBelowThreshold_When_EfficiencyTooLow()
    {
        var (cost, edges) = MakeCostCalc();
        var candidates = new List<SeededTypeTreeStrategy.GlobalCandidate>
        {
            new("Area", "Area.name", 0.05f, 1f, 0.05f),
            new("Query", "Query.areaByName", 1.0f, 8f, 0.125f),
        };
        var selected = new HashSet<string>(StringComparer.Ordinal);
        SeededTypeTreeStrategy.RunGlobalPick(
            candidates, cost, edges, selected,
            efficiencyThreshold: 0.1f, globalTokenBudget: 100f);
        Assert.DoesNotContain("Area.name", selected);
        Assert.Contains("Query.areaByName", selected);
    }

    [Fact]
    public void RunGlobalPick_Should_ReCost_When_TypeIncludedMidLoop()
    {
        // The §9.3 bug: include Region first (high efficiency), then Region.airQuality
        // (cost computed against Region which is now NOT yet in includedTypeNames at
        // collection time but IS at decision time because Query.regions picks Region).
        // We verify re-costing by setting initial Eff low (computed pre-loop) and
        // showing that the pick still happens after the parent type was added.
        var (cost, edges) = MakeCostCalc();

        // First candidate adds Region (cost 8); second candidate is Region.airQuality
        // (cost depends on whether AirQualityReading is in the set; here it isn't, so
        // cost = 8 first). But we'll show that picking the second after we mark its
        // return type as included drops its cost to 1.
        var candidates = new List<SeededTypeTreeStrategy.GlobalCandidate>
        {
            new("Region", "Region.airQuality", 1.0f, 8f, 0.125f),
        };
        cost.MarkTypeIncluded("AirQualityReading");
        var selected = new HashSet<string>(StringComparer.Ordinal);
        SeededTypeTreeStrategy.RunGlobalPick(
            candidates, cost, edges, selected,
            efficiencyThreshold: 0.5f,  // would reject at 0.125 but accept after re-cost (1/1=1.0)
            globalTokenBudget: 100f);
        Assert.Contains("Region.airQuality", selected);
    }
}
