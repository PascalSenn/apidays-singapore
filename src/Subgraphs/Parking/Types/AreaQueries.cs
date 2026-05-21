namespace Parking.Types;

/// <summary>
/// Root query type contributions for the Parking subgraph. Exposes the
/// federation entry points that let other subgraphs reference an
/// <see cref="Area"/> by name through Hot Chocolate Fusion.
/// </summary>
[QueryType]
public static partial class AreaQueries
{
    /// <summary>
    /// Federation lookup for an <see cref="Area"/> entity by its
    /// Singapore planning area name. Marked <c>[Internal]</c> so it is only
    /// callable through the Fusion gateway as part of entity resolution and
    /// is not part of the public subgraph schema.
    /// </summary>
    /// <param name="name">
    /// Planning area name (case-sensitive as exposed on
    /// <see cref="Area.Name"/>), for example <c>"Ang Mo Kio"</c>.
    /// </param>
    /// <returns>
    /// An <see cref="Area"/> stub carrying just the supplied name; field
    /// resolvers on <see cref="Area"/> hydrate carpark data lazily from the
    /// data.gov.sg feed.
    /// </returns>
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
