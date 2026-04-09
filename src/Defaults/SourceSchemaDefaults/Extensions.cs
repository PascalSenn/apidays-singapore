using HotChocolate.Execution.Configuration;

namespace SourceSchemaDefaults;

public static class Extensions
{
    public static IRequestExecutorBuilder AddDefaultSettings(this IRequestExecutorBuilder builder)
    {
        builder.AddInstrumentation();
        builder.ModifyCostOptions(x => x.EnforceCostLimits = false);
        builder.ExportSchemaOnStartup();
        return builder;
    }
}
