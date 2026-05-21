namespace Addresses.Services;

/// <summary>
/// Static reference table that maps Singapore's two-digit postal sector code
/// (the first two digits of the six-digit postal code) to a representative
/// district name and a realistic WGS84 centroid for the sector.
/// </summary>
/// <remarks>
/// The mapping follows the SingPost postal sector scheme. The 28 sectors are
/// grouped into 7 broad postal districts; values below combine both — the
/// district name is the most-recognisable HDB/URA planning name within the
/// sector, and the centroid is hand-picked near the geographic centre of
/// each sector so that synthesised addresses always fall on land within
/// Singapore.
/// </remarks>
public static class PostalSectorAtlas
{
    private static readonly IReadOnlyDictionary<string, PostalSector> Sectors = BuildSectors();

    /// <summary>
    /// Returns the sector for a given postal code, falling back to a default
    /// "central Singapore" sector when the code is unknown, malformed, or
    /// not supplied.
    /// </summary>
    /// <param name="postalCode">A Singapore postal code; only the first two
    /// digits are used, additional characters are ignored.</param>
    public static PostalSector Lookup(string? postalCode)
    {
        if (string.IsNullOrWhiteSpace(postalCode) || postalCode.Length < 2)
        {
            return DefaultSector;
        }

        var sectorCode = postalCode[..2];
        return Sectors.TryGetValue(sectorCode, out var sector) ? sector : DefaultSector;
    }

    /// <summary>
    /// Looks up the sector whose centroid is closest to the given coordinates.
    /// Used when only lat/lng are available — for example carparks that
    /// carry SVY21-converted coordinates but no postal code.
    /// </summary>
    public static PostalSector LookupByCoordinates(double lat, double lng)
    {
        PostalSector best = DefaultSector;
        var bestDist = double.MaxValue;
        foreach (var sector in Sectors.Values)
        {
            var d = SquaredDegreeDistance(lat, lng, sector.Latitude, sector.Longitude);
            if (d < bestDist)
            {
                bestDist = d;
                best = sector;
            }
        }
        return best;
    }

    private static double SquaredDegreeDistance(double lat1, double lng1, double lat2, double lng2)
    {
        var dLat = lat1 - lat2;
        var dLng = lng1 - lng2;
        return (dLat * dLat) + (dLng * dLng);
    }

    private static readonly PostalSector DefaultSector =
        new("01", "City", 1.2900, 103.8520);

