namespace Healthcare.Types;

/// <summary>
/// Internal GraphQL query type that exposes <see cref="Area"/> entity lookups
/// used by Hot Chocolate Fusion to resolve federated references from other
/// subgraphs (for example, when a planning area is referenced by name).
/// </summary>
[QueryType]
public static partial class AreaQueries
{
    /// <summary>
    /// Resolves an <see cref="Area"/> entity by its planning-area name. This is the
    /// federation entity lookup used by Hot Chocolate Fusion and is not intended
    /// to be called directly by public clients.
    /// </summary>
    /// <param name="name">
    /// The Singapore planning area name (e.g. <c>"Bukit Merah"</c>,
    /// <c>"Tampines"</c>) as defined by the centroids in
    /// <see cref="Services.GeoUtils"/>.
    /// </param>
    /// <returns>
    /// A new <see cref="Area"/> instance wrapping the supplied name. The lookup
    /// always succeeds because the area is constructed on demand and only
    /// materialises clinics when its resolvers are invoked.
    /// </returns>
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
