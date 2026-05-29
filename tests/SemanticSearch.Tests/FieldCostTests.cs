using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class FieldCostTests
{
    private static FieldCostCalculator Build(
        Dictionary<string, EdgeMetadata>? edges = null,
        Dictionary<string, SemanticTypeKind>? kinds = null,
        string queryRoot = "Query",
        string? mutationRoot = null,
        string? subscriptionRoot = null,
        bool unwrap = true)
    {
        edges ??= new Dictionary<string, EdgeMetadata>(StringComparer.Ordinal);
        kinds ??= new Dictionary<string, SemanticTypeKind>(StringComparer.Ordinal);
        var roots = new HashSet<string>(StringComparer.Ordinal) { queryRoot };
        if (mutationRoot is not null)
        {
            roots.Add(mutationRoot);
        }
        if (subscriptionRoot is not null)
        {
            roots.Add(subscriptionRoot);
        }
        return new FieldCostCalculator(edges, kinds, roots, mutationRoot, subscriptionRoot, unwrap);
    }

    private static EdgeMetadata Edge(string coord, string returnType)
    {
        var dot = coord.IndexOf('.');
        return new EdgeMetadata(
            Parent: coord[..dot],
            Field: coord[(dot + 1)..],
            Coordinate: coord,
            ReturnType: returnType,
            IsList: false,
            IsNonNull: false,
            RequiredArgCount: 0,
            TotalArgCount: 0);
    }

    [Fact]
    public void Cost_Should_BeOne_When_ReturnTypeIsScalar()
    {
        var edges = new Dictionary<string, EdgeMetadata>
        {
            ["Area.name"] = Edge("Area.name", "String"),
        };
        var kinds = new Dictionary<string, SemanticTypeKind>
        {
            ["String"] = SemanticTypeKind.Scalar,
        };
        var calc = Build(edges, kinds);
        Assert.Equal(1f, calc.Cost("Area.name"));
    }

    [Fact]
    public void Cost_Should_BeTwo_When_ReturnTypeIsEnum()
    {
        var edges = new Dictionary<string, EdgeMetadata>
        {
            ["Area.dengueRiskLevel"] = Edge("Area.dengueRiskLevel", "DengueRiskLevel"),
        };
        var kinds = new Dictionary<string, SemanticTypeKind>
        {
            ["DengueRiskLevel"] = SemanticTypeKind.Enum,
        };
        var calc = Build(edges, kinds);
        Assert.Equal(2f, calc.Cost("Area.dengueRiskLevel"));
    }

    [Fact]
    public void Cost_Should_BeEight_When_NewObject()
    {
        var edges = new Dictionary<string, EdgeMetadata>
        {
            ["Query.areaByName"] = Edge("Query.areaByName", "Area"),
        };
        var kinds = new Dictionary<string, SemanticTypeKind>
        {
            ["Area"] = SemanticTypeKind.Object,
        };
        var calc = Build(edges, kinds);
        Assert.Equal(8f, calc.Cost("Query.areaByName"));
    }

    [Fact]
    public void Cost_Should_DropToOne_When_TargetTypeAlreadyIncluded()
    {
        var edges = new Dictionary<string, EdgeMetadata>
        {
            ["Query.areaByName"] = Edge("Query.areaByName", "Area"),
        };
        var kinds = new Dictionary<string, SemanticTypeKind>
        {
            ["Area"] = SemanticTypeKind.Object,
        };
        var calc = Build(edges, kinds);
        Assert.Equal(8f, calc.Cost("Query.areaByName"));
        calc.MarkTypeIncluded("Area");
        Assert.Equal(1f, calc.Cost("Query.areaByName"));
    }

    [Fact]
    public void Cost_Should_BeSix_When_NewInterface()
    {
        var edges = new Dictionary<string, EdgeMetadata>
        {
            ["X.node"] = Edge("X.node", "Node"),
        };
        var kinds = new Dictionary<string, SemanticTypeKind>
        {
            ["Node"] = SemanticTypeKind.Interface,
        };
        var calc = Build(edges, kinds);
        Assert.Equal(6f, calc.Cost("X.node"));
    }

    [Fact]
    public void Cost_Should_BeSix_When_NewUnion()
    {
        var edges = new Dictionary<string, EdgeMetadata>
        {
            ["X.result"] = Edge("X.result", "SearchResult"),
        };
        var kinds = new Dictionary<string, SemanticTypeKind>
        {
            ["SearchResult"] = SemanticTypeKind.Union,
        };
        var calc = Build(edges, kinds);
        Assert.Equal(6f, calc.Cost("X.result"));
    }

    [Fact]
    public void Cost_Should_BeTen_When_NewConnectionWrapper()
    {
        var edges = new Dictionary<string, EdgeMetadata>
        {
            ["User.pullRequests"] = Edge("User.pullRequests", "PullRequestConnection"),
        };
        var kinds = new Dictionary<string, SemanticTypeKind>
        {
            ["PullRequestConnection"] = SemanticTypeKind.Object,
        };
        var calc = Build(edges, kinds);
        Assert.Equal(10f, calc.Cost("User.pullRequests"));
    }

    [Fact]
    public void Cost_Should_DropToTwo_When_WrappedTypeAlreadyIncluded()
    {
        var edges = new Dictionary<string, EdgeMetadata>
        {
            ["User.pullRequests"] = Edge("User.pullRequests", "PullRequestConnection"),
        };
        var kinds = new Dictionary<string, SemanticTypeKind>
        {
            ["PullRequestConnection"] = SemanticTypeKind.Object,
        };
        var calc = Build(edges, kinds);
        Assert.Equal(10f, calc.Cost("User.pullRequests"));
        calc.MarkTypeIncluded("PullRequest");
        Assert.Equal(2f, calc.Cost("User.pullRequests"));
    }

    [Fact]
    public void Cost_Should_BeHardExclusion_When_ReturnTypeIsMutationOrSubscription()
    {
        var edges = new Dictionary<string, EdgeMetadata>
        {
            ["X.write"] = Edge("X.write", "WriteAPI"),
            ["X.live"] = Edge("X.live", "LiveAPI"),
        };
        var kinds = new Dictionary<string, SemanticTypeKind>
        {
            ["WriteAPI"] = SemanticTypeKind.Object,
            ["LiveAPI"] = SemanticTypeKind.Object,
        };
        var calc = Build(edges, kinds, mutationRoot: "WriteAPI", subscriptionRoot: "LiveAPI");
        Assert.Equal(999f, calc.Cost("X.write"));
        Assert.Equal(999f, calc.Cost("X.live"));
    }

    [Fact]
    public void MarkTypeIncluded_Should_AlsoMarkWrappedType_When_UnwrapEnabled()
    {
        var calc = Build();
        calc.MarkTypeIncluded("UserConnection");
        Assert.Contains("UserConnection", calc.IncludedTypeNames);
        Assert.Contains("User", calc.IncludedTypeNames);
    }

    [Fact]
    public void UnwrapConnection_Should_StripConnectionAndEdgeSuffixes_When_Present()
    {
        Assert.Equal("User", FieldCostCalculator.UnwrapConnection("UserConnection"));
        Assert.Equal("User", FieldCostCalculator.UnwrapConnection("UserEdge"));
        Assert.Null(FieldCostCalculator.UnwrapConnection("User"));
        Assert.Null(FieldCostCalculator.UnwrapConnection("Connection"));
        Assert.Null(FieldCostCalculator.UnwrapConnection("Edge"));
    }
}
