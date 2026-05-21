namespace Traffic.Types;

/// <summary>
/// Root query type contributions for the Traffic subgraph. Exposes
/// island-wide views of LTA traffic cameras and the data.gov.sg
/// <c>taxi-availability</c> feed.
/// </summary>
[QueryType]
public static partial class TrafficQueries
{
    /// <summary>
    /// Returns every active traffic camera island-wide, refreshed from the
    /// data.gov.sg <c>traffic-images</c> dataset and cached in memory for a
    /// short window to avoid hammering the upstream API.
    /// </summary>
    /// <param name="client">
    /// Injected <see cref="Services.TrafficApiClient"/> that owns the
    /// upstream HTTP call and the in-memory cache.
    /// </param>
    /// <returns>
    /// All cameras the most recent poll returned, in arbitrary order. The
    /// list is empty if the upstream call fails.
    /// </returns>
    public static IReadOnlyList<TrafficCamera> GetTrafficCameras(Services.TrafficApiClient client)
        => client.GetAllCameras();

    /// <summary>
    /// Returns the count of taxis currently reporting availability anywhere
    /// in Singapore, taken from the data.gov.sg <c>taxi-availability</c>
    /// GeoJSON feed.
    /// </summary>
    /// <param name="client">
    /// Injected <see cref="Services.TaxiApiClient"/> that fetches and
    /// caches the upstream feed.
    /// </param>
    /// <returns>
    /// Number of available taxis recorded by the most recent poll, or
    /// <c>0</c> if the upstream call fails.
    /// </returns>
    public static int GetTotalAvailableTaxis(Services.TaxiApiClient client)
        => client.GetTotalTaxiCount();
}
