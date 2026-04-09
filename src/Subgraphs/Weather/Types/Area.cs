namespace Weather.Types;

public sealed class Area
{
    public required string Name { get; init; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public required RegionName RegionName { get; init; }
    public string? Forecast { get; init; }
}
