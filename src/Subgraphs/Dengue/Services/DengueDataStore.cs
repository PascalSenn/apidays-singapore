using System.Text.Json;
using System.Text.Json.Serialization;
using Dengue.Types;

namespace Dengue.Services;

/// <summary>
/// Loads and indexes the NEA dengue clusters GeoJSON dataset from
/// <see href="https://data.gov.sg"/>, exposing it as a flat list of
/// <see cref="DengueCluster"/> records and as a per-area lookup keyed by the
/// nearest Singapore area name.
/// </summary>
/// <remarks>
/// On first access the store attempts to read a previously cached copy of the
/// dataset from <c>Data/cache/dengue-clusters.json</c> next to the running
/// binary. If no cache is present it follows the data.gov.sg
/// <c>poll-download</c> endpoint to obtain a signed URL for the underlying
/// GeoJSON, parses the features, derives a centroid per polygon and writes a
/// flattened cache file. Subsequent in-process reads are served from memory.
/// <para>
/// Failures while fetching from the upstream API are logged and swallowed:
/// the store will then serve an empty dataset rather than crash the subgraph.
/// This is intentional for a demo/teaching service.
/// </para>
/// </remarks>
public sealed class DengueDataStore
{
    private const string DatasetId = "d_dbfabf16158d1b0e1c420627c0819168";
    private static readonly string CachePath = Path.Combine(AppContext.BaseDirectory, "Data", "cache", "dengue-clusters.json");

    private readonly HttpClient _http;
    private readonly ILogger<DengueDataStore> _logger;
    private Dictionary<string, List<DengueCluster>> _clustersByArea = new();
    private List<DengueCluster> _allClusters = [];
    private bool _loaded;

    /// <summary>
    /// Initialises a new <see cref="DengueDataStore"/>.
    /// </summary>
    /// <param name="http">
    /// The <see cref="HttpClient"/> used to call the data.gov.sg
    /// <c>poll-download</c> endpoint and to fetch the signed GeoJSON URL.
    /// Typically supplied by <c>IHttpClientFactory</c>.
    /// </param>
    /// <param name="logger">
    /// Logger used to record cache hits, downloads and download failures.
    /// </param>
    public DengueDataStore(HttpClient http, ILogger<DengueDataStore> logger)
    {
        _http = http;
        _logger = logger;
    }

    /// <summary>
    /// Returns every active dengue cluster whose centroid is closest to the
    /// given area's centroid, as determined by
    /// <see cref="GeoUtils.FindNearestArea"/>.
    /// </summary>
    /// <param name="area">
    /// The canonical area name (for example <c>"Tampines"</c>). Must match the
    /// names produced by <see cref="GeoUtils.FindNearestArea"/>.
    /// </param>
    /// <returns>
    /// The clusters associated with <paramref name="area"/>, or an empty list
    /// if the area has no active clusters or is not known to the store.
    /// </returns>
    public IReadOnlyList<DengueCluster> GetClustersForArea(string area)
    {
        EnsureLoaded();
        return _clustersByArea.TryGetValue(area, out var clusters)
            ? clusters
            : [];
    }

    /// <summary>
    /// Returns every active dengue cluster in the dataset, irrespective of
    /// area.
    /// </summary>
    /// <returns>
    /// A snapshot list of every <see cref="DengueCluster"/> the store has
    /// loaded. Empty if the upstream dataset could not be fetched.
    /// </returns>
    public IReadOnlyList<DengueCluster> GetAllClusters()
    {
        EnsureLoaded();
        return _allClusters;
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
        List<DengueClusterEntry>? entries = null;

        if (File.Exists(CachePath))
        {
            _logger.LogInformation("Loading dengue data from disk cache: {Path}", CachePath);
            var json = await File.ReadAllTextAsync(CachePath);
            entries = JsonSerializer.Deserialize<List<DengueClusterEntry>>(json);
        }
        else
        {
            _logger.LogInformation("Downloading dengue data from data.gov.sg...");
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
                    _logger.LogInformation("Dengue data cached to {Path}", CachePath);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to download dengue data, serving empty dataset");
            }
        }

