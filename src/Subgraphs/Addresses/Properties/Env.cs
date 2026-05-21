namespace Addresses.Properties;

/// <summary>
/// Environment-wide constants for the Addresses subgraph (service identity used by
/// telemetry, service discovery, and the Fusion gateway transport configuration).
/// </summary>
public static class Env
{
    /// <summary>
    /// Stable service name advertised to Aspire and Fusion. Must match the name used
    /// in <c>schema-settings.json</c> and in the AppHost composition.
    /// </summary>
    public const string ServiceName = "addresses-api";
}
