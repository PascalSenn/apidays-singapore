using System.Text.Json;
using System.Text.Json.Serialization;
using Dengue.Types;

namespace Dengue.Services;

public sealed class DengueDataStore
{
    private const string DatasetId = "d_dbfabf16158d1b0e1c420627c0819168";
    private static readonly string CachePath = System.IO.Path.Combine(AppContext.BaseDirectory, "Data", "cache", "dengue-clusters.json");

    private readonly HttpClient _http;
    private readonly ILogger<DengueDataStore> _logger;
    private Dictionary<string, List<DengueCluster>> _clustersByArea = new();
    private List<DengueCluster> _allClusters = [];
    private bool _loaded;

    public DengueDataStore(HttpClient http, ILogger<DengueDataStore> logger)
    {
        _http = http;
        _logger = logger;
    }

    public IReadOnlyList<DengueCluster> GetClustersForArea(string area)
    {
        EnsureLoaded();
        return _clustersByArea.TryGetValue(area, out var clusters)
            ? clusters
            : [];
    }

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

                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CachePath)!);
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

    private sealed class DengueClusterEntry
    {
        [JsonPropertyName("locality")]
        public string Locality { get; set; } = "";

        [JsonPropertyName("caseCount")]
        public int CaseCount { get; set; }

        [JsonPropertyName("breedingSitesHomes")]
        public int BreedingSitesHomes { get; set; }

        [JsonPropertyName("breedingSitesPublicPlaces")]
        public int BreedingSitesPublicPlaces { get; set; }

        [JsonPropertyName("breedingSitesConstruction")]
        public int BreedingSitesConstruction { get; set; }

        [JsonPropertyName("latitude")]
        public double Latitude { get; set; }

        [JsonPropertyName("longitude")]
        public double Longitude { get; set; }
    }

    private sealed class PollDownloadResponse
    {
        [JsonPropertyName("data")]
        public PollDownloadData Data { get; set; } = default!;
    }

    private sealed class PollDownloadData
    {
        [JsonPropertyName("url")]
        public string Url { get; set; } = default!;
    }
}
