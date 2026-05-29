using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class PathsToRootTests
{
    private static EdgeMetadata Edge(string coord, string returnType)
    {
        var dot = coord.IndexOf('.');
        return new EdgeMetadata(
            Parent: coord[..dot],
            Field: coord[(dot + 1)..],
            Coordinate: coord,
            ReturnType: returnType,
            IsList: false, IsNonNull: false,
            RequiredArgCount: 0, TotalArgCount: 0);
    }

    private static PathsToRootResolver Build(
        IEnumerable<EdgeMetadata> edges,
        string queryRoot = "Query",
        string? mutationRoot = "Mutation",
        string? subscriptionRoot = "Subscription",
        IEnumerable<string>? objectLikeTypes = null)
    {
        var edgeDict = edges.ToDictionary(e => e.Coordinate, StringComparer.Ordinal);
        var roots = new HashSet<string>(StringComparer.Ordinal) { queryRoot };
        if (mutationRoot is not null)
        {
            roots.Add(mutationRoot);
        }
        if (subscriptionRoot is not null)
        {
            roots.Add(subscriptionRoot);
        }
        var pref = new List<string> { queryRoot };
        if (subscriptionRoot is not null)
        {
            pref.Add(subscriptionRoot);
        }
        if (mutationRoot is not null)
        {
            pref.Add(mutationRoot);
        }
        var objectLike = new HashSet<string>(
            objectLikeTypes ?? edges.Select(e => e.ReturnType).Concat(edges.Select(e => e.Parent)),
            StringComparer.Ordinal);
        return new PathsToRootResolver(edgeDict, roots, pref, mutationRoot, objectLike);
    }

    [Fact]
    public void PathsToRoot_Should_PreferQueryOverMutation_When_BothExist()
    {
        var resolver = Build(new[]
        {
            Edge("Query.user", "User"),
            Edge("Mutation.updateUser", "User"),
        });
        var paths = resolver.PathsToRoot("User");
        Assert.NotEmpty(paths);
        // Query path comes first by root preference
        Assert.Equal("Query.user", paths[0][0]);
    }

    [Fact]
    public void PathsToRoot_Should_PreferShortestPath_When_TwoQueryPathsExist()
    {
        var resolver = Build(new[]
        {
            Edge("Query.user", "User"),
            Edge("Query.account", "Account"),
            Edge("Account.user", "User"),
        });
        var paths = resolver.PathsToRoot("User");
        Assert.NotEmpty(paths);
        Assert.Single(paths[0]); // shortest: Query.user
        Assert.Equal("Query.user", paths[0][0]);
    }

    [Fact]
    public void PathsToRoot_Should_ExcludeMutationPaths_When_IncludeMutationPathsIsFalse()
    {
        var resolver = Build(new[]
        {
            Edge("Mutation.update", "Result"),
        });
        var paths = resolver.PathsToRoot("Result", includeMutationPaths: false);
        Assert.Empty(paths);
    }

    [Fact]
    public void PathsToRoot_Should_IncludeMutationPaths_When_IncludeMutationPathsIsTrue()
    {
        var resolver = Build(new[]
        {
            Edge("Mutation.update", "Result"),
        });
        var paths = resolver.PathsToRoot("Result", includeMutationPaths: true);
        Assert.NotEmpty(paths);
        Assert.Equal("Mutation.update", paths[0][0]);
    }

    [Fact]
    public void PathsToRoot_Should_SupportCustomRootNames_When_QueryRootIsRenamed()
    {
        var resolver = Build(new[]
        {
            Edge("QueryRoot.viewer", "User"),
        }, queryRoot: "QueryRoot", mutationRoot: null, subscriptionRoot: null);
        var paths = resolver.PathsToRoot("User");
        Assert.NotEmpty(paths);
        Assert.Equal("QueryRoot.viewer", paths[0][0]);
    }

    [Fact]
    public void PathsToRoot_Should_TieBreakByLexicographic_When_TwoSameLengthPaths()
    {
        var resolver = Build(new[]
        {
            Edge("Query.z", "T"),
            Edge("Query.a", "T"),
        });
        var paths = resolver.PathsToRoot("T", maxPaths: 5);
        Assert.True(paths.Count >= 2);
        Assert.Equal("Query.a", paths[0][0]);
        Assert.Equal("Query.z", paths[1][0]);
    }

    [Fact]
    public void Closure_Should_ExpandConnectionWrappers_When_EnabledByDefault()
    {
        var resolver = Build(
            edges: new[]
            {
                Edge("Query.users", "UserConnection"),
                Edge("UserConnection.edges", "UserEdge"),
            },
            objectLikeTypes: new[] { "User", "UserConnection", "UserEdge", "Query" });

        var closure = resolver.Closure(new[] { "User" }, expandConnectionWrappers: true);
        // The closure should reach Query.users via the UserConnection wrapper.
        Assert.Contains("Query.users", closure);
    }

    [Fact]
    public void Closure_Should_NotExpandWrappers_When_Disabled()
    {
        var resolver = Build(
            edges: new[]
            {
                Edge("Query.users", "UserConnection"),
            },
            objectLikeTypes: new[] { "User", "UserConnection", "Query" });
        var closure = resolver.Closure(new[] { "User" }, expandConnectionWrappers: false);
        Assert.Empty(closure);
    }

    [Fact]
    public void PathsToRoot_Should_FindNoPaths_When_TargetIsUnreachable()
    {
        var resolver = Build(new[]
        {
            Edge("Query.user", "User"),
        });
        var paths = resolver.PathsToRoot("UnknownType");
        Assert.Empty(paths);
    }

    [Fact]
    public void PathsToRoot_Should_ReturnEmpty_When_TargetIsItselfARoot()
    {
        var resolver = Build(new[]
        {
            Edge("Query.user", "User"),
        });
        var paths = resolver.PathsToRoot("Query");
        Assert.Single(paths);
        Assert.Empty(paths[0]);
    }
}
