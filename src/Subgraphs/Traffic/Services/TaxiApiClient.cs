using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Traffic.Data;

namespace Traffic.Services;

public sealed class TaxiApiClient
{
    private static readonly TimeSpan TaxiCacheTtl = TimeSpan.FromSeconds(30);
    private const string TaxiCacheKey = "traffic:taxis";
    private const double TaxiRadiusMeters = 2_000.0;
    private static readonly string CacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;

    public TaxiApiClient(HttpClient httpClient, IMemoryCache cache)
    {
        _httpClient = httpClient;
        _cache = cache;
    }

    public int GetTaxiCountForArea(string area)
    {
        if (!GeoUtils.TryGetCentroid(area, out var centerLat, out var centerLng))
        {
            return 0;
        }

        var positions = GetAllTaxiPositions();
        return GeoUtils.CountPointsWithinRadius(positions, centerLat, centerLng, TaxiRadiusMeters);
    }

    public int GetTotalTaxiCount()
        => GetAllTaxiPositions().Count;

    private IReadOnlyList<(double Lat, double Lng)> GetAllTaxiPositions()
        => _cache.GetOrCreate(TaxiCacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TaxiCacheTtl;
            return FetchTaxiPositionsAsync().GetAwaiter().GetResult();
        }) ?? [];

    private async Task<List<(double Lat, double Lng)>> FetchTaxiPositionsAsync()
    {
        var positions = new List<(double Lat, double Lng)>();

        try
        {
            JsonDocument doc;
            var cacheFile = Path.Combine(CacheDir, "taxi-availability.json");

            if (File.Exists(cacheFile))
            {
                doc = JsonDocument.Parse(await File.ReadAllTextAsync(cacheFile));
            }
            else
            {
                using var response = await _httpClient.GetAsync("v1/transport/taxi-availability");
                response.EnsureSuccessStatusCode();
                using var stream = await response.Content.ReadAsStreamAsync();
                doc = await JsonDocument.ParseAsync(stream);
            }

            using (doc)
            {
                var features = doc.RootElement.GetProperty("features");
                foreach (var feature in features.EnumerateArray())
                {
                    var geometry = feature.GetProperty("geometry");
                    var coordinates = geometry.GetProperty("coordinates");

                    foreach (var coord in coordinates.EnumerateArray())
                    {
                        // GeoJSON format: [longitude, latitude]
                        var lng = coord[0].GetDouble();
                        var lat = coord[1].GetDouble();
                        positions.Add((lat, lng));
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to fetch taxi availability: {ex.Message}");
        }

        return positions;
    }
}
