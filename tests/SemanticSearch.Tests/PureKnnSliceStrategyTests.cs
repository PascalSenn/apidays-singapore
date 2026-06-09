using System.Security.Cryptography;
using System.Text;
using HotChocolate.Language;
using HotChocolate.SemanticSearch;
using Microsoft.Extensions.AI;
using Xunit;

namespace SemanticSearch.Tests;

/// <summary>
/// Deterministic coverage for the pure-kNN slice strategy. A coordinate-keyed
/// embedding generator gives every field a unique vector derived from its
/// coordinate, so a query embedding for a chosen coordinate is an exact (cosine
/// = 1) match — letting us assert top-K selection and the paths-to-root closure
/// without any embedding cache / network.
/// </summary>
public class PureKnnSliceStrategyTests
{
    private const string Sdl = """
        type Query {
            user(id: ID!): User
            posts: [Post!]!
        }

        type User {
            id: ID!
            name: String!
            profile: Profile
        }

        type Profile {
            bio: String!
            avatarUrl: String!
        }

        type Post {
            title: String!
        }
        """;

    [Fact]
    public async Task Run_Should_PickTopKAndCloseToRoot_When_DeepFieldIsClosest()
    {
        var generator = new CoordinateEmbeddingGenerator();
        var snapshot = await SchemaSnapshotBuilder.BuildAsync(Sdl, generator);
        var query = await generator.GenerateAsync(new[] { "Profile.bio" });

        var result = PureKnnSliceStrategy.Run(
            snapshot,
            query[0].Vector,
            new KnnSliceConfig { K = 1 });

        // The single nearest coordinate is the one we targeted.
        Assert.Equal(1, result.HitCount);
        Assert.Equal("Profile.bio", result.Diagnostics.Hits[0].Coordinate);
        Assert.Contains("Profile.bio", result.SelectedCoordinates);

        // Closure walked Profile -> User -> Query so the slice is reachable.
        Assert.Contains("User.profile", result.SelectedCoordinates);
        Assert.Contains("Query.user", result.SelectedCoordinates);
        Assert.True(result.Diagnostics.ClosureAdded > 0);
    }

    [Fact]
    public async Task Run_Should_LimitSelectionToK_When_KIsSmall()
    {
        var generator = new CoordinateEmbeddingGenerator();
        var snapshot = await SchemaSnapshotBuilder.BuildAsync(Sdl, generator);
        var query = await generator.GenerateAsync(new[] { "Post.title" });

        var result = PureKnnSliceStrategy.Run(
            snapshot,
            query[0].Vector,
            new KnnSliceConfig { K = 1 });

        Assert.Equal(1, result.HitCount);
        Assert.Equal(1, result.Diagnostics.SelectedBeforeClosure);
        Assert.Equal("Post.title", result.Diagnostics.Hits[0].Coordinate);
        Assert.Contains("Query.posts", result.SelectedCoordinates);
    }

    [Fact]
    public async Task SliceWithSnapshot_Should_ProduceReachableSdl_When_AllFieldsSelected()
    {
        var generator = new CoordinateEmbeddingGenerator();
        var snapshot = await SchemaSnapshotBuilder.BuildAsync(Sdl, generator);
        var query = await generator.GenerateAsync(new[] { "Query.user" });

        var result = PureKnnSliceStrategy.Run(snapshot, query[0].Vector, new KnnSliceConfig { K = 100 });

        // Render the pure-kNN selection through the coordinate-driven slicer.
        var rewriter = new SchemaSliceRewriter(
            result.SelectedCoordinates,
            snapshot.QueryRoot,
            snapshot.MutationRoot,
            snapshot.SubscriptionRoot);
        var sdl = rewriter.Rewrite(snapshot.ParsedDocument.Value).ToString(true);

        Assert.Contains("type Query", sdl);
        Assert.NotNull(Utf8GraphQLParser.Parse(sdl));
    }

    /// <summary>
    /// Maps each chunk text to a unique deterministic vector keyed by the
    /// coordinate it begins with (e.g. "Profile.bio: String!" -> "Profile.bio").
    /// Querying with the bare coordinate string yields the same vector, so it is
    /// an exact cosine match for that field.
    /// </summary>
    private sealed class CoordinateEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        private const int Dimensions = 16;

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var embeddings = new List<Embedding<float>>();
            foreach (var value in values)
            {
                embeddings.Add(new Embedding<float>(Vector(ExtractCoordinate(value))));
            }
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }

        private static string ExtractCoordinate(string text)
        {
            var firstLine = text.Split('\n')[0];
            var cut = firstLine.IndexOfAny(['(', ':']);
            return (cut >= 0 ? firstLine[..cut] : firstLine).Trim();
        }

        private static float[] Vector(string coordinate)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(coordinate));
            var vector = new float[Dimensions];
            for (var i = 0; i < Dimensions; i++)
            {
                vector[i] = (bytes[i] / 255f) + 0.001f;
            }
            return vector;
        }
    }
}
