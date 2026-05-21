namespace Housing.Types;

/// <summary>
/// Federated area entity contributed by the Housing subgraph. Carries the
/// HDB-resale view of a Singapore town/area: a precomputed
/// <see cref="ResaleSummary"/> and the most recent
/// <see cref="ResaleTransaction"/> rows from the data.gov.sg HDB Resale Flat
/// Prices dataset.
/// </summary>
/// <param name="Name">
/// Canonical area name keying the subgraph's in-memory store. Derived from
/// the dataset's <c>town</c> field via the
/// <see cref="Services.HousingDataStore"/> town-to-area mapping (e.g.
/// <c>"CENTRAL AREA"</c> becomes <c>"City"</c>, <c>"KALLANG/WHAMPOA"</c>
/// becomes <c>"Kallang"</c>).
/// </param>
public sealed record Area(string Name)
{
    /// <summary>
    /// Resolves the aggregate <see cref="ResaleSummary"/> for this area.
    /// </summary>
    /// <param name="store">
    /// In-process data store that lazily loads the dataset from
    /// <c>Data/cache/resale-prices.json</c> or fetches it from data.gov.sg.
    /// </param>
    /// <returns>
    /// A <see cref="ResaleSummary"/> when at least one transaction exists for
    /// <see cref="Name"/>, otherwise <see langword="null"/>.
    /// </returns>
    public ResaleSummary? GetResaleSummary(Services.HousingDataStore store)
        => store.GetResaleSummary(Name);

    /// <summary>
    /// Returns the most recent resale transactions for this area, ordered by
    /// <c>month</c> descending.
    /// </summary>
    /// <param name="store">
    /// In-process data store that lazily loads the dataset from
    /// <c>Data/cache/resale-prices.json</c> or fetches it from data.gov.sg.
    /// </param>
    /// <param name="limit">
    /// Maximum number of transactions to return. Defaults to <c>10</c>.
    /// </param>
    /// <returns>
    /// Up to <paramref name="limit"/> <see cref="ResaleTransaction"/> records,
    /// or an empty list if the area has no transactions in the loaded
    /// dataset.
    /// </returns>
    public IReadOnlyList<ResaleTransaction> GetRecentTransactions(Services.HousingDataStore store, int limit = 10)
        => store.GetRecentTransactions(Name, limit);
}
