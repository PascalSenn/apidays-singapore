namespace Dengue.Types;

/// <summary>
/// Federation entity resolvers that allow other subgraphs to extend
/// <see cref="Area"/> with dengue-specific fields.
/// </summary>
/// <remarks>
/// The Dengue subgraph does not own the <c>Area</c> entity; it contributes
/// dengue fields (active clusters, risk level) to an <c>Area</c> declared in
/// another subgraph of the Hot Chocolate Fusion federated graph. The resolver
/// below is internal so it is not surfaced as a public query field.
/// </remarks>
[QueryType]
public static partial class AreaQueries
{
    /// <summary>
    /// Resolves an <see cref="Area"/> reference by its display name. Invoked by
    /// the federation gateway when another subgraph returns an <c>Area</c>
    /// reference and the gateway needs to populate this subgraph's dengue
    /// fields on it.
    /// </summary>
    /// <param name="name">
    /// The canonical area name (for example <c>"Tampines"</c> or
    /// <c>"Bukit Merah"</c>). Must match the names emitted by
    /// <see cref="Services.GeoUtils.FindNearestArea"/>.
    /// </param>
    /// <returns>
    /// A non-null <see cref="Area"/> instance carrying only the supplied name;
    /// the dengue fields are resolved lazily from
    /// <see cref="Services.DengueDataStore"/> when requested.
    /// </returns>
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
