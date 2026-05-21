using Traffic.Types;

namespace Traffic.Data;

/// <summary>
/// Curated, in-memory catalogue of MRT and LRT stations indexed by their
/// Singapore planning area. The Traffic subgraph uses this to answer the
/// "what stations are in this area" question without needing a live LTA
/// feed.
/// </summary>
/// <remarks>
/// The list is hand-picked rather than exhaustive — it covers the major
/// interchange and end-of-line stations relevant to the demo's planning
/// areas. Coordinates are approximate.
/// </remarks>
public static class MrtStationData
{
    /// <summary>
    /// Backing list of <c>(station, area)</c> pairs. The area string
    /// matches a planning area name in
    /// <see cref="GeoUtils.AreaCentroids"/>.
    /// </summary>
    private static readonly List<(MrtStation Station, string Area)> _stations =
    [
        (new MrtStation("Orchard", 1.3043, 103.8322, 12), "Tanglin"),
        (new MrtStation("City Hall", 1.2932, 103.8523, 10), "City"),
        (new MrtStation("Raffles Place", 1.2837, 103.8516, 14), "City"),
        (new MrtStation("Marina Bay", 1.2764, 103.8546, 8), "City"),
        (new MrtStation("Bayfront", 1.2814, 103.8592, 6), "City"),
        (new MrtStation("Dhoby Ghaut", 1.2987, 103.8459, 10), "City"),
        (new MrtStation("Jurong East", 1.3331, 103.7422, 6), "Jurong East"),
        (new MrtStation("Tampines", 1.3534, 103.9453, 8), "Tampines"),
        (new MrtStation("Bedok", 1.3240, 103.9301, 6), "Bedok"),
        (new MrtStation("Ang Mo Kio", 1.3700, 103.8495, 6), "Ang Mo Kio"),
        (new MrtStation("Woodlands", 1.4370, 103.7865, 6), "Woodlands"),
        (new MrtStation("Bishan", 1.3513, 103.8492, 8), "Bishan"),
        (new MrtStation("Toa Payoh", 1.3327, 103.8473, 6), "Toa Payoh"),
        (new MrtStation("Queenstown", 1.2947, 103.8060, 4), "Queenstown"),
        (new MrtStation("Buona Vista", 1.3074, 103.7900, 6), "Queenstown"),
        (new MrtStation("Clementi", 1.3151, 103.7652, 4), "Clementi"),
        (new MrtStation("Serangoon", 1.3497, 103.8736, 10), "Serangoon"),
        (new MrtStation("Hougang", 1.3713, 103.8925, 4), "Hougang"),
        (new MrtStation("Sengkang", 1.3917, 103.8953, 6), "Sengkang"),
        (new MrtStation("Punggol", 1.4053, 103.9024, 6), "Sengkang"),
        (new MrtStation("Pasir Ris", 1.3731, 103.9493, 4), "Pasir Ris"),
        (new MrtStation("Sembawang", 1.4491, 103.8201, 4), "Sembawang"),
        (new MrtStation("Yishun", 1.4293, 103.8351, 6), "Yishun"),
        (new MrtStation("Novena", 1.3204, 103.8438, 6), "Novena"),
        (new MrtStation("Bukit Panjang", 1.3784, 103.7641, 4), "Bukit Panjang"),
        (new MrtStation("Choa Chu Kang", 1.3854, 103.7446, 4), "Choa Chu Kang"),
        (new MrtStation("Boon Lay", 1.3387, 103.7064, 4), "Boon Lay"),
        (new MrtStation("Kallang", 1.3114, 103.8714, 4), "Kallang"),
        (new MrtStation("Paya Lebar", 1.3180, 103.8932, 8), "Paya Lebar"),
        (new MrtStation("Changi Airport", 1.3574, 103.9885, 4), "Changi"),
    ];

    /// <summary>
    /// Case-insensitive index from planning-area name to the stations it
    /// contains. Built once in the static constructor from
    /// <see cref="_stations"/>.
    /// </summary>
    private static readonly Dictionary<string, List<MrtStation>> _byArea;

    /// <summary>
    /// Builds <see cref="_byArea"/> from <see cref="_stations"/>. Runs
    /// once on type initialisation.
    /// </summary>
    static MrtStationData()
    {
        _byArea = new Dictionary<string, List<MrtStation>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (station, area) in _stations)
        {
            if (!_byArea.TryGetValue(area, out var list))
            {
                list = [];
                _byArea[area] = list;
            }

            list.Add(station);
        }
    }

    /// <summary>
    /// Returns the curated MRT/LRT stations registered against a planning
    /// area.
    /// </summary>
    /// <param name="area">
    /// Planning area name as used by <see cref="GeoUtils.AreaCentroids"/>,
    /// case-insensitive (e.g. <c>"Sengkang"</c>).
    /// </param>
    /// <returns>
    /// All stations in <paramref name="area"/>. Empty list when the area
    /// has no station entries.
    /// </returns>
    public static IReadOnlyList<MrtStation> GetStationsForArea(string area)
        => _byArea.TryGetValue(area, out var list) ? list : [];
}
