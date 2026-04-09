namespace Weather.Types;

[QueryType]
public static partial class RegionQueries
{
    [Lookup]
    public static Region? GetRegionByName(RegionName name) => new(name);

    public static IReadOnlyList<Region> GetRegions()
        => [new(RegionName.NORTH), new(RegionName.SOUTH), new(RegionName.EAST), new(RegionName.WEST), new(RegionName.CENTRAL)];
}
