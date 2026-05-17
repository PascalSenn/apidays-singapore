using HotChocolate.Fusion.Configuration;
using HotChocolate.SemanticSearch;
using HotChocolate.SemanticSearch.InMemory;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Extension methods for registering in-memory semantic search.
/// </summary>
public static class InMemorySemanticSearchExtensions
{
    /// <summary>
    /// Adds semantic schema search backed by an in-memory vector store.
    /// </summary>
    /// <param name="builder">The request executor builder.</param>
    /// <param name="embeddingFactory">A factory to create the embedding generator.</param>
    /// <param name="configure">Optional configuration for semantic search options.</param>
    /// <returns>The builder for chaining.</returns>
    public static IFusionGatewayBuilder AddSemanticSchemaSearchInMemory(
        this IFusionGatewayBuilder builder,
        Func<IServiceProvider, IEmbeddingGenerator<string, Embedding<float>>> embeddingFactory,
        Action<SemanticSchemaSearchOptions>? configure = null
    )
    {
        return builder.AddSemanticSchemaSearch(
            embeddingFactory,
            _ => new InMemoryVectorStore(),
            configure
        );
    }
}
