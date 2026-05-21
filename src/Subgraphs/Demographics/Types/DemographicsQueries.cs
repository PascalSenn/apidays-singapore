namespace Demographics.Types;

/// <summary>
/// GraphQL query root extensions for the Demographics subgraph. Exposes
/// platform-wide demographic aggregates that are not scoped to a single
/// <see cref="Area"/>.
/// </summary>
/// <remarks>
/// Figures returned by this query type are derived from the SingStat
/// planning-area resident-population dataset published on data.gov.sg, as
/// loaded and cached by <see cref="Services.DemographicsDataStore"/>.
/// </remarks>
[QueryType]
public static partial class DemographicsQueries
{
    /// <summary>
    /// Returns the total resident population of Singapore, computed as the
    /// sum of resident headcounts across every planning area known to the
    /// subgraph (with the central <c>City</c> area aggregated as described
    /// on <see cref="Population"/>).
    /// </summary>
    /// <param name="store">
    /// The injected <see cref="Services.DemographicsDataStore"/> that holds
    /// the cached SingStat planning-area population data.
    /// </param>
    /// <returns>
    /// The total resident headcount (Singapore citizens and permanent
    /// residents) across all planning areas. Excludes the non-resident
    /// workforce. Returns <c>0</c> if the underlying dataset has not yet
    /// been populated.
    /// </returns>
    public static int GetTotalPopulation(Services.DemographicsDataStore store)
        => store.GetTotalPopulation();
}
