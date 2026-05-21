namespace Weather.Types;

/// <summary>
/// Represents one of the five Singapore regions (north, south, east, west, central)
/// that the National Environment Agency (NEA) uses to publish 24-hour weather
/// forecasts on data.gov.sg.
/// </summary>
/// <remarks>
/// A region is uniquely identified by its <see cref="RegionName"/>. The
/// <see cref="Latitude"/> and <see cref="Longitude"/> properties expose a
/// representative centre point for the region in WGS84 decimal degrees, which is
/// useful for map placement and nearest-station lookups.
/// </remarks>
/// <param name="Name">
/// The compass-style identifier of the region (one of <see cref="RegionName.NORTH"/>,
/// <see cref="RegionName.SOUTH"/>, <see cref="RegionName.EAST"/>,
/// <see cref="RegionName.WEST"/>, <see cref="RegionName.CENTRAL"/>).
/// </param>
public sealed record Region(RegionName Name)
{
    /// <summary>
    /// Gets a representative WGS84 latitude (in decimal degrees) for the region's
    /// approximate centre point.
    /// </summary>
    /// <remarks>
    /// Values are hand-picked anchors near Singapore (latitudes around 1.2 - 1.5)
    /// suitable for map placement and "nearest area" / "nearest station" heuristics.
    /// </remarks>
    public double Latitude => Name switch
    {
        RegionName.NORTH => 1.4180,
        RegionName.SOUTH => 1.2580,
        RegionName.EAST => 1.3500,
        RegionName.WEST => 1.3500,
        RegionName.CENTRAL => 1.3500,
        _ => 0
    };

    /// <summary>
    /// Gets a representative WGS84 longitude (in decimal degrees) for the region's
    /// approximate centre point.
    /// </summary>
    /// <remarks>
    /// Values are hand-picked anchors around Singapore (longitudes around 103.6 - 104.0)
    /// suitable for map placement and proximity calculations.
    /// </remarks>
    public double Longitude => Name switch
    {
        RegionName.NORTH => 103.8200,
        RegionName.SOUTH => 103.8200,
        RegionName.EAST => 103.9500,
        RegionName.WEST => 103.7000,
        RegionName.CENTRAL => 103.8260,
        _ => 0
    };

    /// <summary>
    /// Returns the list of <see cref="Area"/> sub-zones that belong to this region.
    /// </summary>
    /// <param name="client">
    /// The <see cref="Services.WeatherApiClient"/> used to enumerate areas (which also
    /// hydrates each area with its current 2-hour forecast text from NEA).
    /// </param>
    /// <returns>
    /// A read-only list of every <see cref="Area"/> whose <c>RegionName</c> matches
    /// this region. The list is built from the subgraph's static area catalogue and
    /// is never <c>null</c>.
    /// </returns>
    public IReadOnlyList<Area> GetAreas(Weather.Services.WeatherApiClient client)
        => client.GetAreasInRegion(Name);

    /// <summary>
    /// Returns the latest NEA 24-hour aggregate forecast for this region, including
    /// expected temperature, humidity and wind ranges.
    /// </summary>
    /// <param name="client">
    /// The <see cref="Services.WeatherApiClient"/> used to fetch and cache the NEA
    /// <c>/v1/environment/24-hour-weather-forecast</c> response.
    /// </param>
    /// <returns>
    /// A <see cref="RegionForecast"/> describing the current 24-hour outlook for this
    /// region, or <c>null</c> if the upstream NEA service is unreachable or its
    /// payload contains no usable forecast period for this region.
    /// </returns>
    public RegionForecast? GetForecast(Weather.Services.WeatherApiClient client)
        => client.GetRegionForecast(Name);
}
