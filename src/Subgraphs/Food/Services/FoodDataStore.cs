using System.Text.Json;
using System.Text.Json.Serialization;
using Food.Types;

namespace Food.Services;

/// <summary>
/// In-memory store of Singapore hawker centres sourced from the NEA hawker centres GeoJSON
/// dataset hosted on data.gov.sg.
/// </summary>
/// <remarks>
/// <para>
/// The store performs a lazy, one-shot load on first access:
/// </para>
/// <list type="number">
///   <item><description>
///     If a cached JSON file exists at <c>Data/cache/hawker-centres.json</c> under the
///     application base directory it is parsed directly.
///   </description></item>
///   <item><description>
///     Otherwise the store calls data.gov.sg's <c>poll-download</c> API for the dataset, follows
///     the returned URL to fetch the GeoJSON, projects each feature into a flat
///     <see cref="HawkerCentreEntry"/> shape, and writes the projected list back to the cache for
///     subsequent runs.
///   </description></item>
/// </list>
/// <para>
/// All entries are also bucketed by Singapore planning area via
/// <see cref="GeoUtils.FindNearestArea(double, double)"/> so that lookups by area name are O(1).
/// The instance is registered as a singleton in <c>Program.cs</c> and is therefore shared across
/// requests; the in-memory state is read-only after the first load completes.
/// </para>
/// <para>
/// A failure to download (e.g. network outage) is logged as a warning and the store serves an
/// empty dataset rather than throwing.
/// </para>
/// </remarks>
public sealed class FoodDataStore
{
    private const string DatasetId = "d_4a086da0a5553be1d89383cd90d07ecd";
    private static readonly string CachePath = Path.Combine(AppContext.BaseDirectory, "Data", "cache", "hawker-centres.json");

    private readonly HttpClient _http;
    private readonly ILogger<FoodDataStore> _logger;
    private Dictionary<string, List<HawkerCentre>> _hawkersByArea = new();
    private List<HawkerCentre> _allHawkers = [];
    private bool _loaded;

    /// <summary>
    /// Initializes a new <see cref="FoodDataStore"/> instance.
    /// </summary>
    /// <param name="http">
    /// The <see cref="HttpClient"/> used to call data.gov.sg's dataset APIs. Typically a typed
    /// client registered via <c>AddHttpClient&lt;FoodDataStore&gt;()</c>.
    /// </param>
    /// <param name="logger">
    /// Logger used to report cache hits, downloads, and failures encountered while populating the
    /// in-memory index.
    /// </param>
    public FoodDataStore(HttpClient http, ILogger<FoodDataStore> logger)
    {
        _http = http;
        _logger = logger;
    }

    /// <summary>
    /// Returns every hawker centre indexed under the supplied area name.
    /// </summary>
    /// <param name="area">
    /// Canonical area name as defined by the centroid table in <see cref="GeoUtils"/>
    /// (e.g. <c>"Ang Mo Kio"</c>). Compared by ordinal equality.
    /// </param>
    /// <returns>
    /// A read-only list of <see cref="HawkerCentre"/> values whose nearest centroid matched
    /// <paramref name="area"/> at index build time. Returns an empty list when no centres
    /// matched the area or when the dataset failed to load.
    /// </returns>
    public IReadOnlyList<HawkerCentre> GetHawkerCentresForArea(string area)
    {
        EnsureLoaded();
        return _hawkersByArea.TryGetValue(area, out var hawkers)
            ? hawkers
            : [];
    }

    /// <summary>
    /// Returns every hawker centre currently held by the store, in the order they were emitted by
    /// the upstream GeoJSON feature collection.
    /// </summary>
    /// <returns>
    /// A read-only list of every <see cref="HawkerCentre"/> known to the store. Returns an empty
    /// list when the dataset failed to load and no cache was present.
    /// </returns>
    public IReadOnlyList<HawkerCentre> GetAllHawkerCentres()
    {
        EnsureLoaded();
        return _allHawkers;
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        LoadAsync().GetAwaiter().GetResult();
        _loaded = true;
    }

