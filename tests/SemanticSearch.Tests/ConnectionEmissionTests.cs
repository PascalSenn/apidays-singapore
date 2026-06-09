using HotChocolate.SemanticSearch;
using Microsoft.Extensions.AI;
using Xunit;

namespace SemanticSearch.Tests;

/// <summary>
/// Deterministic coverage for the te-rootfix connection mechanisms (§6.2 / §6.3),
/// exercised directly against a Relay-style snapshot — no dependence on retrieval
/// or embeddings (the post-selection emission is pure graph structure).
/// </summary>
public class ConnectionEmissionTests
{
    private const string Sdl = """
        type Query {
            repository(name: String!): Repository
            issues: IssueConnection
        }
        type Repository {
            name: String!
            issues: IssueConnection
            releases: ReleaseConnection
        }
        type IssueConnection {
            totalCount: Int!
            nodes: [Issue!]!
            edges: [IssueEdge!]!
            pageInfo: PageInfo!
        }
        type IssueEdge { cursor: String! node: Issue }
        type Issue { title: String! state: String! }
        type ReleaseConnection { totalCount: Int! nodes: [Release!]! }
        type Release { tagName: String! }
        type PageInfo { hasNextPage: Boolean! }
        """;

    private static Task<SchemaSliceIndexSnapshot> SnapshotAsync()
        => SchemaSnapshotBuilder.BuildAsync(Sdl, new ConstEmbeddingGenerator());

    [Fact]
    public async Task ConnectionTraversal_Should_AddNodesEdgesAndEdgeNode_ForSelectedConnection()
    {
        var snap = await SnapshotAsync();
        var coords = new HashSet<string>(StringComparer.Ordinal) { "Repository.issues" };

        SeededTypeTreeStrategy.EmitConnectionTraversal(coords, snap);

        // Repository.issues returns IssueConnection -> its traversal fields are forced in.
        Assert.Contains("IssueConnection.nodes", coords);
        Assert.Contains("IssueConnection.edges", coords);
        Assert.Contains("IssueEdge.node", coords);
    }

    [Fact]
    public async Task RootEntry_Should_EmitRootField_When_ReturnTypeIsSelected()
    {
        var snap = await SnapshotAsync();
        var coords = new HashSet<string>(StringComparer.Ordinal) { "Repository.name" };

        SeededTypeTreeStrategy.EmitRootEntries(coords, snap);

        Assert.Contains("Query.repository", coords); // returns the selected Repository
    }

    [Fact]
    public async Task RootEntry_Should_EmitConnectionRoot_When_NodeTypeIsSelected()
    {
        var snap = await SnapshotAsync();
        var coords = new HashSet<string>(StringComparer.Ordinal) { "Issue.title" };

        SeededTypeTreeStrategy.EmitRootEntries(coords, snap);

        // Query.issues -> IssueConnection whose node type Issue is selected.
        Assert.Contains("Query.issues", coords);
    }

    private sealed class ConstEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = values
                .Select(_ => new Embedding<float>(new[] { 0.1f, 0.2f, 0.3f }))
                .ToList();
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
