namespace Dengue.Properties;

/// <summary>
/// Compile-time constants describing the runtime environment of the Dengue
/// subgraph (service identity, well-known keys, etc.).
/// </summary>
public static class Env
{
    /// <summary>
    /// The stable service name used for telemetry, OpenTelemetry resource
    /// attributes and federation registration. Must match the name the
    /// Fusion gateway expects for this subgraph.
    /// </summary>
    public const string ServiceName = "dengue-api";
}
