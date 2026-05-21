namespace Weather.Types;

/// <summary>
/// Hot Chocolate query-type extension exposing root GraphQL fields for browsing
/// Singapore's five NEA weather regions.
/// </summary>
/// <remarks>
/// The class is declared <c>partial</c> so the Hot Chocolate type analyzer can
/// emit query-type registration code at compile time. Region identities are static
/// and reflect the keys used by NEA's 24-hour forecast (north, south, east, west,
/// central).
/// </remarks>
[QueryType]
public static partial class RegionQueries
{
    /// <summary>
    /// Looks up a single <see cref="Region"/> by its <see cref="RegionName"/>.
    /// Marked with <c>[Lookup]</c> so Fusion can resolve <see cref="Region"/>
    /// entities by name across federated subgraphs.
    /// </summary>
    /// <param name="name">The compass-style region identifier to resolve.</param>
    /// <returns>
    /// A newly constructed <see cref="Region"/> wrapping <paramref name="name"/>.
    /// Always non-null for any valid enum value.
    /// </returns>
    [Lookup]
    public static Region? GetRegionByName(RegionName name) => new(name);

    /// <summary>
    /// Returns the full set of Singapore NEA regions: north, south, east, west and
    /// central.
    /// </summary>
    /// <returns>
    /// A read-only list of five <see cref="Region"/> instances, one per
    /// <see cref="RegionName"/> value, in a fixed order.
    /// </returns>
    public static IReadOnlyList<Region> GetRegions()
        => [new(RegionName.NORTH), new(RegionName.SOUTH), new(RegionName.EAST), new(RegionName.WEST), new(RegionName.CENTRAL)];
}
