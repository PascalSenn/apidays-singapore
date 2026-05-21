namespace Food.Services;

/// <summary>
/// Lightweight geographic helpers used to bucket hawker centres into Singapore planning areas.
/// </summary>
/// <remarks>
/// <para>
/// The class is backed by a hard-coded table of approximate centroid coordinates for the 46
/// Singapore planning areas (Ang Mo Kio through Yishun). The table is intentionally embedded as a
/// constant so that index construction in <see cref="FoodDataStore"/> does not require any
/// additional dataset or external service.
/// </para>
/// <para>
/// Distances are computed with the haversine formula assuming a spherical Earth of radius 6371
/// km. This is more than precise enough for the purpose of bucketing points within Singapore where
/// curvature error is negligible.
/// </para>
/// </remarks>
public static class GeoUtils
{
    private static readonly (string Name, double Lat, double Lng)[] AreaCentroids =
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
        ("Yishun", 1.4180, 103.8390)
    ];

    /// <summary>
    /// Finds the Singapore planning area whose centroid is closest to the supplied coordinates.
    /// </summary>
    /// <remarks>
    /// Iterates the centroid table once, computing the haversine great-circle distance to each
    /// candidate and tracking the minimum. Used by <see cref="FoodDataStore"/> at index build
    /// time to bucket every hawker centre into an area.
    /// </remarks>
    /// <param name="lat">
    /// WGS84 latitude in decimal degrees (positive north of the equator). Typically between
    /// roughly <c>1.20</c> and <c>1.47</c> for Singapore coordinates.
    /// </param>
    /// <param name="lng">
    /// WGS84 longitude in decimal degrees (positive east of the prime meridian). Typically
    /// between roughly <c>103.6</c> and <c>104.1</c> for Singapore coordinates.
    /// </param>
    /// <returns>
    /// The canonical name of the nearest planning area (e.g. <c>"Ang Mo Kio"</c>). Always returns
    /// a non-null, non-empty string because the centroid table is non-empty.
    /// </returns>
    public static string FindNearestArea(double lat, double lng)
    {
        var nearest = AreaCentroids[0];
        var minDist = HaversineDistance(lat, lng, nearest.Lat, nearest.Lng);

        for (var i = 1; i < AreaCentroids.Length; i++)
        {
            var dist = HaversineDistance(lat, lng, AreaCentroids[i].Lat, AreaCentroids[i].Lng);
            if (dist < minDist)
            {
                minDist = dist;
                nearest = AreaCentroids[i];
            }
        }

        return nearest.Name;
    }

    private static double HaversineDistance(double lat1, double lng1, double lat2, double lng2)
    {
        const double r = 6371.0;
        var dLat = ToRadians(lat2 - lat1);
        var dLng = ToRadians(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2))
                  * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return r * c;
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180.0;
}
