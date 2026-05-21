namespace AirQuality.Properties;

/// <summary>
/// Compile-time environment constants for the AirQuality subgraph.
/// </summary>
/// <remarks>
/// These values are used to identify the service to the GraphQL gateway,
/// telemetry exporters, and Hot Chocolate Fusion composition tooling so that
/// every subgraph in the apidays-singapore platform has a stable name.
/// </remarks>
public static class Env
{
    /// <summary>
    /// The logical service name registered with Hot Chocolate and the
    /// ChilliCream service discovery layer. Used as the GraphQL schema name
    /// for the AirQuality subgraph during Fusion composition.
    /// </summary>
    public const string ServiceName = "airquality-api";
}