        entries ??= [];
        BuildIndex(entries);
    }

    private void BuildIndex(List<DengueClusterEntry> entries)
    {
        var byArea = new Dictionary<string, List<DengueCluster>>();
        var all = new List<DengueCluster>();

        foreach (var entry in entries)
        {
            var cluster = new DengueCluster(
                entry.Locality,
                entry.CaseCount,
                entry.BreedingSitesHomes,
                entry.BreedingSitesPublicPlaces,
                entry.BreedingSitesConstruction);

            all.Add(cluster);

            var area = GeoUtils.FindNearestArea(entry.Latitude, entry.Longitude);
            if (!byArea.TryGetValue(area, out var list))
            {
                list = [];
                byArea[area] = list;
            }

            list.Add(cluster);
        }

        _allClusters = all;
        _clustersByArea = byArea;
    }

    private static List<DengueClusterEntry> ParseGeoJson(string geoJson)
    {
        using var doc = JsonDocument.Parse(geoJson);
        var root = doc.RootElement;
        var features = root.GetProperty("features");
        var entries = new List<DengueClusterEntry>();

        foreach (var feature in features.EnumerateArray())
        {
            var props = feature.GetProperty("properties");
            var geometry = feature.GetProperty("geometry");
            var coords = geometry.GetProperty("coordinates");

            var (centroidLat, centroidLng) = ComputePolygonCentroid(coords);

            var locality = props.TryGetProperty("LOCALITY", out var loc)
                ? loc.GetString() ?? "Unknown"
                : "Unknown";

            var caseCount = props.TryGetProperty("CASE_SIZE", out var cs)
                ? ParseInt(cs)
                : 0;

            var homes = props.TryGetProperty("HOMES", out var h)
                ? ParseInt(h)
                : 0;

            var publicPlaces = props.TryGetProperty("PUBLIC_PLACES", out var pp)
                ? ParseInt(pp)
                : 0;

            var construction = props.TryGetProperty("CONSTRUCTION_SITES", out var cst)
                ? ParseInt(cst)
                : 0;

            entries.Add(new DengueClusterEntry
            {
                Locality = locality,
                CaseCount = caseCount,
                BreedingSitesHomes = homes,
                BreedingSitesPublicPlaces = publicPlaces,
                BreedingSitesConstruction = construction,
                Latitude = centroidLat,
                Longitude = centroidLng
            });
        }

        return entries;
    }

    private static int ParseInt(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.Number)
        {
            return el.GetInt32();
        }

        if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), out var v))
        {
            return v;
        }

        return 0;
    }

    private static (double Lat, double Lng) ComputePolygonCentroid(JsonElement coordinates)
    {
        double sumLat = 0, sumLng = 0;
        var count = 0;

        // GeoJSON Polygon: [ [ [lng, lat], [lng, lat], ... ] ]
        // GeoJSON MultiPolygon: [ [ [ [lng, lat], ... ] ] ]
        foreach (var ring in coordinates.EnumerateArray())
        {
            foreach (var point in ring.EnumerateArray())
            {
                if (point.ValueKind == JsonValueKind.Array && point.GetArrayLength() >= 2)
                {
                    // Check if this is a coordinate pair or another nested array
                    var first = point[0];
                    if (first.ValueKind == JsonValueKind.Number)
                    {
                        sumLng += first.GetDouble();
                        sumLat += point[1].GetDouble();
                        count++;
                    }
                    else
                    {
                        // Nested array — recurse one level deeper (MultiPolygon)
                        foreach (var innerPoint in point.EnumerateArray())
                        {
                            if (innerPoint.ValueKind == JsonValueKind.Array && innerPoint.GetArrayLength() >= 2
                                && innerPoint[0].ValueKind == JsonValueKind.Number)
                            {
                                sumLng += innerPoint[0].GetDouble();
                                sumLat += innerPoint[1].GetDouble();
                                count++;
                            }
                        }
                    }
                }
            }
        }

        if (count == 0)
        {
            return (0, 0);
        }

        return (sumLat / count, sumLng / count);
    }

    /// <summary>
    /// On-disk cache row produced by flattening a single GeoJSON feature from
    /// the NEA dengue clusters dataset.
    /// </summary>
    /// <remarks>
    /// This shape is only used for persistence of the local cache and as the
    /// intermediate representation between
    /// <see cref="ParseGeoJson(string)"/> and
    /// <see cref="BuildIndex(System.Collections.Generic.List{DengueClusterEntry})"/>.
    /// It is not exposed via GraphQL.
    /// </remarks>
    internal sealed class DengueClusterEntry
    {
        /// <summary>
        /// Locality name lifted from the dataset's <c>LOCALITY</c> property,
        /// or <c>"Unknown"</c> when absent.
        /// </summary>
        [JsonPropertyName("locality")]
        public string Locality { get; set; } = "";

        /// <summary>
        /// Number of confirmed cases, lifted from the dataset's
        /// <c>CASE_SIZE</c> property.
        /// </summary>
        [JsonPropertyName("caseCount")]
        public int CaseCount { get; set; }

        /// <summary>
        /// Number of breeding habitats in private homes, lifted from the
        /// dataset's <c>HOMES</c> property.
        /// </summary>
        [JsonPropertyName("breedingSitesHomes")]
        public int BreedingSitesHomes { get; set; }

        /// <summary>
        /// Number of breeding habitats in public places, lifted from the
        /// dataset's <c>PUBLIC_PLACES</c> property.
        /// </summary>
        [JsonPropertyName("breedingSitesPublicPlaces")]
        public int BreedingSitesPublicPlaces { get; set; }

        /// <summary>
        /// Number of breeding habitats at construction sites, lifted from the
        /// dataset's <c>CONSTRUCTION_SITES</c> property.
        /// </summary>
        [JsonPropertyName("breedingSitesConstruction")]
        public int BreedingSitesConstruction { get; set; }

        /// <summary>
        /// Latitude of the centroid of the cluster polygon, in decimal
        /// degrees (WGS 84). Computed from the GeoJSON geometry.
        /// </summary>
        [JsonPropertyName("latitude")]
        public double Latitude { get; set; }

        /// <summary>
        /// Longitude of the centroid of the cluster polygon, in decimal
        /// degrees (WGS 84). Computed from the GeoJSON geometry.
        /// </summary>
        [JsonPropertyName("longitude")]
        public double Longitude { get; set; }
    }

    /// <summary>
    /// Envelope returned by the data.gov.sg <c>poll-download</c> endpoint,
    /// wrapping the actual payload in a <c>data</c> object.
    /// </summary>
    private sealed class PollDownloadResponse
    {
        /// <summary>
        /// The inner payload carrying the signed download URL.
        /// </summary>
        [JsonPropertyName("data")]
        public PollDownloadData Data { get; set; } = default!;
    }

    /// <summary>
    /// Inner payload of <see cref="PollDownloadResponse"/>, holding the
    /// one-shot signed URL the client should follow to fetch the actual
    /// dataset bytes.
    /// </summary>
    private sealed class PollDownloadData
    {
        /// <summary>
        /// Signed URL pointing at the current GeoJSON snapshot of the NEA
        /// dengue clusters dataset.
        /// </summary>
        [JsonPropertyName("url")]
        public string Url { get; set; } = default!;
    }
}
