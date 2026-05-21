namespace Housing.Properties;

/// <summary>
/// Build-time constants describing the Housing subgraph's identity within the
/// Hot Chocolate Fusion-federated platform.
/// </summary>
public static class Env
{
    /// <summary>
    /// Logical service name used when registering the GraphQL schema with the
    /// Hot Chocolate request executor. Surfaced to telemetry, schema
    /// publishing, and Fusion composition.
    /// </summary>
    public const string ServiceName = "housing-api";
}
