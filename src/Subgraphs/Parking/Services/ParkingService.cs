using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Parking.Data;
using Parking.Types;

namespace Parking.Services;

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

    public ParkingService(HttpClient httpClient, IMemoryCache cache)
    {
        _httpClient = httpClient;
        _cache = cache;
        _carparkInfo = new Lazy<Dictionary<string, CarparkInfo>>(() => LoadCarparkInfoAsync().GetAwaiter().GetResult());
    }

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

            results.Add(new Carpark(
                avail.CarparkNumber,
                cpInfo.Address,
                cpInfo.Latitude,
                cpInfo.Longitude,
                avail.TotalLots,
                avail.AvailableLots,
                avail.LotType,
                cpInfo.CarparkType));
        }

        return results;
    }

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

    private sealed record AvailabilityRecord(string CarparkNumber, int TotalLots, int AvailableLots, string LotType);

    public sealed record CarparkInfo(
        string CarparkNumber,
        string Address,
        double Latitude,
        double Longitude,
        string CarparkType,
        string Area);
}
