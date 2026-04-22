using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Traffic.Data;
using Traffic.Types;

namespace Traffic.Services;

public sealed class TrafficApiClient
{
    private static readonly TimeSpan CameraCacheTtl = TimeSpan.FromMinutes(1);
    private const string CameraCacheKey = "traffic:cameras";
    private static readonly string CacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;

    public TrafficApiClient(HttpClient httpClient, IMemoryCache cache)
    {
        _httpClient = httpClient;
        _cache = cache;
    }

    public IReadOnlyList<TrafficCamera> GetAllCameras()
        => _cache.GetOrCreate(CameraCacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CameraCacheTtl;
            return FetchCamerasAsync().GetAwaiter().GetResult();
        }) ?? [];

    public IReadOnlyList<TrafficCamera> GetCamerasForArea(string area)
    {
        var all = GetAllCameras();
        return all.Where(c => string.Equals(
            GeoUtils.FindNearestArea(c.Latitude, c.Longitude),
            area,
            StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public IReadOnlyList<MrtStation> GetStationsForArea(string area)
        => MrtStationData.GetStationsForArea(area);

    private async Task<List<TrafficCamera>> FetchCamerasAsync()
    {
        var cameras = new List<TrafficCamera>();

        try
        {
            JsonDocument doc;
            var cacheFile = Path.Combine(CacheDir, "traffic-images.json");

            if (File.Exists(cacheFile))
            {
                doc = JsonDocument.Parse(await File.ReadAllTextAsync(cacheFile));
            }
            else
            {
                using var response = await _httpClient.GetAsync("v1/transport/traffic-images");
                response.EnsureSuccessStatusCode();
                using var stream = await response.Content.ReadAsStreamAsync();
                doc = await JsonDocument.ParseAsync(stream);
            }

            using (doc)
            {
                var items = doc.RootElement.GetProperty("items");
                foreach (var item in items.EnumerateArray())
                {
                    if (!item.TryGetProperty("cameras", out var camerasArray))
                    {
                        continue;
                    }

                    foreach (var cam in camerasArray.EnumerateArray())
                    {
                        var cameraId = cam.GetProperty("camera_id").GetString() ?? "";
                        var lat = cam.GetProperty("location").GetProperty("latitude").GetDouble();
                        var lng = cam.GetProperty("location").GetProperty("longitude").GetDouble();
                        var imageUrl = cam.GetProperty("image").GetString() ?? "";
                        var timestamp = cam.GetProperty("timestamp").GetDateTime();

                        cameras.Add(new TrafficCamera(cameraId, lat, lng, imageUrl, timestamp));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to fetch traffic cameras: {ex.Message}");
        }

        return cameras;
    }
}
