using System.ClientModel;
using HotChocolate.Execution.Configuration;
using HotChocolate.Fusion.Configuration;
using HotChocolate.SemanticSearch;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;
using OpenAI;

namespace Microsoft.Extensions.DependencyInjection;

public static class OpenAISemanticSearchExtensions
{
    public static IFusionGatewayBuilder AddSemanticSchemaSlice(
        this IFusionGatewayBuilder builder,
        string openAiApiKey,
        Func<IServiceProvider, VectorStore> vectorStoreFactory,
        string model = "text-embedding-3-small",
        int dimensions = 1536,
        Action<SchemaSliceOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(openAiApiKey);
        ArgumentNullException.ThrowIfNull(vectorStoreFactory);

        return builder.AddSemanticSchemaSlice(
            sp =>
            {
                var client = new OpenAIClient(new ApiKeyCredential(openAiApiKey));
                return client.GetEmbeddingClient(model).AsIEmbeddingGenerator(dimensions);
            },
            vectorStoreFactory,
            options =>
            {
                options.Dimensions = dimensions;
                configure?.Invoke(options);
            });
    }

    /// <summary>
    /// OpenAI-flavored overload of <see cref="AddSemanticSchemaSlice"/> for
    /// regular HotChocolate servers (non-Fusion).
    /// </summary>
    public static IRequestExecutorBuilder AddSemanticSchemaSlice(
        this IRequestExecutorBuilder builder,
        string openAiApiKey,
        Func<IServiceProvider, VectorStore> vectorStoreFactory,
        string model = "text-embedding-3-small",
        int dimensions = 1536,
        Action<SchemaSliceOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(openAiApiKey);
        ArgumentNullException.ThrowIfNull(vectorStoreFactory);

        return builder.AddSemanticSchemaSlice(
            sp =>
            {
                var client = new OpenAIClient(new ApiKeyCredential(openAiApiKey));
                return client.GetEmbeddingClient(model).AsIEmbeddingGenerator(dimensions);
            },
            vectorStoreFactory,
            options =>
            {
                options.Dimensions = dimensions;
                configure?.Invoke(options);
            });
    }

    public static IFusionGatewayBuilder AddSemanticSchemaSearch(
        this IFusionGatewayBuilder builder,
        string openAiApiKey,
        Func<IServiceProvider, VectorStore> vectorStoreFactory,
        string model = "text-embedding-3-small",
        int dimensions = 1536,
        Action<SemanticSchemaSearchOptions>? configure = null
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrEmpty(openAiApiKey);
        ArgumentNullException.ThrowIfNull(vectorStoreFactory);

        return builder.AddSemanticSchemaSearch(
            sp =>
            {
                var client = new OpenAIClient(new ApiKeyCredential(openAiApiKey));
                return client.GetEmbeddingClient(model).AsIEmbeddingGenerator(dimensions);
            },
            vectorStoreFactory,
            options =>
            {
                options.Dimensions = dimensions;
                configure?.Invoke(options);
            }
        );
    }
}
