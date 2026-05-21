namespace Demographics.Properties;

/// <summary>
/// Compile-time environment constants for the Demographics subgraph.
/// </summary>
/// <remarks>
/// These values are consumed by Hot Chocolate, the OpenTelemetry exporters and
/// the Hot Chocolate Fusion composition tooling so that every subgraph in the
/// apidays-singapore platform exposes a stable, well-known service identity.
/// </remarks>
public static class Env
{
    /// <summary>
    /// The logical service name registered with Hot Chocolate and the
    /// ChilliCream service discovery layer. Used as the GraphQL schema name
    /// for the Demographics subgraph during Fusion composition and as the
    /// activity source name for tracing.
    /// </summary>
    public const string ServiceName = "demographics-api";
}
