using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Healthcare.Types;

namespace Healthcare.Services;

/// <summary>
/// In-memory data store that loads and indexes MOH-licensed healthcare
/// institutions from data.gov.sg's
/// "MOH Licensed Healthcare Institutions" dataset.
/// </summary>
/// <remarks>
/// The store is intended to be registered as a singleton. On first access it
/// hydrates an in-memory list of <see cref="Clinic"/> records either from the
/// local disk cache at <c>Data/cache/clinics.json</c> (relative to the
/// application base directory) or, if absent, by calling data.gov.sg's
/// <c>poll-download</c> endpoint and parsing the returned GeoJSON. Clinics are
/// additionally indexed by their nearest planning area via
/// <see cref="GeoUtils.FindNearestArea"/> so that <see cref="Types.Area"/>
/// resolvers can return their clinics in O(1).
/// </remarks>
public sealed partial class HealthcareDataStore
{
    private const string DatasetId = "d_548c33ea2d99e29ec63a7cc9edcccedc";
    private static readonly string CachePath = Path.Combine(AppContext.BaseDirectory, "Data", "cache", "clinics.json");

    private readonly HttpClient _http;
    private readonly ILogger<HealthcareDataStore> _logger;
    private Dictionary<string, List<Clinic>> _clinicsByArea = new();
    private List<Clinic> _allClinics = [];
    private bool _loaded;

    /// <summary>
    /// Initialises a new <see cref="HealthcareDataStore"/>.
    /// </summary>
    /// <param name="http">
    /// The <see cref="HttpClient"/> used to call data.gov.sg's
    /// <c>poll-download</c> endpoint and to fetch the resulting GeoJSON file.
    /// </param>
    /// <param name="logger">
    /// The logger used to report cache hits, download progress, and download
    /// failures.
    /// </param>
    public HealthcareDataStore(HttpClient http, ILogger<HealthcareDataStore> logger)
    {
        _http = http;
        _logger = logger;
    }

    /// <summary>
    /// Returns the clinics whose nearest planning-area centroid matches the
    /// supplied area name. The result is computed once on first access and
    /// then served from the in-memory index.
    /// </summary>
    /// <param name="area">
    /// The Singapore planning area name to look up (e.g. <c>"Tampines"</c>).
    /// Matching is case-sensitive and uses the names defined in
    /// <see cref="GeoUtils"/>.
    /// </param>
    /// <returns>
    /// A read-only list of <see cref="Clinic"/> records assigned to the given
    /// area. The list is empty when no clinics are indexed under that area.
    /// </returns>
    public IReadOnlyList<Clinic> GetClinicsForArea(string area)
    {
        EnsureLoaded();
        return _clinicsByArea.TryGetValue(area, out var clinics)
            ? clinics
            : [];
    }

    /// <summary>
    /// Returns every MOH-licensed clinic loaded by the store, in dataset order.
    /// </summary>
    /// <returns>
    /// A read-only list of every known <see cref="Clinic"/>. The list is empty
    /// when neither the disk cache nor the upstream download yielded any data.
    /// </returns>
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

                    Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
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

    /// <summary>
    /// Disk-cache representation of a single MOH-licensed clinic. Mirrors the
    /// fields extracted from data.gov.sg's GeoJSON feature properties and is
    /// the JSON shape persisted to <c>Data/cache/clinics.json</c>.
    /// </summary>
    /// <remarks>
    /// Instances are produced by <see cref="ParseGeoJson"/> and consumed when
    /// rehydrating the store from cache. The companion REST endpoint exposed
    /// from <c>Program.cs</c> deserialises the cache file into a list of these
    /// entries, which is why the type is <see langword="internal"/> rather
    /// than fully private.
    /// </remarks>
    internal sealed class ClinicEntry
    {
        /// <summary>
        /// Name of the healthcare institution, mapped from the dataset's
        /// <c>HCI_NAME</c> field. Defaults to an empty string when the field
        /// is missing in the upstream record.
        /// </summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>
        /// Latitude in WGS84 decimal degrees (north-positive), taken from the
        /// second component of the GeoJSON coordinates array.
        /// </summary>
        [JsonPropertyName("latitude")]
        public double Latitude { get; set; }

        /// <summary>
        /// Longitude in WGS84 decimal degrees (east-positive), taken from the
        /// first component of the GeoJSON coordinates array.
        /// </summary>
        [JsonPropertyName("longitude")]
        public double Longitude { get; set; }

        /// <summary>
        /// MOH licence category for the clinic, mapped from the dataset's
        /// <c>LICENCE_TYPE</c> field. Defaults to an empty string when the
        /// field is missing in the upstream record.
        /// </summary>
        [JsonPropertyName("licenceType")]
        public string LicenceType { get; set; } = "";

        /// <summary>
        /// Main contact number for the clinic, mapped from the dataset's
        /// <c>HCI_TEL</c> field. <see langword="null"/> when the upstream
        /// record carries no telephone.
        /// </summary>
        [JsonPropertyName("telephone")]
        public string? Telephone { get; set; }

        /// <summary>
        /// Raw, comma-separated programme codes the clinic participates in,
        /// mapped from the dataset's <c>CLINIC_PROGRAMME_CODE</c> field.
        /// Split into the list exposed via <see cref="Clinic.Programmes"/>
        /// during index construction.
        /// </summary>
        [JsonPropertyName("programmeCode")]
        public string ProgrammeCode { get; set; } = "";
    }

    /// <summary>
    /// JSON envelope returned by data.gov.sg's
    /// <c>/v1/public/api/datasets/{id}/poll-download</c> endpoint, used to
    /// resolve the time-limited download URL for the dataset's GeoJSON file.
    /// </summary>
    private sealed class PollDownloadResponse
    {
        /// <summary>
        /// Inner payload containing the resolved download URL.
        /// </summary>
        [JsonPropertyName("data")]
        public PollDownloadData Data { get; set; } = default!;
    }

    /// <summary>
    /// Inner payload of <see cref="PollDownloadResponse"/> that carries the
    /// signed download URL for the dataset's GeoJSON file.
    /// </summary>
    private sealed class PollDownloadData
    {
        /// <summary>
        /// Time-limited HTTPS URL from which the GeoJSON feature collection
        /// can be downloaded.
        /// </summary>
        [JsonPropertyName("url")]
        public string Url { get; set; } = default!;
    }
}