    private static IReadOnlyDictionary<string, PostalSector> BuildSectors()
    {
        // (sector code, district name, lat, lng)
        var rows = new (string Code, string District, double Lat, double Lng)[]
        {
            // District 01 — Raffles Place / Marina / Cecil
            ("01", "Raffles Place", 1.2845, 103.8510),
            ("02", "Marina", 1.2825, 103.8540),
            ("03", "Cecil Street", 1.2810, 103.8480),
            ("04", "HarbourFront", 1.2655, 103.8200),
            ("05", "Marina South", 1.2745, 103.8635),
            ("06", "City Hall", 1.2935, 103.8520),
            // District 02 — Tanjong Pagar / Chinatown
            ("07", "Chinatown", 1.2835, 103.8430),
            ("08", "Little India", 1.3050, 103.8500),
            ("14", "Geylang", 1.3180, 103.8870),
            ("15", "Katong", 1.3010, 103.9020),
            ("16", "Bedok", 1.3260, 103.9290),
            // District 03 — Queenstown / Tiong Bahru
            ("09", "Tanjong Pagar", 1.2760, 103.8420),
            ("10", "Bukit Timah", 1.3270, 103.7910),
            ("11", "Watten Estate", 1.3290, 103.8070),
            // District 04 — Sentosa / Telok Blangah
            ("12", "Balestier", 1.3260, 103.8470),
            ("13", "Macpherson", 1.3370, 103.8830),
            // District 05 — Pasir Panjang / Hong Leong Garden
            ("17", "Loyang", 1.3690, 103.9750),
            ("18", "Tampines", 1.3540, 103.9440),
            ("19", "Serangoon Gardens", 1.3640, 103.8650),
            // District 06 — City Hall / High Street
            ("20", "Ang Mo Kio", 1.3691, 103.8454),
            ("21", "Upper Bukit Timah", 1.3550, 103.7780),
            ("22", "Jurong", 1.3329, 103.7436),
            ("23", "Hillview", 1.3625, 103.7670),
            ("24", "Lim Chu Kang", 1.4380, 103.7170),
            // District 07 — Beach Road / Bugis
            ("25", "Kranji", 1.4250, 103.7620),
            ("26", "Upper Thomson", 1.3540, 103.8290),
            ("27", "Yishun", 1.4290, 103.8350),
            ("28", "Seletar", 1.4080, 103.8680),
            // Newer / commonly seen sectors
            ("31", "Balestier", 1.3270, 103.8470),
            ("32", "Whampoa", 1.3260, 103.8580),
            ("33", "Bendemeer", 1.3210, 103.8650),
            ("34", "Macpherson", 1.3350, 103.8820),
            ("35", "Geylang", 1.3140, 103.8830),
            ("36", "Aljunied", 1.3210, 103.8880),
            ("37", "Eunos", 1.3210, 103.9030),
            ("38", "Marine Parade", 1.3010, 103.9050),
            ("39", "Bedok South", 1.3160, 103.9410),
            ("40", "East Coast", 1.3070, 103.9230),
            ("41", "Siglap", 1.3120, 103.9180),
            ("42", "Tampines East", 1.3530, 103.9580),
            ("43", "Tampines West", 1.3500, 103.9320),
            ("44", "Pasir Ris", 1.3720, 103.9430),
            ("45", "Loyang", 1.3690, 103.9750),
            ("46", "Bedok", 1.3260, 103.9290),
            ("47", "Bedok Reservoir", 1.3380, 103.9320),
            ("48", "Kembangan", 1.3210, 103.9120),
            ("49", "Changi", 1.3570, 103.9870),
            ("50", "Changi Village", 1.3870, 103.9890),
            ("51", "Pasir Ris", 1.3720, 103.9530),
            ("52", "Tampines", 1.3530, 103.9440),
            ("53", "Hougang", 1.3700, 103.8920),
            ("54", "Punggol", 1.4030, 103.9120),
            ("55", "Sengkang", 1.3870, 103.8910),
            ("56", "Ang Mo Kio Central", 1.3700, 103.8500),
            ("57", "Ang Mo Kio North", 1.3810, 103.8470),
            ("58", "Bishan East", 1.3570, 103.8540),
            ("59", "Bishan", 1.3520, 103.8480),
            ("60", "Jurong East", 1.3340, 103.7430),
            ("61", "Jurong West", 1.3490, 103.7080),
            ("62", "Boon Lay", 1.3360, 103.7060),
            ("63", "Jurong Industrial", 1.3140, 103.7060),
            ("64", "Jurong Pier", 1.3060, 103.7140),
            ("65", "Bukit Batok", 1.3590, 103.7540),
            ("66", "Bukit Batok East", 1.3450, 103.7510),
            ("67", "Hillview", 1.3625, 103.7670),
            ("68", "Choa Chu Kang", 1.3850, 103.7440),
            ("69", "Bukit Panjang", 1.3780, 103.7620),
            ("70", "Tengah", 1.3760, 103.7220),
            ("71", "Bukit Panjang North", 1.3810, 103.7710),
            ("72", "Woodlands", 1.4360, 103.7860),
            ("73", "Woodlands East", 1.4400, 103.8000),
            ("75", "Yishun West", 1.4200, 103.8340),
            ("76", "Yishun Central", 1.4290, 103.8350),
            ("77", "Yishun East", 1.4290, 103.8430),
            ("78", "Sembawang", 1.4490, 103.8200),
            ("79", "Sembawang East", 1.4490, 103.8350),
            ("80", "Punggol", 1.4030, 103.9130),
            ("81", "Sengkang Central", 1.3870, 103.8910),
            ("82", "Hougang Central", 1.3640, 103.8900),
            ("83", "Hougang North", 1.3760, 103.8900)
        };

        var map = new Dictionary<string, PostalSector>(StringComparer.OrdinalIgnoreCase);
        foreach (var (code, district, lat, lng) in rows)
        {
            map[code] = new PostalSector(code, district, lat, lng);
        }
        return map;
    }
}

/// <summary>
/// A Singapore postal sector — identified by its two-digit code and represented
/// by a district name and a realistic WGS84 centroid.
/// </summary>
/// <param name="Code">Two-digit sector code, e.g. <c>"56"</c>.</param>
/// <param name="District">Human-readable district / town for the sector.</param>
/// <param name="Latitude">Centroid latitude in decimal degrees (WGS84).</param>
/// <param name="Longitude">Centroid longitude in decimal degrees (WGS84).</param>
public sealed record PostalSector(string Code, string District, double Latitude, double Longitude);
