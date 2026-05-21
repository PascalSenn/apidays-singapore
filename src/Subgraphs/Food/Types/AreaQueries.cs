namespace Food.Types;

/// <summary>
/// GraphQL root query extensions for entity lookups against the federated <c>Area</c> type.
/// </summary>
/// <remarks>
/// The Food subgraph does not own the <c>Area</c> entity, so the lookup is marked
/// <c>@internal</c> via the <see cref="InternalAttribute"/>. It exists so that Hot Chocolate
/// Fusion can resolve hawker centre data for an <see cref="Area"/> reference produced by another
/// subgraph (the "Areas" key) without ever exposing the lookup to clients directly.
/// </remarks>
[QueryType]
public static partial class AreaQueries
{
    /// <summary>
    /// Reconstructs an <see cref="Area"/> reference from its key so that other subgraphs in the
    /// federation can request hawker centres for the area.
    /// </summary>
    /// <param name="name">
    /// The canonical area name used as the federation key. Must match one of the centroid names
    /// listed in <see cref="Services.GeoUtils"/> (e.g. <c>"Ang Mo Kio"</c>, <c>"Bedok"</c>).
    /// </param>
    /// <returns>
    /// A new <see cref="Area"/> wrapping <paramref name="name"/>. Always non-null because the
    /// lookup performs no validation; downstream resolvers simply return an empty list when the
    /// name does not match any indexed hawker centres.
    /// </returns>
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
