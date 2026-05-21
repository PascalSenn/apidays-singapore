namespace Demographics.Types;

/// <summary>
/// A Singapore planning area as exposed by the Demographics subgraph. Acts as
/// the entry point for resolving the resident <see cref="Population"/>
/// breakdown for a given area.
/// </summary>
/// <remarks>
/// In the federated Fusion schema this type is contributed by multiple
/// subgraphs and joined on <see cref="Name"/>. The Demographics subgraph
/// extends <see cref="Area"/> with population data sourced from the SingStat
/// resident counts published on data.gov.sg.
/// </remarks>
/// <param name="Name">
/// The planning-area name used as the federation key. Matches the
/// title-cased planning-area name from the data.gov.sg dataset, with the
/// special synthetic value <c>"City"</c> covering the central planning
/// areas (Downtown Core, Outram, Rochor, Museum, Singapore River and
/// Straits View) aggregated as a single area.
/// </param>
public sealed record Area(string Name)
{
    /// <summary>
    /// Resolves the resident population breakdown for this planning area.
    /// </summary>
    /// <param name="store">
    /// The injected <see cref="Services.DemographicsDataStore"/> that holds
    /// the cached SingStat planning-area population data.
    /// </param>
    /// <returns>
    /// A <see cref="Population"/> record describing the resident headcount,
    /// ethnicity split and sex split for this area, or <c>null</c> if the
    /// area name is not present in the SingStat dataset.
    /// </returns>
    public Population? GetPopulation(Services.DemographicsDataStore store)
        => store.GetPopulation(Name);
}
