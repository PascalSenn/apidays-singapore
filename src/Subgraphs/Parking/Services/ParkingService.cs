using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Parking.Data;
using Parking.Types;

namespace Parking.Services;

/// <summary>
/// Domain service that materialises <see cref="Carpark"/> records by joining
/// two data.gov.sg datasets: the static HDB carpark directory (downloaded
/// once and cached to disk) and the near-real-time carpark availability
/// feed (polled with a short in-memory TTL).
/// </summary>
/// <remarks>
/// Registered as a typed <see cref="HttpClient"/> in <c>Program.cs</c>
/// against <c>https://api.data.gov.sg/</c>. The directory cache lives under
/// <c>Data/cache/carpark-info.json</c> next to the deployed binaries and is
/// repopulated automatically when missing; the availability cache is held
/// in <see cref="IMemoryCache"/> for two minutes per process.
/// </remarks>
public sealed class ParkingService
{
    private static readonly TimeSpan AvailabilityCacheTtl = TimeSpan.FromMinutes(2);
    private const string AvailabilityCacheKey = "parking:availability";
    private const string CarparkInfoDatasetId = "d_23f946fa557947f93a8043bbef41dd09";
    private static readonly string CacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");
    private static readonly string CacheFile = Path.Combine(CacheDir, "carpark-info.json");

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly Lazy<Dictionary<string, CarparkInfo>> _carparkInfo;

    /// <summary>
    /// Creates a new <see cref="ParkingService"/>.
    /// </summary>
    /// <param name="httpClient">
    /// Typed <see cref="HttpClient"/> with its <c>BaseAddress</c> set to
    /// <c>https://api.data.gov.sg/</c>; used both for the availability feed
    /// and (via absolute URL) for the carpark-info dataset download.
    /// </param>
    /// <param name="cache">
    /// Process-wide <see cref="IMemoryCache"/> used to throttle availability
    /// fetches to one request every <c>2</c> minutes.
    /// </param>
    public ParkingService(HttpClient httpClient, IMemoryCache cache)
    {
        _httpClient = httpClient;
        _cache = cache;
        _carparkInfo = new Lazy<Dictionary<string, CarparkInfo>>(() => LoadCarparkInfoAsync().GetAwaiter().GetResult());
    }

