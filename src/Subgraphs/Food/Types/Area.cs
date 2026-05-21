namespace Food.Types;

/// <summary>
/// A Singapore planning area (e.g. <c>"Ang Mo Kio"</c>, <c>"Bedok"</c>) extended by the Food
/// subgraph with the hawker centres located inside it.
/// </summary>
/// <remarks>
/// The <c>Area</c> entity is owned by another subgraph in the Hot Chocolate Fusion federation;
/// the Food subgraph contributes the <c>hawkerCentres</c> field via this type. Centres are bucketed
/// into areas at index-build time using <see cref="Services.GeoUtils.FindNearestArea(double, double)"/>.
/// </remarks>
/// <param name="Name">
/// Canonical area name used as the federation key. Compared by ordinal equality against the
/// centroid table in <see cref="Services.GeoUtils"/>.
/// </param>
public sealed record Area(string Name)
{
    /// <summary>
    /// Returns the hawker centres whose coordinates were closest to this area's centroid at index
    /// build time.
    /// </summary>
    /// <param name="store">
    /// The shared <see cref="Services.FoodDataStore"/> singleton that owns the in-memory index of
    /// hawker centres bucketed by area.
    /// </param>
    /// <returns>
    /// A read-only list of <see cref="HawkerCentre"/> values for this area. Returns an empty list
    /// when no hawker centres were bucketed under <see cref="Name"/>.
    /// </returns>
    public IReadOnlyList<HawkerCentre> GetHawkerCentres(Services.FoodDataStore store)
        => store.GetHawkerCentresForArea(Name);
}
