using System.Text.Json;
using System.Text.Json.Serialization;
using Food.Types;

namespace Food.Services;

public sealed class FoodDataStore
{
    private const string DatasetId = "d_4a086da0a5553be1d89383cd90d07ecd";
    private static readonly string CachePath = System.IO.Path.Combine(AppContext.BaseDirectory, "Data", "cache", "hawker-centres.json");

    private readonly HttpClient _http;
    private readonly ILogger<FoodDataStore> _logger;
    private Dictionary<string, List<HawkerCentre>> _hawkersByArea = new();
    private List<HawkerCentre> _allHawkers = [];
    private bool _loaded;

    public FoodDataStore(HttpClient http, ILogger<FoodDataStore> logger)
    {
        _http = http;
        _logger = logger;
    }

    public IReadOnlyList<HawkerCentre> GetHawkerCentresForArea(string area)
    {
        EnsureLoaded();
        return _hawkersByArea.TryGetValue(area, out var hawkers)
            ? hawkers
            : [];
    }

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

                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CachePath)!);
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

    private sealed class HawkerCentreEntry
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("latitude")]
        public double Latitude { get; set; }

        [JsonPropertyName("longitude")]
        public double Longitude { get; set; }

        [JsonPropertyName("status")]
        public string Status { get; set; } = "";

        [JsonPropertyName("cookedFoodStalls")]
        public int CookedFoodStalls { get; set; }

        [JsonPropertyName("photoUrl")]
        public string? PhotoUrl { get; set; }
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
