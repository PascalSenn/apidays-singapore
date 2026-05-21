namespace Weather.Types;

/// <summary>
/// A snapshot of the National Environment Agency (NEA) 24-hour weather outlook for
/// a single Singapore <see cref="Region"/>, sourced from the data.gov.sg
/// <c>/v1/environment/24-hour-weather-forecast</c> endpoint.
/// </summary>
/// <remarks>
/// Temperature ranges are expressed in degrees Celsius and humidity ranges in
/// percent relative humidity. Wind speed is reported by NEA in kilometres per hour
/// and is preserved here as the original "low-high km/h" string so callers can
/// display it unchanged. The forecast text is a short human-readable phrase such as
/// "Partly Cloudy (Day)" or "Thundery Showers".
/// </remarks>
/// <param name="Forecast">
/// Short human-readable forecast description for the region (e.g. "Thundery Showers",
/// "Partly Cloudy (Day)"). This is the value pulled from the NEA <c>regions.&lt;name&gt;</c>
/// entry of the first forecast period.
/// </param>
/// <param name="TemperatureLow">
/// Expected daily low air temperature for the region, in degrees Celsius (°C).
/// </param>
/// <param name="TemperatureHigh">
/// Expected daily high air temperature for the region, in degrees Celsius (°C).
/// </param>
/// <param name="HumidityLow">
/// Expected daily low relative humidity for the region, expressed as a percentage
/// (%). Maps to the NEA <c>general.relative_humidity.low</c> field.
/// </param>
/// <param name="HumidityHigh">
/// Expected daily high relative humidity for the region, expressed as a percentage
/// (%). Maps to the NEA <c>general.relative_humidity.high</c> field.
/// </param>
/// <param name="WindSpeed">
/// Expected wind-speed range for the region as a pre-formatted string in the form
/// "<c>low-high km/h</c>" (e.g. "10-20 km/h"). Returns "N/A" if NEA does not provide
/// a usable value.
/// </param>
/// <param name="WindDirection">
/// Expected wind direction for the region as a cardinal/intercardinal label provided
/// by NEA (e.g. "N", "NE", "SSW"). Returns "N/A" if NEA does not provide a value.
/// </param>
public sealed record RegionForecast(
    string Forecast,
    int TemperatureLow,
    int TemperatureHigh,
    int HumidityLow,
    int HumidityHigh,
    string WindSpeed,
    string WindDirection);
