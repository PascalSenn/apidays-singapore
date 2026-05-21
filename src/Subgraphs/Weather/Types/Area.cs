namespace Weather.Types;

/// <summary>
/// A named Singapore sub-zone used by the National Environment Agency (NEA) when
/// publishing its 2-hour weather forecast on data.gov.sg.
/// </summary>
/// <remarks>
/// Areas correspond to the <c>area_metadata</c> entries of the NEA
/// <c>/v1/environment/2-hour-weather-forecast</c> endpoint (for example "Ang Mo Kio",
/// "Bedok", "Tampines"). Each area lives inside exactly one <see cref="Region"/> and
/// has a representative WGS84 coordinate that the subgraph uses to find the
/// nearest weather station for live readings.
/// </remarks>
public sealed class Area
{
    /// <summary>
    /// Gets the canonical NEA area name (e.g. "Ang Mo Kio", "Bedok", "Pulau Ubin").
    /// This value matches the <c>area</c> string returned by the NEA 2-hour
    /// forecast endpoint.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the WGS84 latitude of the area's representative point, in decimal
    /// degrees. Typical Singapore values fall in the range 1.2 - 1.5.
    /// </summary>
    public double Latitude { get; init; }

    /// <summary>
    /// Gets the WGS84 longitude of the area's representative point, in decimal
    /// degrees. Typical Singapore values fall in the range 103.6 - 104.0.
    /// </summary>
    public double Longitude { get; init; }

    /// <summary>
    /// Gets the <see cref="RegionName"/> of the broader NEA region this area
    /// belongs to. Drives the <see cref="Region"/> resolver exposed via
    /// <see cref="AreaNode.GetRegion"/>.
    /// </summary>
    public required RegionName RegionName { get; init; }

    /// <summary>
    /// Gets the latest NEA 2-hour forecast phrase for this area (e.g. "Cloudy",
    /// "Light Rain", "Partly Cloudy (Day)") or <c>null</c> when no current forecast
    /// is available for the area.
    /// </summary>
    public string? Forecast { get; init; }
}
