using System.Security.Cryptography;
using System.Text;
using HotChocolate.SemanticSearch;
using Microsoft.Extensions.AI;
using Xunit;

namespace SemanticSearch.Tests;

/// <summary>
/// Deterministic coverage that the slice provider drops descriptions by default
/// and re-includes them only when explicitly asked. Uses a hash-based embedding
/// generator so the test needs no embedding cache / network.
/// </summary>
public class SchemaSliceDescriptionTests
{
    private const string Sdl = """
        "The root query."
        type Query {
            "Find a user by id."
            user(id: ID!): User
        }

        "A registered user."
        type User {
            id: ID!
            name: String!
        }
        """;

    [Fact]
    public async Task SliceWithSnapshot_Should_OmitDescriptions_When_IncludeDescriptionsNotSet()
    {
        var (snapshot, queryEmbedding) = await BuildAsync();

        var result = SchemaSliceProvider.SliceWithSnapshot(snapshot, "find user", queryEmbedding);

        Assert.NotEmpty(result.Sdl);
        Assert.Contains("type Query", result.Sdl);
        Assert.DoesNotContain("The root query.", result.Sdl);
        Assert.DoesNotContain("Find a user by id.", result.Sdl);
        Assert.DoesNotContain("A registered user.", result.Sdl);
    }

    [Fact]
    public async Task SliceWithSnapshot_Should_KeepDescriptions_When_IncludeDescriptionsSet()
    {
        var (snapshot, queryEmbedding) = await BuildAsync();

        var result = SchemaSliceProvider.SliceWithSnapshot(
            snapshot, "find user", queryEmbedding, includeDescriptions: true);

        // The Query root type is always retained, so its description is a stable anchor.
        Assert.Contains("The root query.", result.Sdl);
    }

    private static async Task<(SchemaSliceIndexSnapshot Snapshot, ReadOnlyMemory<float> Query)> BuildAsync()
    {
        var generator = new HashEmbeddingGenerator();
        var snapshot = await SchemaSnapshotBuilder.BuildAsync(Sdl, generator);
        var embedding = await generator.GenerateAsync(new[] { "find user" });
        return (snapshot, embedding[0].Vector);
    }

    private sealed class HashEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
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
                embeddings.Add(new Embedding<float>(Vector(value)));
            }
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }

        private static float[] Vector(string text)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
            var vector = new float[Dimensions];
            for (var i = 0; i < Dimensions; i++)
            {
                // Keep components strictly positive so no vector is degenerate (zero).
                vector[i] = (bytes[i] / 255f) + 0.001f;
            }
            return vector;
        }
    }
}
