namespace Food.Types;

/// <summary>
/// GraphQL root query extensions exposed by the Food subgraph.
/// </summary>
/// <remarks>
/// Every field declared here is grafted onto the federated <c>Query</c> type by Hot Chocolate's
/// type extension model. The underlying data is the NEA hawker centres GeoJSON dataset hosted on
/// data.gov.sg, accessed through <see cref="Services.FoodDataStore"/>.
/// </remarks>
[QueryType]
public static partial class FoodQueries
{
    /// <summary>
    /// Returns every hawker centre known to the subgraph, with no filtering or pagination applied.
    /// </summary>
    /// <param name="store">
    /// The shared <see cref="Services.FoodDataStore"/> singleton that owns the in-memory index of
    /// hawker centres loaded from the data.gov.sg dataset.
    /// </param>
    /// <returns>
    /// A read-only list of <see cref="HawkerCentre"/> values. The list is empty when the upstream
    /// download failed and no cached dataset is present on disk.
    /// </returns>
    public static IReadOnlyList<HawkerCentre> GetAllHawkerCentres(Services.FoodDataStore store)
        => store.GetAllHawkerCentres();
}
