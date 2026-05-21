namespace Traffic.Types;

/// <summary>
/// Root query type contributions that wire the Traffic subgraph into Hot
/// Chocolate Fusion. The single lookup here lets other subgraphs reference
/// an <see cref="Area"/> by its planning-area name and resolve traffic
/// fields through the federation gateway.
/// </summary>
[QueryType]
public static partial class AreaQueries
{
    /// <summary>
    /// Federation lookup for an <see cref="Area"/> entity. Marked
    /// <c>[Internal]</c> so it is reachable only through the Fusion gateway
    /// during entity resolution and stays out of the public subgraph
    /// schema.
    /// </summary>
    /// <param name="name">
    /// Singapore planning area name as exposed on <see cref="Area.Name"/>,
    /// e.g. <c>"Tampines"</c> or <c>"City"</c>.
    /// </param>
    /// <returns>
    /// An <see cref="Area"/> stub carrying just the supplied name. Field
    /// resolvers on <see cref="Area"/> hydrate cameras, MRT stations and
    /// taxi counts lazily through <see cref="Services.TrafficApiClient"/>
    /// and <see cref="Services.TaxiApiClient"/>.
    /// </returns>
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
