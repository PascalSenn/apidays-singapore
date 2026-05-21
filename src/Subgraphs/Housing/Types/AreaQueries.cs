namespace Housing.Types;

/// <summary>
/// Root query surface for the Housing subgraph. Exposes the Fusion lookup
/// used by the gateway to hydrate <see cref="Area"/> entities from the
/// federated graph.
/// </summary>
[QueryType]
public static partial class AreaQueries
{
    /// <summary>
    /// Federation entity lookup for <see cref="Area"/>. Marked internal so
    /// the field is reserved for inter-subgraph resolution and is not part of
    /// the public client-facing schema.
    /// </summary>
    /// <param name="name">
    /// Canonical Singapore town/area name (e.g. <c>"Bishan"</c>, <c>"Kallang"</c>,
    /// <c>"City"</c>). Matches the values produced by the
    /// <c>town</c>-to-area mapping in <see cref="Services.HousingDataStore"/>.
    /// </param>
    /// <returns>
    /// An <see cref="Area"/> reference carrying only <paramref name="name"/>;
    /// summary and transaction fields are resolved on demand by
    /// <see cref="Area.GetResaleSummary"/> and
    /// <see cref="Area.GetRecentTransactions"/>.
    /// </returns>
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
