using HotChocolate.Types;

namespace Weather.Types;

[ObjectType<Area>]
public static partial class AreaNode
{
    [BindMember(nameof(Area.RegionName))]
    public static Region GetRegion([Parent] Area area) => new(area.RegionName);

    public static WeatherStation? GetNearestStation(
        [Parent] Area area,
        Weather.Services.WeatherApiClient client)
        => client.GetNearestStation(area.Latitude, area.Longitude);
}
