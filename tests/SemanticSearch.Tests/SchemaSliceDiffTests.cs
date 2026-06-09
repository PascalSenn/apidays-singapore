using HotChocolate.Language;
using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class SchemaSliceDiffTests
{
    private const string Slice = """
        schema { query: Query }

        type Query {
            repository(name: String!): Repository
            viewer: User
        }

        type Repository {
            name: String!
            owner: User
        }

        type User {
            login: String!
        }

        type Org {
            id: ID!
        }

        enum Role { ADMIN MEMBER }
        """;

    private const string Existing = """
        type Query {
            repository(name: String!): Repository
        }

        type Repository {
            name: String!
        }

        type Org {
            id: ID!
        }

        enum Role { ADMIN }
        """;

    private static string Diff(string slice, string existing)
    {
        var existingDoc = string.IsNullOrWhiteSpace(existing)
            ? new DocumentNode([])
            : Utf8GraphQLParser.Parse(existing);
        return SchemaSliceDiff.Diff(Utf8GraphQLParser.Parse(slice), existingDoc).ToString(true);
    }

    [Fact]
    public void Diff_Should_ExtendExistingTypes_And_EmitNewOnesInFull()
    {
        var diff = Diff(Slice, Existing);

        // Existing types gain their new members via `extend`.
        Assert.Contains("extend type Query", diff);
        Assert.Contains("viewer: User", diff);
        Assert.Contains("extend type Repository", diff);
        Assert.Contains("owner: User", diff);
        Assert.Contains("extend enum Role", diff);
        Assert.Contains("MEMBER", diff);

        // A wholly new type is emitted in full.
        Assert.Contains("type User", diff);
        Assert.Contains("login: String!", diff);

        // Members the caller already has are NOT repeated.
        Assert.DoesNotContain("repository(name", diff); // Query.repository already known
        Assert.DoesNotContain("ADMIN", diff);            // Role.ADMIN already known

        // An identical type produces nothing.
        Assert.DoesNotContain("Org", diff);

        // The operation block is the caller's — never in the diff.
        Assert.DoesNotContain("schema {", diff);

        // The diff is valid SDL.
        Assert.NotNull(Utf8GraphQLParser.Parse(diff));
    }

    [Fact]
    public void Diff_Should_EmitWholeSlice_When_ExistingIsEmpty()
    {
        var diff = Diff(Slice, "");

        // Nothing is known, so everything is new — no `extend`, full type defs.
        Assert.DoesNotContain("extend", diff);
        Assert.Contains("type Query", diff);
        Assert.Contains("type Repository", diff);
        Assert.Contains("type User", diff);
        Assert.Contains("enum Role", diff);
        Assert.NotNull(Utf8GraphQLParser.Parse(diff));
    }

    [Fact]
    public void Diff_Should_BeEmpty_When_SliceAddsNothing()
    {
        var diff = Diff(Existing, Existing);

        // The slice is a subset of what the caller has → no diff.
        Assert.DoesNotContain("type ", diff);
        Assert.DoesNotContain("extend", diff);
    }
}
