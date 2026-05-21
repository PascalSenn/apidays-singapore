namespace Weather.Properties;

/// <summary>
/// Compile-time environment constants for the Weather subgraph.
/// </summary>
/// <remarks>
/// Centralises identifiers that the subgraph reports to the wider Fusion gateway
/// (for example as the GraphQL schema name used when composing the federated
/// supergraph). Keeping them in one place makes it easy to spot mismatches between
/// the runtime service identity and the composition manifest.
/// </remarks>
public static class Env
{
    /// <summary>
    /// The service / schema name reported by the Weather subgraph to Hot
    /// Chocolate's <c>AddGraphQL</c> registration. Used by the Fusion gateway to
    /// identify this subgraph in the composed supergraph.
    /// </summary>
    public const string ServiceName = "weather-api";
}