    /// <summary>
    /// Returns every <see cref="Carpark"/> whose directory entry falls into
    /// the supplied Singapore planning area, joined with the latest
    /// availability snapshot. Area matching is case-insensitive against the
    /// names produced by <see cref="Data.GeoUtils.FindNearestArea"/>.
    /// </summary>
    /// <param name="area">
    /// Planning area name to filter by, e.g. <c>"Ang Mo Kio"</c>. Carparks
    /// with no matching directory entry — or with no recorded coordinates
    /// — are silently skipped.
    /// </param>
    /// <returns>
    /// Materialised carpark list including the federated
    /// <see cref="Address"/> reference, WGS84 coordinates, and the
    /// <c>lot_type</c>-specific lot counts from the availability feed.
    /// </returns>
    public IReadOnlyList<Carpark> GetCarparksForArea(string area)
    {
        var availability = GetAvailability();
        var info = _carparkInfo.Value;

        var results = new List<Carpark>();

        foreach (var avail in availability)
        {
            if (!info.TryGetValue(avail.CarparkNumber, out var cpInfo))
            {
                continue;
            }

            if (!string.Equals(cpInfo.Area, area, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var (block, street) = ParseCarparkAddress(cpInfo.Address);
            var addressId = AddressId.Encode(
                streetName: street,
                block: block,
                latitude: cpInfo.Latitude,
                longitude: cpInfo.Longitude);

            results.Add(new Carpark(
                avail.CarparkNumber,
                new Address(addressId),
                cpInfo.Latitude,
                cpInfo.Longitude,
                avail.TotalLots,
                avail.AvailableLots,
                avail.LotType,
                cpInfo.CarparkType));
        }

        return results;
    }

    /// <summary>
    /// Aggregates carpark counts and lot capacity for a planning area into
    /// a single <see cref="CarparkSummary"/>. Equivalent to summing over
    /// the result of <see cref="GetCarparksForArea"/>.
    /// </summary>
    /// <param name="area">
    /// Planning area name to summarise, matched case-insensitively against
    /// <see cref="CarparkInfo.Area"/>.
    /// </param>
    /// <returns>
    /// A <see cref="CarparkSummary"/> with the carpark count, total
    /// physical lots, and currently available lots for the area.
    /// </returns>
    public CarparkSummary GetCarparkSummary(string area)
    {
        var carparks = GetCarparksForArea(area);
        return new CarparkSummary(
            carparks.Count,
            carparks.Sum(c => c.TotalLots),
            carparks.Sum(c => c.AvailableLots));
    }

    private IReadOnlyList<AvailabilityRecord> GetAvailability()
        => _cache.GetOrCreate(AvailabilityCacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = AvailabilityCacheTtl;
            return FetchAvailabilityAsync().GetAwaiter().GetResult();
        }) ?? [];

    private async Task<List<AvailabilityRecord>> FetchAvailabilityAsync()
    {
        var records = new List<AvailabilityRecord>();

        try
        {
            JsonDocument doc;
            var availabilityCacheFile = Path.Combine(CacheDir, "carpark-availability.json");

            if (File.Exists(availabilityCacheFile))
            {
                doc = JsonDocument.Parse(await File.ReadAllTextAsync(availabilityCacheFile));
            }
            else
            {
                using var response = await _httpClient.GetAsync("v1/transport/carpark-availability");
                response.EnsureSuccessStatusCode();
                using var stream = await response.Content.ReadAsStreamAsync();
                doc = await JsonDocument.ParseAsync(stream);
            }

            using (doc)
            {
                var items = doc.RootElement.GetProperty("items");
                foreach (var item in items.EnumerateArray())
                {
                    var carparkData = item.GetProperty("carpark_data");
                    foreach (var cp in carparkData.EnumerateArray())
                    {
                        var carparkNumber = cp.GetProperty("carpark_number").GetString() ?? "";
                        var carparkInfo = cp.GetProperty("carpark_info");

                        foreach (var info in carparkInfo.EnumerateArray())
                        {
                            var totalLots = int.TryParse(info.GetProperty("total_lots").GetString(), out var t) ? t : 0;
                            var availableLots = int.TryParse(info.GetProperty("lots_available").GetString(), out var a) ? a : 0;
                            var lotType = info.GetProperty("lot_type").GetString() ?? "C";

                            records.Add(new AvailabilityRecord(carparkNumber, totalLots, availableLots, lotType));
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to fetch carpark availability: {ex.Message}");
        }

        return records;
    }

    private async Task<Dictionary<string, CarparkInfo>> LoadCarparkInfoAsync()
    {
        // Try loading from disk cache first
        if (File.Exists(CacheFile))
        {
            try
            {
                var json = await File.ReadAllTextAsync(CacheFile);
                var cached = JsonSerializer.Deserialize<List<CarparkInfo>>(json);
                if (cached is { Count: > 0 })
                {
                    return cached.ToDictionary(c => c.CarparkNumber, StringComparer.OrdinalIgnoreCase);
                }
            }
            catch
            {
                // Fall through to download
            }
        }

        // Download from data.gov.sg
        var infos = await DownloadCarparkInfoAsync();
        if (infos.Count > 0)
        {
            try
            {
                Directory.CreateDirectory(CacheDir);
                var json = JsonSerializer.Serialize(infos, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(CacheFile, json);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Failed to write carpark cache: {ex.Message}");
            }
        }

        return infos.ToDictionary(c => c.CarparkNumber, StringComparer.OrdinalIgnoreCase);
    }

    private async Task<List<CarparkInfo>> DownloadCarparkInfoAsync()
    {
        var infos = new List<CarparkInfo>();

        try
        {
            // Step 1: Get the download URL
            using var pollResponse = await _httpClient.GetAsync(
                $"https://api-open.data.gov.sg/v1/public/api/datasets/{CarparkInfoDatasetId}/poll-download");
            pollResponse.EnsureSuccessStatusCode();

            using var pollStream = await pollResponse.Content.ReadAsStreamAsync();
            using var pollDoc = await JsonDocument.ParseAsync(pollStream);

            var downloadUrl = pollDoc.RootElement
                .GetProperty("data")
                .GetProperty("url")
                .GetString();

            if (string.IsNullOrEmpty(downloadUrl))
            {
                return infos;
            }

            // Step 2: Download the CSV
            var csvContent = await _httpClient.GetStringAsync(downloadUrl);

            // Step 3: Parse CSV lines
            var lines = csvContent.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 2)
            {
                return infos;
            }

            // Find column indices from header
            var header = ParseCsvLine(lines[0]);
            var colMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < header.Length; i++)
            {
                colMap[header[i].Trim()] = i;
            }

            if (!colMap.TryGetValue("car_park_no", out var colNo)
                || !colMap.TryGetValue("address", out var colAddr)
                || !colMap.TryGetValue("x_coord", out var colX)
                || !colMap.TryGetValue("y_coord", out var colY)
                || !colMap.TryGetValue("car_park_type", out var colType))
            {
                Console.Error.WriteLine("Unexpected CSV column layout for carpark info");
                return infos;
            }

            for (var i = 1; i < lines.Length; i++)
            {
                var fields = ParseCsvLine(lines[i]);
                if (fields.Length <= Math.Max(Math.Max(colNo, colAddr), Math.Max(Math.Max(colX, colY), colType)))
                {
                    continue;
                }

                var carparkNumber = fields[colNo].Trim();
                var address = fields[colAddr].Trim();
                var carparkType = fields[colType].Trim();

                if (!double.TryParse(fields[colX].Trim(), out var easting)
                    || !double.TryParse(fields[colY].Trim(), out var northing))
                {
                    continue;
                }

                if (easting == 0 || northing == 0)
                {
                    continue;
                }

                var (lat, lng) = Svy21.ToWgs84(northing, easting);
                var area = GeoUtils.FindNearestArea(lat, lng);

                infos.Add(new CarparkInfo(carparkNumber, address, lat, lng, carparkType, area));
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to download carpark info: {ex.Message}");
        }

        return infos;
    }

    /// <summary>
    /// Splits an HDB carpark address such as <c>"BLK 123 ANG MO KIO AVE 6"</c>
    /// into a block identifier and a street name. The dataset uses an informal
    /// "BLK &lt;num&gt; &lt;street&gt;" prefix when a block is present and a
    /// plain street name otherwise — both cases are handled here.
    /// </summary>
    private static (string? Block, string Street) ParseCarparkAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return (null, string.Empty);
        }

        var trimmed = address.Trim();
        if (!trimmed.StartsWith("BLK ", StringComparison.OrdinalIgnoreCase))
        {
            return (null, trimmed);
        }

        var afterBlk = trimmed[4..].TrimStart();
        var space = afterBlk.IndexOf(' ');
        if (space <= 0)
        {
            return (null, trimmed);
        }

        var block = afterBlk[..space];
        var street = afterBlk[(space + 1)..].Trim();
        return (block, street);
    }

    private static string[] ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var inQuotes = false;
        var current = new System.Text.StringBuilder();

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];

            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == ',' && !inQuotes)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        fields.Add(current.ToString());
        return fields.ToArray();
    }

