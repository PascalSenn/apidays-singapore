namespace Traffic.Types;

/// <summary>
/// Federated entity representing one of Singapore's planning areas
/// (URA-style subdivisions such as <c>"Bedok"</c> or <c>"Jurong East"</c>).
/// The Traffic subgraph contributes traffic camera, MRT station and taxi
/// availability fields to the shared <c>Area</c> type. The list of
/// recognised area names lives in
/// <see cref="Data.GeoUtils.AreaCentroids"/>.
/// </summary>
/// <param name="Name">
/// Canonical area name, case-insensitive on lookup but rendered exactly as
/// stored in <see cref="Data.GeoUtils.AreaCentroids"/>.
/// </param>
public sealed record Area(string Name)
{
    /// <summary>
    /// Resolves the traffic cameras that fall inside this planning area by
    /// finding, for each camera, the nearest centroid in
    /// <see cref="Data.GeoUtils.AreaCentroids"/> and keeping the ones that
    /// snap to <see cref="Name"/>.
    /// </summary>
    /// <param name="client">
    /// Injected <see cref="Services.TrafficApiClient"/> backing the
    /// data.gov.sg <c>traffic-images</c> feed.
    /// </param>
    /// <returns>
    /// Cameras assigned to this area by the nearest-centroid heuristic.
    /// May be empty for areas that have no LTA cameras (e.g. offshore
    /// islands).
    /// </returns>
    public IReadOnlyList<TrafficCamera> GetTrafficCameras(Services.TrafficApiClient client)
        => client.GetCamerasForArea(Name);

    /// <summary>
    /// Counts the taxis currently reporting available within a fixed radius
    /// of this area's centroid, using the data.gov.sg
    /// <c>taxi-availability</c> GeoJSON feed.
    /// </summary>
    /// <param name="client">
    /// Injected <see cref="Services.TaxiApiClient"/> that owns the
    /// upstream taxi feed and its short-lived in-memory cache.
    /// </param>
    /// <returns>
    /// Number of free taxis within the configured radius of the centroid,
    /// or <c>0</c> if this <see cref="Name"/> is not a known planning
    /// area.
    /// </returns>
    public int GetAvailableTaxis(Services.TaxiApiClient client)
        => client.GetTaxiCountForArea(Name);

    /// <summary>
    /// Returns the MRT and LRT stations curated for this planning area in
    /// <see cref="Data.MrtStationData"/>.
    /// </summary>
    /// <param name="client">
    /// Injected <see cref="Services.TrafficApiClient"/>. Despite the name
    /// the station lookup is served from in-memory seed data, not from a
    /// network call.
    /// </param>
    /// <returns>
    /// All stations registered against this area, or an empty list when
    /// the area has none.
    /// </returns>
    public IReadOnlyList<MrtStation> GetMrtStations(Services.TrafficApiClient client)
        => client.GetStationsForArea(Name);
}
