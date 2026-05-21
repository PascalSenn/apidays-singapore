using HotChocolate;
using HotChocolate.Execution;
using HotChocolate.Fusion.Configuration;
using HotChocolate.SemanticSearch;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.VectorData;

namespace Microsoft.Extensions.DependencyInjection;

public static class SemanticSchemaSearchExtensions
{
    public static IFusionGatewayBuilder AddSemanticSchemaSlice(
        this IFusionGatewayBuilder builder,
        Func<IServiceProvider, IEmbeddingGenerator<string, Embedding<float>>> embeddingFactory,
        Func<IServiceProvider, VectorStore> vectorStoreFactory,
        Action<SchemaSliceOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(embeddingFactory);
        ArgumentNullException.ThrowIfNull(vectorStoreFactory);

        var services = builder.Services;

        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton(embeddingFactory);
        services.TryAddSingleton(vectorStoreFactory);
        services.AddSingleton<SchemaSliceProvider>();
        services.AddSingleton<SchemaSliceWarmupTask>();

        builder.AddWarmupTask(x =>
        {
            return x.GetRootServiceProvider().GetRequiredService<SchemaSliceWarmupTask>();
        });

        return builder;
    }

    public static IFusionGatewayBuilder AddSemanticSchemaSearch(
        this IFusionGatewayBuilder builder,
        Func<IServiceProvider, IEmbeddingGenerator<string, Embedding<float>>> embeddingFactory,
        Func<IServiceProvider, VectorStore> vectorStoreFactory,
        Action<SemanticSchemaSearchOptions>? configure = null
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(embeddingFactory);
        ArgumentNullException.ThrowIfNull(vectorStoreFactory);

        var services = builder.Services;

        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton(embeddingFactory);
        services.TryAddSingleton(vectorStoreFactory);
        services.AddSingleton<SemanticSchemaSearchProvider>();
        services.AddSingleton<SemanticSearchWarmupTask>();

        builder.AddWarmupTask(x =>
        {
            return x.GetRootServiceProvider().GetRequiredService<SemanticSearchWarmupTask>();
        });

        builder.ConfigureSchemaServices(
            (sp, services) =>
            {
                services.AddSingleton<ISchemaSearchProvider>(y =>
                    sp.GetRequiredService<SemanticSchemaSearchProvider>()
                );
            }
        );

        return builder;
    }
}
