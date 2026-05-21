namespace Traffic.Properties;

/// <summary>
/// Environment and identity constants for the Traffic subgraph. Centralises
/// values that need to be the same across <c>Program.cs</c>, telemetry and
/// the Fusion source schema configuration.
/// </summary>
public static class Env
{
    /// <summary>
    /// Logical service name used to register the GraphQL endpoint and to
    /// identify the subgraph in the Fusion gateway and OpenTelemetry
    /// exporters.
    /// </summary>
    public const string ServiceName = "traffic-api";
}
