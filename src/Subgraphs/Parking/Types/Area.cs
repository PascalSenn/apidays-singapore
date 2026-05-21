namespace Parking.Types;

/// <summary>
/// A Singapore planning area (e.g. <c>"Ang Mo Kio"</c>, <c>"Tampines"</c>)
/// surfaced as a Fusion-federated entity. The Parking subgraph contributes
/// carpark coverage for the area; other subgraphs contribute their own
/// area-keyed data and the gateway joins them by <see cref="Name"/>.
/// </summary>
/// <param name="Name">
/// Canonical planning area name. Carparks are bucketed into an area by
/// nearest-centroid lookup against the table in
/// <see cref="Data.GeoUtils.AreaCentroids"/>.
/// </param>
public sealed record Area(string Name)
{
    /// <summary>
    /// Resolves every <see cref="Carpark"/> whose nearest planning-area
    /// centroid matches <see cref="Name"/>.
    /// </summary>
    /// <param name="client">
    /// Singleton <see cref="Services.ParkingService"/> wired in by Hot
    /// Chocolate's service injection; encapsulates the cached carpark
    /// directory and live availability poll.
    /// </param>
    /// <returns>
    /// Carparks located in this area, with current total / available lot
    /// counts from the most recent data.gov.sg poll.
    /// </returns>
    public IReadOnlyList<Carpark> GetCarparks(Services.ParkingService client)
        => client.GetCarparksForArea(Name);

    /// <summary>
    /// Computes an aggregated <see cref="CarparkSummary"/> across every
    /// carpark in this planning area.
    /// </summary>
    /// <param name="client">
    /// Singleton <see cref="Services.ParkingService"/> wired in by Hot
    /// Chocolate's service injection.
    /// </param>
    /// <returns>
    /// A <see cref="CarparkSummary"/> with total carpark count, total
    /// physical lot capacity, and currently available lots.
    /// </returns>
    public CarparkSummary GetCarparkSummary(Services.ParkingService client)
        => client.GetCarparkSummary(Name);
}
