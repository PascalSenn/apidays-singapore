namespace Healthcare.Properties;

/// <summary>
/// Compile-time constants describing the Healthcare subgraph's runtime
/// identity. Used when registering the GraphQL schema with the federation
/// host and other infrastructure components that need a stable service name.
/// </summary>
public static class Env
{
    /// <summary>
    /// Stable service name for the Healthcare subgraph as advertised to the
    /// Hot Chocolate Fusion gateway, OpenTelemetry, and service discovery.
    /// </summary>
    public const string ServiceName = "healthcare-api";
}
