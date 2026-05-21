namespace Education.Properties;

/// <summary>
/// Compile-time constants describing the Education subgraph's runtime
/// identity. Used to register the service with the GraphQL server, telemetry,
/// and the Fusion gateway.
/// </summary>
public static class Env
{
    /// <summary>
    /// Stable service name used to identify the Education subgraph in
    /// telemetry, the GraphQL server registry, and the Fusion composition
    /// configuration.
    /// </summary>
    public const string ServiceName = "education-api";
}