    private async Task LoadAsync()
    {
        List<HawkerCentreEntry>? entries = null;

        if (File.Exists(CachePath))
        {
            _logger.LogInformation("Loading hawker centre data from disk cache: {Path}", CachePath);
            var json = await File.ReadAllTextAsync(CachePath);
            entries = JsonSerializer.Deserialize<List<HawkerCentreEntry>>(json);
        }
        else
        {
            _logger.LogInformation("Downloading hawker centre data from data.gov.sg...");
            try
            {
                var pollResponse = await _http.GetFromJsonAsync<PollDownloadResponse>(
                    $"https://api-open.data.gov.sg/v1/public/api/datasets/{DatasetId}/poll-download");

                if (pollResponse?.Data?.Url is { } url)
                {
                    var geoJson = await _http.GetStringAsync(url);
                    entries = ParseGeoJson(geoJson);

                    Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                    await File.WriteAllTextAsync(CachePath, JsonSerializer.Serialize(entries));
                    _logger.LogInformation("Hawker centre data cached to {Path}", CachePath);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to download hawker centre data, serving empty dataset");
            }
        }

        entries ??= [];
        BuildIndex(entries);
    }

    private void BuildIndex(List<HawkerCentreEntry> entries)
    {
        var byArea = new Dictionary<string, List<HawkerCentre>>();
        var all = new List<HawkerCentre>();

        foreach (var entry in entries)
        {
            var hawker = new HawkerCentre(
                entry.Name,
                entry.Latitude,
                entry.Longitude,
                entry.Status,
                entry.CookedFoodStalls,
                entry.PhotoUrl);

            all.Add(hawker);

            var area = GeoUtils.FindNearestArea(entry.Latitude, entry.Longitude);
            if (!byArea.TryGetValue(area, out var list))
            {
                list = [];
                byArea[area] = list;
            }

            list.Add(hawker);
        }

        _allHawkers = all;
        _hawkersByArea = byArea;
    }

    private static List<HawkerCentreEntry> ParseGeoJson(string geoJson)
    {
        using var doc = JsonDocument.Parse(geoJson);
        var root = doc.RootElement;
        var features = root.GetProperty("features");
        var entries = new List<HawkerCentreEntry>();

        foreach (var feature in features.EnumerateArray())
        {
            var props = feature.GetProperty("properties");
            var geometry = feature.GetProperty("geometry");
            var coords = geometry.GetProperty("coordinates");

            var lng = coords[0].GetDouble();
            var lat = coords[1].GetDouble();

            var name = props.TryGetProperty("NAME", out var n)
                ? n.GetString() ?? "Unknown"
                : "Unknown";

            var status = props.TryGetProperty("STATUS", out var s)
                ? s.GetString() ?? "Unknown"
                : "Unknown";

            var stallsStr = props.TryGetProperty("NUMBER_OF_COOKED_FOOD_STALLS", out var st)
                ? st.GetString() ?? "0"
                : "0";
            int.TryParse(stallsStr, out var stalls);

            var photoUrl = props.TryGetProperty("PHOTOURL", out var p)
                ? p.GetString()
                : null;

            entries.Add(new HawkerCentreEntry
            {
                Name = name,
                Latitude = lat,
                Longitude = lng,
                Status = status,
                CookedFoodStalls = stalls,
                PhotoUrl = photoUrl
            });
        }

        return entries;
    }

    /// <summary>
    /// Flat, JSON-serializable projection of a single hawker centre feature used both as the
    /// on-disk cache shape and as the materialization target for the OpenAPI passthrough endpoint
    /// defined in <c>Program.cs</c>.
    /// </summary>
    /// <remarks>
    /// Each property carries an explicit <see cref="JsonPropertyNameAttribute"/> so the cache file
    /// stays stable regardless of the host's default JSON naming policy.
    /// </remarks>
    /// <example>
    /// A typical serialized entry looks like:
    /// <code>
    /// {
    ///   "name": "Maxwell Food Centre",
    ///   "latitude": 1.2803,
    ///   "longitude": 103.8449,
    ///   "status": "Existing",
    ///   "cookedFoodStalls": 100,
    ///   "photoUrl": "https://..."
    /// }
    /// </code>
    /// </example>
    internal sealed class HawkerCentreEntry
    {
        /// <summary>
        /// Hawker centre name copied from the upstream <c>NAME</c> property. Defaults to
        /// <c>"Unknown"</c> when the upstream value is missing.
        /// </summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>
        /// WGS84 latitude in decimal degrees (positive north of the equator). Taken from the
        /// second element of the GeoJSON <c>geometry.coordinates</c> tuple.
        /// </summary>
        [JsonPropertyName("latitude")]
        public double Latitude { get; set; }

        /// <summary>
        /// WGS84 longitude in decimal degrees (positive east of the prime meridian). Taken from
        /// the first element of the GeoJSON <c>geometry.coordinates</c> tuple.
        /// </summary>
        [JsonPropertyName("longitude")]
        public double Longitude { get; set; }

        /// <summary>
        /// Operational status copied from the upstream <c>STATUS</c> property (e.g.
        /// <c>"Existing"</c>, <c>"Proposed"</c>). Defaults to <c>"Unknown"</c> when the upstream
        /// value is missing.
        /// </summary>
        [JsonPropertyName("status")]
        public string Status { get; set; } = "";

        /// <summary>
        /// Number of cooked food stalls parsed from the upstream
        /// <c>NUMBER_OF_COOKED_FOOD_STALLS</c> property. Defaults to <c>0</c> when the upstream
        /// value is missing or cannot be parsed as an integer.
        /// </summary>
        [JsonPropertyName("cookedFoodStalls")]
        public int CookedFoodStalls { get; set; }

        /// <summary>
        /// Optional absolute URL of a representative photo copied from the upstream
        /// <c>PHOTOURL</c> property. <see langword="null"/> when the upstream value is missing.
        /// </summary>
        [JsonPropertyName("photoUrl")]
        public string? PhotoUrl { get; set; }
    }

    /// <summary>
    /// Envelope returned by data.gov.sg's <c>poll-download</c> endpoint that wraps the actual
    /// payload in a top-level <c>data</c> object.
    /// </summary>
    private sealed class PollDownloadResponse
    {
        /// <summary>
        /// The payload object carrying the resolved download URL for the dataset.
        /// </summary>
        [JsonPropertyName("data")]
        public PollDownloadData Data { get; set; } = default!;
    }

    /// <summary>
    /// Inner payload of the data.gov.sg <c>poll-download</c> response.
    /// </summary>
    private sealed class PollDownloadData
    {
        /// <summary>
        /// Time-limited, signed URL pointing at the actual dataset file (GeoJSON in this case).
        /// </summary>
        [JsonPropertyName("url")]
        public string Url { get; set; } = default!;
    }
}
