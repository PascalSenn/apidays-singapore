namespace Education.Types;

/// <summary>
/// Federation lookups for the <see cref="Area"/> entity contributed by this
/// subgraph. The Education subgraph extends areas with school-level data
/// (count and list of schools per planning area).
/// </summary>
[QueryType]
public static partial class AreaQueries
{
    /// <summary>
    /// Internal Fusion lookup that materialises an <see cref="Area"/> from
    /// its name. Marked <c>Internal</c> so it does not appear on the public
    /// schema — it is invoked by the gateway when resolving the federated
    /// <c>Area</c> entity from another subgraph.
    /// </summary>
    /// <param name="name">
    /// The planning area name (for example <c>"Tampines"</c>) that keys this
    /// subgraph's view of an area. Comes from the dataset's <c>dgp_code</c>
    /// column, normalised to title case.
    /// </param>
    /// <returns>
    /// An <see cref="Area"/> wrapping <paramref name="name"/>. Always non-null
    /// because the Education subgraph treats any area name as a valid key
    /// (schools are looked up lazily and an unknown area simply resolves to
    /// an empty list).
    /// </returns>
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
