namespace Parking.Data;

/// <summary>
/// Geographic helpers used to bucket HDB carparks into Singapore planning
/// areas. Holds a static table of area centroids and provides
/// great-circle distance and nearest-area lookups in WGS84.
/// </summary>
public static class GeoUtils
{
    private const double EarthRadiusMeters = 6_371_000.0;

    /// <summary>
    /// Approximate WGS84 centroids for the Singapore planning areas used by
    /// <see cref="FindNearestArea"/>. Coordinates are rough centre points
    /// — they are accurate enough for nearest-centroid bucketing but should
    /// not be treated as authoritative boundary geometry.
    /// </summary>
    /// <example>
    /// <c>("Ang Mo Kio", 1.3750, 103.8500)</c> — <c>Lat</c> and <c>Lng</c>
    /// are WGS84 decimal degrees.
    /// </example>
    public static readonly IReadOnlyList<(string Name, double Lat, double Lng)> AreaCentroids =
    [
        ("Ang Mo Kio", 1.3750, 103.8500),
        ("Bedok", 1.3210, 103.9240),
        ("Bishan", 1.3500, 103.8490),
        ("Boon Lay", 1.3040, 103.7010),
        ("Bukit Batok", 1.3530, 103.7540),
        ("Bukit Merah", 1.2770, 103.8190),
        ("Bukit Panjang", 1.3800, 103.7620),
        ("Bukit Timah", 1.3250, 103.7910),
        ("Central Water Catchment", 1.3800, 103.8050),
        ("Changi", 1.3570, 103.9870),
        ("Choa Chu Kang", 1.3780, 103.7440),
        ("City", 1.2920, 103.8440),
        ("Clementi", 1.3150, 103.7650),
        ("Geylang", 1.3180, 103.8840),
        ("Hougang", 1.3610, 103.8860),
        ("Jalan Bahar", 1.3470, 103.6700),
        ("Jurong East", 1.3330, 103.7420),
        ("Jurong Island", 1.2660, 103.6990),
        ("Jurong West", 1.3400, 103.7090),
        ("Kallang", 1.3120, 103.8620),
        ("Lim Chu Kang", 1.4380, 103.7170),
        ("Mandai", 1.4190, 103.8120),
        ("Marine Parade", 1.3020, 103.8950),
        ("Novena", 1.3200, 103.8380),
        ("Pasir Ris", 1.3700, 103.9480),
        ("Paya Lebar", 1.3580, 103.9140),
        ("Pioneer", 1.3150, 103.6750),
        ("Pulau Tekong", 1.4030, 104.0530),
        ("Pulau Ubin", 1.4040, 103.9600),
        ("Queenstown", 1.2960, 103.7860),
        ("Seletar", 1.4080, 103.8680),
        ("Sembawang", 1.4450, 103.8200),
        ("Sengkang", 1.3870, 103.8910),
        ("Sentosa", 1.2430, 103.8320),
        ("Serangoon", 1.3570, 103.8660),
        ("Southern Islands", 1.2080, 103.8420),
        ("Sungei Kadut", 1.4130, 103.7620),
        ("Tampines", 1.3540, 103.9440),
        ("Tanglin", 1.3080, 103.8130),
        ("Tengah", 1.3740, 103.7220),
        ("Toa Payoh", 1.3340, 103.8560),
        ("Tuas", 1.2940, 103.6350),
        ("Western Islands", 1.2060, 103.7470),
        ("Western Water Catchment", 1.4050, 103.6890),
        ("Woodlands", 1.4320, 103.7870),
        ("Yishun", 1.4180, 103.8390),
    ];

    /// <summary>
    /// Great-circle distance between two WGS84 coordinates using the
    /// haversine formula. Assumes a spherical earth of radius
    /// <c>6,371,000 m</c>, which is accurate to within a few metres at
    /// Singapore latitudes — plenty for bucketing carparks.
    /// </summary>
    /// <param name="lat1">Latitude of the first point in WGS84 decimal degrees.</param>
    /// <param name="lng1">Longitude of the first point in WGS84 decimal degrees.</param>
    /// <param name="lat2">Latitude of the second point in WGS84 decimal degrees.</param>
    /// <param name="lng2">Longitude of the second point in WGS84 decimal degrees.</param>
    /// <returns>
    /// Surface distance between the two points in metres.
    /// </returns>
    public static double Haversine(double lat1, double lng1, double lat2, double lng2)
    {
        var dLat = ToRadians(lat2 - lat1);
        var dLng = ToRadians(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2))
              * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return EarthRadiusMeters * c;
    }

    /// <summary>
    /// Returns the name of the planning area whose centroid in
    /// <see cref="AreaCentroids"/> is closest to the supplied WGS84 point.
    /// Used to bucket carparks into an <see cref="Types.Area"/> when the
    /// upstream <c>car_park_info</c> CSV does not provide one.
    /// </summary>
    /// <param name="lat">Latitude of the query point in WGS84 decimal degrees.</param>
    /// <param name="lng">Longitude of the query point in WGS84 decimal degrees.</param>
    /// <returns>
    /// The <see cref="ValueTuple{T1,T2,T3}.Item1"/> name of the nearest
    /// centroid entry. Distance ties are broken in declaration order,
    /// matching <c>foreach</c> semantics over <see cref="AreaCentroids"/>.
    /// </returns>
    public static string FindNearestArea(double lat, double lng)
    {
        var bestName = AreaCentroids[0].Name;
        var bestDist = double.MaxValue;

        foreach (var (name, cLat, cLng) in AreaCentroids)
        {
            var dist = Haversine(lat, lng, cLat, cLng);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestName = name;
            }
        }

        return bestName;
    }

    private static double ToRadians(double degrees) => degrees * (Math.PI / 180.0);
}
