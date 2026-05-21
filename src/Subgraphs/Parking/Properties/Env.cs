namespace Parking.Properties;

/// <summary>
/// Compile-time constants describing the Parking subgraph host. Centralised
/// so service registration, telemetry, and Fusion configuration can share
/// the same identifiers.
/// </summary>
public static class Env
{
    /// <summary>
    /// Stable name of the Parking subgraph. Used as the Hot Chocolate
    /// schema name and as the service identifier in Aspire / telemetry.
    /// </summary>
    public const string ServiceName = "parking-api";
}
