using HotChocolate.Language;
using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

public class SchemaDescriptionStripperTests
{
    private const string Sdl = """
        "The root query."
        type Query {
            "Look up a user by id."
            user("the user id" id: ID!): User
        }

        "A registered user."
        type User {
            "The user's id."
            id: ID!
            "The user's display name."
            name: String!
            role: Role
        }

        "A user's role."
        enum Role {
            "An administrator."
            ADMIN
            MEMBER
        }

        "Filter for users."
        input UserFilter {
            "Match by name."
            name: String
        }

        "An RFC 3339 date-time."
        scalar DateTime
        """;

    [Fact]
    public void Strip_Should_RemoveAllDescriptions_When_DocumentHasThem()
    {
        var document = Utf8GraphQLParser.Parse(Sdl);

        var stripped = SchemaDescriptionStripper.Strip(document).ToString(true);

        // Descriptions (rendered as string literals) must be gone.
        Assert.DoesNotContain("\"", stripped);
        Assert.DoesNotContain("The root query.", stripped);
        Assert.DoesNotContain("Look up a user by id.", stripped);
        Assert.DoesNotContain("the user id", stripped);
        Assert.DoesNotContain("An administrator.", stripped);
        Assert.DoesNotContain("Match by name.", stripped);
        Assert.DoesNotContain("RFC 3339", stripped);
    }

    [Fact]
    public void Strip_Should_PreserveTypesFieldsAndStructure_When_RemovingDescriptions()
    {
        var document = Utf8GraphQLParser.Parse(Sdl);

        var stripped = SchemaDescriptionStripper.Strip(document).ToString(true);

        Assert.Contains("type Query", stripped);
        Assert.Contains("user(id: ID!): User", stripped);
        Assert.Contains("type User", stripped);
        Assert.Contains("name: String!", stripped);
        Assert.Contains("enum Role", stripped);
        Assert.Contains("ADMIN", stripped);
        Assert.Contains("input UserFilter", stripped);
        Assert.Contains("scalar DateTime", stripped);

        // The result must still be valid GraphQL.
        Assert.NotNull(Utf8GraphQLParser.Parse(stripped));
    }

    [Fact]
    public void Strip_Should_BeIdempotent_When_DocumentHasNoDescriptions()
    {
        var once = SchemaDescriptionStripper.Strip(Utf8GraphQLParser.Parse(Sdl));
        var twice = SchemaDescriptionStripper.Strip(once);

        Assert.Equal(once.ToString(true), twice.ToString(true));
    }

    [Fact]
    public void Strip_Should_PruneDirectives_UsagesAndDefinitions()
    {
        const string sdl = """
            directive @auth(role: String!) on FIELD_DEFINITION | OBJECT
            directive @tag(name: String!) repeatable on FIELD_DEFINITION

            type Query @auth(role: "admin") {
                user(id: ID! @tag(name: "key")): User @deprecated(reason: "use viewer")
                viewer: User
            }

            type User {
                name: String! @tag(name: "pii")
            }

            enum Role {
                ADMIN @deprecated
                MEMBER
            }
            """;

        var stripped = SchemaDescriptionStripper.Strip(Utf8GraphQLParser.Parse(sdl)).ToString(true);

        // No directive usages and no directive definitions survive.
        Assert.DoesNotContain("@", stripped);
        Assert.DoesNotContain("directive ", stripped);

        // The structure is otherwise intact and still parses.
        Assert.Contains("type Query", stripped);
        Assert.Contains("user(id: ID!): User", stripped);
        Assert.Contains("name: String!", stripped);
        Assert.Contains("ADMIN", stripped);
        Assert.NotNull(Utf8GraphQLParser.Parse(stripped));
    }

    [Fact]
    public void Strip_Should_PruneDirectives_EvenWhenDescriptionsKept()
    {
        const string sdl = """
            "The root."
            type Query @auth {
                "a field" ping: String @deprecated
            }
            directive @auth on OBJECT
            """;

        var stripped = SchemaDescriptionStripper
            .Strip(Utf8GraphQLParser.Parse(sdl), stripDescriptions: false)
            .ToString(true);

        Assert.DoesNotContain("@", stripped);          // directives gone
        Assert.DoesNotContain("directive ", stripped);
        Assert.Contains("The root.", stripped);         // descriptions kept
        Assert.Contains("a field", stripped);
    }
}