    /// <summary>
    /// Flattened in-memory representation of one row from the data.gov.sg
    /// carpark availability feed. One <see cref="AvailabilityRecord"/> is
    /// emitted per <c>(carpark_number, lot_type)</c> combination so the
    /// join with <see cref="CarparkInfo"/> stays one-to-one.
    /// </summary>
    /// <param name="CarparkNumber">
    /// HDB <c>carpark_number</c> identifier, e.g. <c>"AM2"</c>.
    /// </param>
    /// <param name="TotalLots">
    /// Total physical lots reported for this lot type — parsed from the
    /// upstream string <c>total_lots</c> field.
    /// </param>
    /// <param name="AvailableLots">
    /// Currently free lots — parsed from the upstream string
    /// <c>lots_available</c> field.
    /// </param>
    /// <param name="LotType">
    /// HDB <c>lot_type</c> code: <c>"C"</c> (car), <c>"Y"</c> (motorcycle),
    /// or <c>"H"</c> (heavy vehicle). Defaults to <c>"C"</c> if the
    /// upstream payload omits the field.
    /// </param>
    private sealed record AvailabilityRecord(string CarparkNumber, int TotalLots, int AvailableLots, string LotType);

    /// <summary>
    /// Static directory entry for a single HDB carpark, derived from the
    /// data.gov.sg carpark-information CSV dataset. Used as the join
    /// counterpart to <see cref="AvailabilityRecord"/>.
    /// </summary>
    /// <param name="CarparkNumber">
    /// HDB-assigned identifier from the <c>car_park_no</c> CSV column.
    /// </param>
    /// <param name="Address">
    /// Raw address string from the CSV, in the informal
    /// <c>"BLK &lt;num&gt; &lt;street&gt;"</c> format or as a plain street
    /// name. Pass through <see cref="ParseCarparkAddress"/> to split.
    /// </param>
    /// <param name="Latitude">
    /// WGS84 latitude in decimal degrees, reprojected from the CSV
    /// <c>y_coord</c> (SVY21 northing) column via <see cref="Svy21.ToWgs84"/>.
    /// </param>
    /// <param name="Longitude">
    /// WGS84 longitude in decimal degrees, reprojected from the CSV
    /// <c>x_coord</c> (SVY21 easting) column via <see cref="Svy21.ToWgs84"/>.
    /// </param>
    /// <param name="CarparkType">
    /// Physical carpark type from the CSV <c>car_park_type</c> column —
    /// e.g. <c>"SURFACE CAR PARK"</c>, <c>"MULTI-STOREY CAR PARK"</c>, or
    /// <c>"BASEMENT CAR PARK"</c>.
    /// </param>
    /// <param name="Area">
    /// Planning area assigned by nearest-centroid lookup against
    /// <see cref="Data.GeoUtils.AreaCentroids"/>; persisted on the entry
    /// to avoid recomputing it on every query.
    /// </param>
    public sealed record CarparkInfo(
        string CarparkNumber,
        string Address,
        double Latitude,
        double Longitude,
        string CarparkType,
        string Area);
}
