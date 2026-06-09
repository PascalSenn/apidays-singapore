using HotChocolate.Language;
using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class SchemaSliceRewriterTests
{
    private static DocumentNode Slice(
        string sdl,
        string[] selectedCoordinates,
        string queryTypeName = "Query",
        string? mutationTypeName = null,
        string? subscriptionTypeName = null)
    {
        var doc = Utf8GraphQLParser.Parse(sdl);
        var rewriter = new SchemaSliceRewriter(
            selectedCoordinates,
            queryTypeName,
            mutationTypeName,
            subscriptionTypeName);
        return rewriter.Rewrite(doc);
    }

    [Fact]
    public void Rewrite_Should_KeepOnlySelectedFields_When_TypeHasManyFields()
    {
        const string sdl = @"type Query { repository(name: String!): Repository }
type Repository { id: ID! name: String! stargazerCount: Int! diskUsage: Int! commit: Commit }
type Commit { oid: String! message: String! author: GitActor }
type GitActor { name: String! email: String! avatarUrl: String! }";

        // kNN picked Commit.author + the closure bridged it to the root.
        var sliced = Slice(
            sdl,
            ["Query.repository", "Repository.commit", "Commit.author"]).ToString(true);

        // Selected fields are present.
        Assert.Contains("repository", sliced);
        Assert.Contains("commit: Commit", sliced);
        Assert.Contains("author: GitActor", sliced);

        // Non-selected sibling fields are pruned away.
        Assert.DoesNotContain("stargazerCount", sliced);
        Assert.DoesNotContain("diskUsage", sliced);
        Assert.DoesNotContain("message", sliced);
        Assert.DoesNotContain("oid", sliced);

        // The frontier return type GitActor is rendered as a single-field stub —
        // its first scalar field — so the reference is not dangling, but its full
        // body (email, avatarUrl) is not emitted.
        Assert.Contains("type GitActor", sliced);
        Assert.Contains("name: String!", sliced);
        Assert.DoesNotContain("email", sliced);
        Assert.DoesNotContain("avatarUrl", sliced);

        // Result is valid GraphQL.
        Assert.NotNull(Utf8GraphQLParser.Parse(sliced));
    }

    [Fact]
    public void Rewrite_Should_NotTransitivelyExpand_When_FieldReturnsHubType()
    {
        // Query.viewer -> User, but User has a field linking to a giant hub type
        // that must NOT be pulled in just because User is reachable.
        const string sdl = @"type Query { viewer: User }
type User { login: String! repositories: RepositoryConnection }
type RepositoryConnection { totalCount: Int! nodes: [Repository!]! }
type Repository { name: String! owner: Organization }
type Organization { name: String! membersWithRole: MemberConnection }
type MemberConnection { totalCount: Int! }";

        var sliced = Slice(sdl, ["Query.viewer", "User.login"]).ToString(true);

        Assert.Contains("viewer: User", sliced);
        Assert.Contains("login: String!", sliced);
        // The hub chain below User must be gone — User.repositories was not selected.
        Assert.DoesNotContain("RepositoryConnection", sliced);
        Assert.DoesNotContain("Organization", sliced);
        Assert.DoesNotContain("MemberConnection", sliced);
        Assert.NotNull(Utf8GraphQLParser.Parse(sliced));
    }

    [Fact]
    public void Rewrite_Should_ExcludeMutationType_When_NamedByCustomName()
    {
        const string sdl = @"schema { query: QueryRoot mutation: WriteAPI }
type QueryRoot { user(id: ID!): User }
type WriteAPI { createUser(name: String!): User }
type User { id: ID! name: String! }";

        var sliced = Slice(
            sdl,
            ["QueryRoot.user", "User.name"],
            queryTypeName: "QueryRoot",
            mutationTypeName: "WriteAPI").ToString(true);

        Assert.Contains("QueryRoot", sliced);
        Assert.DoesNotContain("WriteAPI", sliced);
        Assert.DoesNotContain("createUser", sliced);
        Assert.Contains("name: String!", sliced);
    }

    [Fact]
    public void Rewrite_Should_PruneUnselectedRootFields_When_OtherRootsExist()
    {
        const string sdl = @"type Query { user: User regions: [Region!]! }
type User { id: ID! }
type Region { name: String! }";

        var sliced = Slice(sdl, ["Query.user", "User.id"]).ToString(true);

        Assert.Contains("user", sliced);
        Assert.DoesNotContain("regions", sliced);
        Assert.DoesNotContain("Region", sliced);
        Assert.NotNull(Utf8GraphQLParser.Parse(sliced));
    }

    [Fact]
    public void Rewrite_Should_KeepInputTypesWhole_When_SelectedFieldHasInputArg()
    {
        const string sdl = @"type Query { search(filter: SearchFilter!): Result }
input SearchFilter { term: String! limit: Int kind: Kind }
enum Kind { USER REPO }
type Result { count: Int! }";

        var sliced = Slice(sdl, ["Query.search", "Result.count"]).ToString(true);

        Assert.Contains("input SearchFilter", sliced);
        Assert.Contains("term: String!", sliced);
        Assert.Contains("limit: Int", sliced);
        Assert.Contains("enum Kind", sliced);
        Assert.NotNull(Utf8GraphQLParser.Parse(sliced));
    }
}
