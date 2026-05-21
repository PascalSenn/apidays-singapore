namespace Weather.Types;

/// <summary>
/// A single day's entry in the National Environment Agency (NEA) 4-day weather
/// outlook for Singapore, sourced from the data.gov.sg
/// <c>/v1/environment/4-day-weather-forecast</c> endpoint.
/// </summary>
/// <remarks>
/// Temperature values are in degrees Celsius (°C), humidity in percent (%), and
/// wind speed is preserved as the original "<c>low-high km/h</c>" string from NEA
/// so that callers can display it without re-formatting.
/// </remarks>
/// <param name="Date">
/// The calendar date the forecast applies to (Singapore local time, no time-of-day
/// component). Parsed from the NEA <c>date</c> field; falls back to today's date if
/// the upstream value cannot be parsed.
/// </param>
/// <param name="Forecast">
/// Short human-readable forecast description for the day (e.g. "Thundery Showers",
/// "Partly Cloudy"). Returns "N/A" when NEA does not provide a value.
/// </param>
/// <param name="TemperatureLow">Expected daily low air temperature in degrees Celsius (°C).</param>
/// <param name="TemperatureHigh">Expected daily high air temperature in degrees Celsius (°C).</param>
/// <param name="HumidityLow">Expected daily low relative humidity, as a percentage (%).</param>
/// <param name="HumidityHigh">Expected daily high relative humidity, as a percentage (%).</param>
/// <param name="WindSpeed">
/// Expected wind-speed range as a pre-formatted string in the form
/// "<c>low-high km/h</c>" (e.g. "10-20 km/h"). Returns "N/A" if NEA does not
/// supply a value.
/// </param>
/// <param name="WindDirection">
/// Expected predominant wind direction as a cardinal/intercardinal label
/// (e.g. "N", "NE", "SSW"). Returns "N/A" if NEA does not supply a value.
/// </param>
public sealed record DayForecast(
    DateOnly Date,
    string Forecast,
    int TemperatureLow,
    int TemperatureHigh,
    int HumidityLow,
    int HumidityHigh,
    string WindSpeed,
    string WindDirection);
