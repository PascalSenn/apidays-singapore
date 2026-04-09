namespace Weather.Types;

[QueryType]
public static partial class WeatherQueries
{
    public static IReadOnlyList<DayForecast> GetFourDayForecast(Weather.Services.WeatherApiClient client)
        => client.GetFourDayForecast();
}
