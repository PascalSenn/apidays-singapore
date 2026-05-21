namespace Demographics.Types;

/// <summary>
/// GraphQL query root extensions for the federated <see cref="Area"/> entity
/// in the Demographics subgraph.
/// </summary>
/// <remarks>
/// This type contributes the entity-lookup field that Hot Chocolate Fusion
/// uses to resolve an <see cref="Area"/> by its federation key during query
/// planning. The lookup itself is marked <c>Internal</c> so it does not
/// appear on the public composed schema; it is only invoked by the gateway
/// when stitching this subgraph's <see cref="Area"/> extensions onto an
/// <see cref="Area"/> contributed by another subgraph.
/// </remarks>
[QueryType]
public static partial class AreaQueries
{
    /// <summary>
    /// Federation entity-lookup resolver: materialises an <see cref="Area"/>
    /// instance from its <see cref="Area.Name"/> key so that this subgraph's
    /// extension fields (such as <see cref="Area.GetPopulation"/>) can be
    /// resolved against it.
    /// </summary>
    /// <param name="name">
    /// The planning-area name acting as the federation key. Must match the
    /// title-cased name used across the federated schema (for example
    /// <c>"Ang Mo Kio"</c> or the synthetic <c>"City"</c>).
    /// </param>
    /// <returns>
    /// A new <see cref="Area"/> with the given <paramref name="name"/>.
    /// The lookup itself never returns <c>null</c>; absence of demographic
    /// data is surfaced downstream by <see cref="Area.GetPopulation"/>
    /// returning <c>null</c>.
    /// </returns>
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
