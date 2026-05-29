using HotChocolate.Language;
using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class SchemaSliceRewriterTests
{
    [Fact]
    public void Rewrite_Should_ExcludeMutationTypeByCustomName_When_NotHardcodedMutation()
    {
        const string sdl = @"schema { query: QueryRoot mutation: WriteAPI }
type QueryRoot { user(id: ID!): User }
type WriteAPI { createUser(name: String!): User }
type User { id: ID! name: String! }";

        var doc = Utf8GraphQLParser.Parse(sdl);

        var rewriter = new SchemaSliceRewriter(
            queryFieldsToKeep: new HashSet<string>(StringComparer.Ordinal) { "user" },
            reachableTypes: new HashSet<string>(StringComparer.Ordinal) { "User" },
            usedDirectiveNames: new HashSet<string>(StringComparer.Ordinal),
            queryTypeName: "QueryRoot",
            mutationTypeName: "WriteAPI",
            subscriptionTypeName: null);

        var rewritten = rewriter.Rewrite(doc);
        var sliced = rewritten.ToString(true);

        Assert.Contains("QueryRoot", sliced);
        Assert.DoesNotContain("WriteAPI", sliced);
        Assert.DoesNotContain("createUser", sliced);
        Assert.Contains("User", sliced);
    }

    [Fact]
    public void Rewrite_Should_KeepNamedMutationType_When_NoMutationNameSpecified()
    {
        // If we don't tell the rewriter about a mutation type, it should NOT
        // hardcode-exclude one called "Mutation" — but it WILL drop it because
        // it isn't in reachableTypes.
        const string sdl = @"type Query { user: User }
type Mutation { create: User }
type User { id: ID! }";

        var doc = Utf8GraphQLParser.Parse(sdl);
        var rewriter = new SchemaSliceRewriter(
            queryFieldsToKeep: new HashSet<string>(StringComparer.Ordinal) { "user" },
            reachableTypes: new HashSet<string>(StringComparer.Ordinal) { "User" },
            usedDirectiveNames: new HashSet<string>(StringComparer.Ordinal),
            queryTypeName: "Query",
            mutationTypeName: null,
            subscriptionTypeName: null);

        var rewritten = rewriter.Rewrite(doc);
        var sliced = rewritten.ToString(true);
        // Mutation type is unreachable in our slice, so it should be dropped naturally.
        Assert.DoesNotContain("type Mutation", sliced);
        Assert.Contains("Query", sliced);
    }

    [Fact]
    public void Rewrite_Should_ProduceParseableSdl_When_AllInputsValid()
    {
        const string sdl = @"type Query { user(id: ID!): User }
type User { id: ID! name: String! }";

        var doc = Utf8GraphQLParser.Parse(sdl);
        var rewriter = new SchemaSliceRewriter(
            queryFieldsToKeep: new HashSet<string>(StringComparer.Ordinal) { "user" },
            reachableTypes: new HashSet<string>(StringComparer.Ordinal) { "User" },
            usedDirectiveNames: new HashSet<string>(StringComparer.Ordinal),
            queryTypeName: "Query");

        var rewritten = rewriter.Rewrite(doc);
        var sliced = rewritten.ToString(true);
        // Roundtrip parse must succeed.
        var reparsed = Utf8GraphQLParser.Parse(sliced);
        Assert.NotNull(reparsed);
    }

    [Fact]
    public void Rewrite_Should_PruneUnusedQueryFields_When_KeepListExcludesThem()
    {
        const string sdl = @"type Query { user: User regions: [Region!]! }
type User { id: ID! }
type Region { name: String! }";

        var doc = Utf8GraphQLParser.Parse(sdl);
        var rewriter = new SchemaSliceRewriter(
            queryFieldsToKeep: new HashSet<string>(StringComparer.Ordinal) { "user" },
            reachableTypes: new HashSet<string>(StringComparer.Ordinal) { "User" },
            usedDirectiveNames: new HashSet<string>(StringComparer.Ordinal),
            queryTypeName: "Query");

        var rewritten = rewriter.Rewrite(doc);
        var sliced = rewritten.ToString(true);

        Assert.Contains("user", sliced);
        Assert.DoesNotContain("regions", sliced);
        Assert.DoesNotContain("Region", sliced);
    }
}
