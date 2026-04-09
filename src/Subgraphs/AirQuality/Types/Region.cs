namespace AirQuality.Types;

public sealed record Region(RegionName Name)
{
    public AirQualityReading? GetAirQuality(AirQuality.Services.AirQualityApiClient client)
        => client.GetAirQuality(Name);

    public UvIndex? GetUvIndex(AirQuality.Services.AirQualityApiClient client)
        => client.GetUvIndex();
}
