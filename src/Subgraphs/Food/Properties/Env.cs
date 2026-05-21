namespace Food.Properties;

/// <summary>
/// Compile-time constants describing the Food subgraph host environment.
/// </summary>
/// <remarks>
/// Values exposed here are used to wire up tracing, schema registration, and OpenTelemetry
/// resource attributes during application startup.
/// </remarks>
public static class Env
{
    /// <summary>
    /// Stable service identifier used to register the Food subgraph with Hot Chocolate, OpenAPI,
    /// and the OpenTelemetry resource. Must remain stable so that exported schema documents and
    /// distributed traces correlate across releases.
    /// </summary>
    public const string ServiceName = "food-api";
}
