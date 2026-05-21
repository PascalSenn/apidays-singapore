using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Traffic.Data;

namespace Traffic.Services;

/// <summary>
/// HTTP client wrapper around the data.gov.sg
/// <c>taxi-availability</c> GeoJSON feed. Fetches the live positions of
/// available taxis, caches them for a short window and exposes aggregate
/// counts the GraphQL layer needs.
/// </summary>
/// <remarks>
/// Like <see cref="TrafficApiClient"/>, this service falls back to a
/// bundled <c>Data/cache/taxi-availability.json</c> fixture when present.
/// Per-area counts use a fixed-radius nearest-centroid heuristic — see
/// <see cref="TaxiRadiusMeters"/> — which is good enough for the demo even
/// though Singapore's planning areas are not perfect circles.
/// </remarks>
public sealed class TaxiApiClient
{
    /// <summary>
    /// In-memory cache lifetime for the taxi position list. Shorter than
    /// the camera cache because the upstream feed updates faster.
    /// </summary>
    private static readonly TimeSpan TaxiCacheTtl = TimeSpan.FromSeconds(30);

    /// <summary>
    /// <see cref="IMemoryCache"/> key under which the position list is
    /// stored.
    /// </summary>
    private const string TaxiCacheKey = "traffic:taxis";

    /// <summary>
    /// Radius around an area centroid, in metres, used to decide whether a
    /// taxi position counts as "in" that area.
    /// </summary>
    private const double TaxiRadiusMeters = 2_000.0;

    /// <summary>
    /// On-disk directory holding bundled JSON fixtures that mirror the
    /// shape of the upstream data.gov.sg responses.
    /// </summary>
    private static readonly string CacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;

    /// <summary>
    /// Creates a new <see cref="TaxiApiClient"/>.
    /// </summary>
    /// <param name="httpClient">
    /// Typed <see cref="HttpClient"/> configured with the data.gov.sg base
    /// address by <c>Program.cs</c>.
    /// </param>
    /// <param name="cache">
    /// Process-wide <see cref="IMemoryCache"/> used to share the position
    /// list across concurrent GraphQL requests.
    /// </param>
    public TaxiApiClient(HttpClient httpClient, IMemoryCache cache)
    {
        _httpClient = httpClient;
        _cache = cache;
    }

    /// <summary>
    /// Counts the taxis whose latest position falls within
    /// <see cref="TaxiRadiusMeters"/> metres of the centroid of
    /// <paramref name="area"/>.
    /// </summary>
    /// <param name="area">
    /// Planning area name registered in <see cref="GeoUtils.AreaCentroids"/>,
    /// case-insensitive.
    /// </param>
    /// <returns>
    /// Number of available taxis near the area's centroid, or <c>0</c>
    /// when <paramref name="area"/> is not a known planning area.
    /// </returns>
    public int GetTaxiCountForArea(string area)
    {
        if (!GeoUtils.TryGetCentroid(area, out var centerLat, out var centerLng))
        {
            return 0;
        }

        var positions = GetAllTaxiPositions();
        return GeoUtils.CountPointsWithinRadius(positions, centerLat, centerLng, TaxiRadiusMeters);
    }

    /// <summary>
    /// Returns the count of taxis currently reporting available anywhere
    /// in Singapore.
    /// </summary>
    /// <returns>
    /// Total taxi count from the most recent poll, or <c>0</c> if the
    /// upstream call failed.
    /// </returns>
    public int GetTotalTaxiCount()
        => GetAllTaxiPositions().Count;

    /// <summary>
    /// Returns every cached taxi position. Performs a fresh upstream fetch
    /// on cache miss.
    /// </summary>
    /// <returns>
    /// Latitude/longitude tuples in WGS84 decimal degrees. Empty on
    /// failure.
    /// </returns>
    private IReadOnlyList<(double Lat, double Lng)> GetAllTaxiPositions()
        => _cache.GetOrCreate(TaxiCacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TaxiCacheTtl;
            return FetchTaxiPositionsAsync().GetAwaiter().GetResult();
        }) ?? [];

    /// <summary>
    /// Loads the GeoJSON feed (live or fixture) and unpacks the
    /// <c>MultiPoint</c> coordinate array into latitude/longitude tuples.
    /// Failures are swallowed and reported to <see cref="Console.Error"/>.
    /// </summary>
    /// <returns>
    /// List of taxi positions. Empty on failure.
    /// </returns>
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
