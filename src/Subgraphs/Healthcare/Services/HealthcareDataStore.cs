using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Healthcare.Types;

namespace Healthcare.Services;

public sealed partial class HealthcareDataStore
{
    private const string DatasetId = "d_548c33ea2d99e29ec63a7cc9edcccedc";
    private static readonly string CachePath = System.IO.Path.Combine(AppContext.BaseDirectory, "Data", "cache", "clinics.json");

    private readonly HttpClient _http;
    private readonly ILogger<HealthcareDataStore> _logger;
    private Dictionary<string, List<Clinic>> _clinicsByArea = new();
    private List<Clinic> _allClinics = [];
    private bool _loaded;

    public HealthcareDataStore(HttpClient http, ILogger<HealthcareDataStore> logger)
    {
        _http = http;
        _logger = logger;
    }

    public IReadOnlyList<Clinic> GetClinicsForArea(string area)
    {
        EnsureLoaded();
        return _clinicsByArea.TryGetValue(area, out var clinics)
            ? clinics
            : [];
    }

    public IReadOnlyList<Clinic> GetAllClinics()
    {
        EnsureLoaded();
        return _allClinics;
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
        List<ClinicEntry>? entries = null;

        if (File.Exists(CachePath))
        {
            _logger.LogInformation("Loading clinic data from disk cache: {Path}", CachePath);
            var json = await File.ReadAllTextAsync(CachePath);
            entries = JsonSerializer.Deserialize<List<ClinicEntry>>(json);
        }
        else
        {
            _logger.LogInformation("Downloading clinic data from data.gov.sg...");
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
                    _logger.LogInformation("Clinic data cached to {Path}", CachePath);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to download clinic data, serving empty dataset");
            }
        }

        entries ??= [];
        BuildIndex(entries);
    }

    private void BuildIndex(List<ClinicEntry> entries)
    {
        var byArea = new Dictionary<string, List<Clinic>>();
        var all = new List<Clinic>();

        foreach (var entry in entries)
        {
            var programmes = string.IsNullOrWhiteSpace(entry.ProgrammeCode)
                ? []
                : entry.ProgrammeCode.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToList();

            var clinic = new Clinic(
                entry.Name,
                entry.Latitude,
                entry.Longitude,
                string.IsNullOrWhiteSpace(entry.Telephone) ? null : entry.Telephone,
                entry.LicenceType,
                programmes);

            all.Add(clinic);

            var area = GeoUtils.FindNearestArea(entry.Latitude, entry.Longitude);
            if (!byArea.TryGetValue(area, out var list))
            {
                list = [];
                byArea[area] = list;
            }

            list.Add(clinic);
        }

        _allClinics = all;
        _clinicsByArea = byArea;
    }

    private static List<ClinicEntry> ParseGeoJson(string geoJson)
    {
        using var doc = JsonDocument.Parse(geoJson);
        var root = doc.RootElement;
        var features = root.GetProperty("features");
        var entries = new List<ClinicEntry>();

        foreach (var feature in features.EnumerateArray())
        {
            var geometry = feature.GetProperty("geometry");
            var coords = geometry.GetProperty("coordinates");

            var lng = coords[0].GetDouble();
            var lat = coords[1].GetDouble();
            // Ignore altitude (3D coordinates)

            var props = feature.GetProperty("properties");

            // The Description field contains KML-style HTML table
            var description = props.TryGetProperty("Description", out var desc)
                ? desc.GetString() ?? ""
                : props.TryGetProperty("description", out var desc2)
                    ? desc2.GetString() ?? ""
                    : "";

            var fields = ParseHtmlTable(description);

            fields.TryGetValue("HCI_NAME", out var name);
            fields.TryGetValue("LICENCE_TYPE", out var licenceType);
            fields.TryGetValue("HCI_TEL", out var telephone);
            fields.TryGetValue("CLINIC_PROGRAMME_CODE", out var programmeCode);

            entries.Add(new ClinicEntry
            {
                Name = name ?? "Unknown",
                Latitude = lat,
                Longitude = lng,
                LicenceType = licenceType ?? "Unknown",
                Telephone = telephone,
                ProgrammeCode = programmeCode ?? ""
            });
        }

        return entries;
    }

    private static Dictionary<string, string> ParseHtmlTable(string html)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(html))
        {
            return result;
        }

        // Match <th>KEY</th> <td>VALUE</td> pairs
        var thMatches = ThRegex().Matches(html);
        var tdMatches = TdRegex().Matches(html);

        var count = Math.Min(thMatches.Count, tdMatches.Count);
        for (var i = 0; i < count; i++)
        {
            var key = thMatches[i].Groups[1].Value.Trim();
            var value = tdMatches[i].Groups[1].Value.Trim();
            if (!string.IsNullOrEmpty(key))
            {
                result[key] = value;
            }
        }

        return result;
    }

    [GeneratedRegex(@"<th>(.*?)</th>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ThRegex();

    [GeneratedRegex(@"<td>(.*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TdRegex();

    private sealed class ClinicEntry
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("latitude")]
        public double Latitude { get; set; }

        [JsonPropertyName("longitude")]
        public double Longitude { get; set; }

        [JsonPropertyName("licenceType")]
        public string LicenceType { get; set; } = "";

        [JsonPropertyName("telephone")]
        public string? Telephone { get; set; }

        [JsonPropertyName("programmeCode")]
        public string ProgrammeCode { get; set; } = "";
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
