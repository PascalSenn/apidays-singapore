namespace Weather.Types;

/// <summary>
/// Hot Chocolate query-type extension exposing root GraphQL fields for
/// Singapore-wide weather outlooks that are not specific to a single region or
/// area.
/// </summary>
/// <remarks>
/// The class is declared <c>partial</c> so the Hot Chocolate type analyzer can
/// emit query-type registration code at compile time. Data is sourced from the
/// NEA endpoints on data.gov.sg.
/// </remarks>
[QueryType]
public static partial class WeatherQueries
{
    /// <summary>
    /// Returns the National Environment Agency's (NEA) 4-day weather outlook for
    /// Singapore, with one <see cref="DayForecast"/> entry per upcoming day.
    /// </summary>
    /// <param name="client">
    /// The <see cref="Services.WeatherApiClient"/> used to fetch and cache the NEA
    /// <c>/v1/environment/4-day-weather-forecast</c> payload from data.gov.sg.
    /// </param>
    /// <returns>
    /// A read-only list of four day-by-day forecasts (temperature in °C, humidity
    /// in %, wind speed as a "<c>low-high km/h</c>" string, wind direction as a
    /// cardinal label). Returns an empty list if the upstream NEA payload is
    /// missing or empty.
    /// </returns>
    public static IReadOnlyList<DayForecast> GetFourDayForecast(Weather.Services.WeatherApiClient client)
        => client.GetFourDayForecast();
}
