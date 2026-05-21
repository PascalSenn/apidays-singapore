using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Traffic.Data;
using Traffic.Types;

namespace Traffic.Services;

/// <summary>
/// HTTP client wrapper around the data.gov.sg <c>traffic-images</c>
/// dataset. Fetches the LTA traffic camera snapshots, caches them
/// in-memory for a short window and exposes them in the shape the GraphQL
/// resolvers consume. Also surfaces the curated MRT station data so all
/// "what is in this area" lookups can be served from a single dependency.
/// </summary>
/// <remarks>
/// The class falls back to the bundled <c>Data/cache/traffic-images.json</c>
/// fixture when present. This keeps the demo deterministic when the
/// upstream feed is unavailable.
/// </remarks>
public sealed class TrafficApiClient
{
    /// <summary>
    /// In-memory cache lifetime for the traffic camera list. Picked to
    /// match the publish cadence of the upstream feed (roughly one
    /// snapshot per minute).
    /// </summary>
    private static readonly TimeSpan CameraCacheTtl = TimeSpan.FromMinutes(1);

    /// <summary>
    /// <see cref="IMemoryCache"/> key under which the camera list is
    /// stored.
    /// </summary>
    private const string CameraCacheKey = "traffic:cameras";

    /// <summary>
    /// On-disk directory holding bundled JSON fixtures that mirror the
    /// shape of the upstream data.gov.sg responses.
    /// </summary>
    private static readonly string CacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;

    /// <summary>
    /// Creates a new <see cref="TrafficApiClient"/>.
    /// </summary>
    /// <param name="httpClient">
    /// Typed <see cref="HttpClient"/> wired by
    /// <see cref="Microsoft.Extensions.DependencyInjection.HttpClientFactoryServiceCollectionExtensions.AddHttpClient{TClient}(Microsoft.Extensions.DependencyInjection.IServiceCollection,System.Action{System.Net.Http.HttpClient})"/>
    /// with the data.gov.sg base address.
    /// </param>
    /// <param name="cache">
    /// Process-wide <see cref="IMemoryCache"/> used to share the camera
    /// list across concurrent GraphQL requests.
    /// </param>
    public TrafficApiClient(HttpClient httpClient, IMemoryCache cache)
    {
        _httpClient = httpClient;
        _cache = cache;
    }

    /// <summary>
    /// Returns every traffic camera currently published by data.gov.sg.
    /// Hits the in-memory cache when warm; otherwise blocks the calling
    /// thread on a fresh upstream poll.
    /// </summary>
    /// <returns>
    /// All cameras returned by the most recent successful poll, or an
    /// empty list if both the live call and the bundled fixture fail.
    /// </returns>
    public IReadOnlyList<TrafficCamera> GetAllCameras()
        => _cache.GetOrCreate(CameraCacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CameraCacheTtl;
            return FetchCamerasAsync().GetAwaiter().GetResult();
        }) ?? [];

    /// <summary>
    /// Returns the subset of <see cref="GetAllCameras"/> that snaps to the
    /// supplied Singapore planning area by nearest centroid in
    /// <see cref="GeoUtils.FindNearestArea(double, double)"/>.
    /// </summary>
    /// <param name="area">
    /// Planning area name to filter against, case-insensitive (e.g.
    /// <c>"Bedok"</c>).
    /// </param>
    /// <returns>
    /// Cameras whose nearest centroid matches <paramref name="area"/>. May
    /// be empty for areas with no LTA cameras nearby.
    /// </returns>
    public IReadOnlyList<TrafficCamera> GetCamerasForArea(string area)
    {
        var all = GetAllCameras();
        return all.Where(c => string.Equals(
            GeoUtils.FindNearestArea(c.Latitude, c.Longitude),
            area,
            StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Returns the MRT and LRT stations curated for the supplied planning
    /// area. Pure in-memory lookup; no network call is made.
    /// </summary>
    /// <param name="area">
    /// Planning area name as registered in
    /// <see cref="MrtStationData"/>, case-insensitive (e.g.
    /// <c>"Ang Mo Kio"</c>).
    /// </param>
    /// <returns>
    /// All stations associated with <paramref name="area"/>, or an empty
    /// list when the area has none.
    /// </returns>
    public IReadOnlyList<MrtStation> GetStationsForArea(string area)
        => MrtStationData.GetStationsForArea(area);

    /// <summary>
    /// Performs the actual upstream call or fixture read and projects the
    /// raw JSON into <see cref="TrafficCamera"/> records. Failures are
    /// swallowed and reported to <see cref="Console.Error"/> so a broken
    /// upstream does not take the GraphQL endpoint down.
    /// </summary>
    /// <returns>
    /// List of cameras parsed from the response. Empty on failure.
    /// </returns>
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
