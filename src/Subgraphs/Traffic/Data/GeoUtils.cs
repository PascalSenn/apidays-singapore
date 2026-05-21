namespace Traffic.Data;

/// <summary>
/// Geographic helpers shared by the Traffic subgraph's services. Holds the
/// catalogue of Singapore planning-area centroids and the math used to
/// snap arbitrary WGS84 points to a planning area or to count points
/// inside a radius.
/// </summary>
public static class GeoUtils
{
    /// <summary>
    /// Mean Earth radius in metres, used by the haversine formula. Picked
    /// for distance calculations of a few kilometres; precision is more
    /// than enough at planning-area scale.
    /// </summary>
    private const double EarthRadiusMeters = 6_371_000.0;

    /// <summary>
    /// Canonical list of Singapore planning-area centroids, used to
    /// associate arbitrary WGS84 points with a planning area by
    /// nearest-centroid match. Coordinates are approximate, sufficient for
    /// the demo's nearest-area heuristic.
    /// </summary>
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
    /// Case-insensitive lookup from area name to its centroid coordinates,
    /// derived from <see cref="AreaCentroids"/>.
    /// </summary>
    private static readonly Dictionary<string, (double Lat, double Lng)> _centroidLookup =
        AreaCentroids.ToDictionary(a => a.Name, a => (a.Lat, a.Lng), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Computes the great-circle distance between two WGS84 points using
    /// the haversine formula.
    /// </summary>
    /// <param name="lat1">
    /// Latitude of point A, WGS84 decimal degrees north.
    /// </param>
    /// <param name="lng1">
    /// Longitude of point A, WGS84 decimal degrees east.
    /// </param>
    /// <param name="lat2">
    /// Latitude of point B, WGS84 decimal degrees north.
    /// </param>
    /// <param name="lng2">
    /// Longitude of point B, WGS84 decimal degrees east.
    /// </param>
    /// <returns>
    /// Surface distance between the two points in metres.
    /// </returns>
    /// <example>
    /// <code>
    /// var metres = GeoUtils.Haversine(1.2932, 103.8523, 1.3043, 103.8322);
    /// </code>
    /// </example>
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
    /// Returns the name of the planning area in <see cref="AreaCentroids"/>
    /// whose centroid is closest to the supplied point. Cheap O(n) scan;
    /// the centroid list is small enough that an index is not warranted.
    /// </summary>
    /// <param name="lat">
    /// Latitude of the query point, WGS84 decimal degrees north.
    /// </param>
    /// <param name="lng">
    /// Longitude of the query point, WGS84 decimal degrees east.
    /// </param>
    /// <returns>
    /// The name of the nearest planning area. Always returns a value
    /// because <see cref="AreaCentroids"/> is non-empty.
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

    /// <summary>
    /// Tries to fetch the centroid for a named planning area.
    /// </summary>
    /// <param name="areaName">
    /// Planning area name as registered in <see cref="AreaCentroids"/>.
    /// Matched case-insensitively.
    /// </param>
    /// <param name="lat">
    /// On success, the centroid latitude in WGS84 decimal degrees north.
    /// Set to <c>0</c> when no match is found.
    /// </param>
    /// <param name="lng">
    /// On success, the centroid longitude in WGS84 decimal degrees east.
    /// Set to <c>0</c> when no match is found.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when <paramref name="areaName"/> matches a
    /// known planning area; otherwise <see langword="false"/>.
    /// </returns>
    public static bool TryGetCentroid(string areaName, out double lat, out double lng)
    {
        if (_centroidLookup.TryGetValue(areaName, out var centroid))
        {
            lat = centroid.Lat;
            lng = centroid.Lng;
            return true;
        }

        lat = 0;
        lng = 0;
        return false;
    }

    /// <summary>
    /// Counts how many of the supplied points fall within a radius around
    /// a centre point, using <see cref="Haversine(double, double, double, double)"/>
    /// for distance.
    /// </summary>
    /// <param name="points">
    /// Latitude/longitude tuples in WGS84 decimal degrees.
    /// </param>
    /// <param name="centerLat">
    /// Centre latitude, WGS84 decimal degrees north.
    /// </param>
    /// <param name="centerLng">
    /// Centre longitude, WGS84 decimal degrees east.
    /// </param>
    /// <param name="radiusMeters">
    /// Radius around the centre to count inside, in metres. Inclusive at
    /// the boundary.
    /// </param>
    /// <returns>
    /// Number of points whose haversine distance to the centre is at most
    /// <paramref name="radiusMeters"/>.
    /// </returns>
    public static int CountPointsWithinRadius(
        IReadOnlyList<(double Lat, double Lng)> points,
        double centerLat,
        double centerLng,
        double radiusMeters)
    {
        var count = 0;

        foreach (var (lat, lng) in points)
        {
            if (Haversine(lat, lng, centerLat, centerLng) <= radiusMeters)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Converts an angle in degrees to radians.
    /// </summary>
    /// <param name="degrees">Angle in degrees.</param>
    /// <returns>The same angle expressed in radians.</returns>
    private static double ToRadians(double degrees) => degrees * (Math.PI / 180.0);
}
