namespace Weather.Types;

[QueryType]
public static partial class AreaQueries
{
    [Lookup]
    public static Area? GetAreaByName(string name, Weather.Services.WeatherApiClient client)
        => client.GetArea(name);

    public static IReadOnlyList<Area> GetAreas(Weather.Services.WeatherApiClient client)
        => client.GetAllAreas();
}
