namespace AirQuality.Types;

[QueryType]
public static partial class RegionQueries
{
    [Lookup, Internal]
    public static Region? GetRegionByName(RegionName name) => new(name);

    public static UvIndex? GetUvIndex(AirQuality.Services.AirQualityApiClient client)
        => client.GetUvIndex();
}
