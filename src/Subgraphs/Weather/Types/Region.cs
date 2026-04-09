namespace Weather.Types;

public sealed record Region(RegionName Name)
{
    public double Latitude => Name switch
    {
        RegionName.NORTH => 1.4180,
        RegionName.SOUTH => 1.2580,
        RegionName.EAST => 1.3500,
        RegionName.WEST => 1.3500,
        RegionName.CENTRAL => 1.3500,
        _ => 0
    };

    public double Longitude => Name switch
    {
        RegionName.NORTH => 103.8200,
        RegionName.SOUTH => 103.8200,
        RegionName.EAST => 103.9500,
        RegionName.WEST => 103.7000,
        RegionName.CENTRAL => 103.8260,
        _ => 0
    };

    public IReadOnlyList<Area> GetAreas(Weather.Services.WeatherApiClient client)
        => client.GetAreasInRegion(Name);

    public RegionForecast? GetForecast(Weather.Services.WeatherApiClient client)
        => client.GetRegionForecast(Name);
}
