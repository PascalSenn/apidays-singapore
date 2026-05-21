using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Education.Data;
using Education.Types;

namespace Education.Services;

/// <summary>
/// In-memory store for MOE Singapore school records sourced from the
/// data.gov.sg <em>General Information of Schools</em> dataset
/// (dataset id <c>d_688b934f82c1059ed0a6993d2a829089</c>). Loads from a
/// pre-warmed JSON cache on disk on first access; if the cache is missing it
/// falls back to fetching the dataset CSV via the data.gov.sg poll-download
/// API and persisting a fresh cache.
/// </summary>
/// <remarks>
/// Registered as a singleton in <c>Program.cs</c> so the loaded dictionary is
/// shared across requests. The first call to <see cref="GetAllSchools"/> or
/// <see cref="GetSchoolsForArea"/> performs synchronous I/O and CSV parsing;
/// subsequent calls are pure dictionary lookups.
/// </remarks>
public sealed class EducationDataStore
{
    private const string DatasetId = "d_688b934f82c1059ed0a6993d2a829089";
    private static readonly string CachePath = Path.Combine(AppContext.BaseDirectory, "Data", "cache", "schools.json");

    private readonly HttpClient _httpClient;
    private Dictionary<string, List<School>>? _schoolsByArea;

    /// <summary>
    /// Creates a new data store. Does not perform any I/O — the first call to
    /// <see cref="GetAllSchools"/> or <see cref="GetSchoolsForArea"/> triggers
    /// the cache load.
    /// </summary>
    /// <param name="httpClient">
    /// Typed <see cref="HttpClient"/> used to call the data.gov.sg
    /// poll-download endpoint and fetch the resulting CSV file when the local
    /// cache is missing.
    /// </param>
    public EducationDataStore(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    /// <summary>
    /// Returns the schools whose <c>dgp_code</c> maps to <paramref name="areaName"/>.
    /// </summary>
    /// <param name="areaName">
    /// Planning area name in title case (for example <c>"Tampines"</c>,
    /// <c>"Sengkang"</c>). Matched case-insensitively against the area keys
    /// produced by <see cref="EducationDataStore"/>.
    /// </param>
    /// <returns>
    /// All schools located in the requested area, or an empty list when the
    /// area is unknown to the MOE dataset.
    /// </returns>
    public IReadOnlyList<School> GetSchoolsForArea(string areaName)
    {
        EnsureLoaded();
        if (_schoolsByArea!.TryGetValue(areaName, out var schools))
        {
            return schools;
        }
        return [];
    }

    /// <summary>
    /// Returns every MOE school known to the dataset, flattened across all
    /// planning areas. Triggers a one-time cache load on first invocation.
    /// </summary>
    /// <returns>
    /// A newly allocated list of every school. The returned collection is not
    /// sorted; ordering follows the underlying dictionary iteration order.
    /// </returns>
    public IReadOnlyList<School> GetAllSchools()
    {
        EnsureLoaded();
        return _schoolsByArea!.Values.SelectMany(s => s).ToList();
    }

    private void EnsureLoaded()
    {
        if (_schoolsByArea is not null)
        {
            return;
        }

        _schoolsByArea = LoadDataAsync().GetAwaiter().GetResult();
    }

    private async Task<Dictionary<string, List<School>>> LoadDataAsync()
    {
        if (File.Exists(CachePath))
        {
            var json = await File.ReadAllTextAsync(CachePath);
            var cache = JsonSerializer.Deserialize<Dictionary<string, List<SchoolCacheRecord>>>(json)
                        ?? new();
            return MapCache(cache);
        }

        var pollResponse = await _httpClient.GetFromJsonAsync<PollDownloadResponse>(
            $"https://api-open.data.gov.sg/v1/public/api/datasets/{DatasetId}/poll-download");

        if (pollResponse?.Data?.Url is null)
        {
            return new();
        }

        var csvContent = await _httpClient.GetStringAsync(pollResponse.Data.Url);
        var raw = ParseCsv(csvContent);

        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        await File.WriteAllTextAsync(CachePath, JsonSerializer.Serialize(raw));

        return MapCache(raw);
    }

    /// <summary>
    /// Converts the cache representation (raw <c>address</c> + <c>postalCode</c>
    /// strings) into the domain model by encoding the federated address id.
    /// Keeping the cache in its original textual shape means the JSON file
    /// on disk stays human-readable and survives schema changes to the
    /// public <see cref="School"/> type.
    /// </summary>
    private static Dictionary<string, List<School>> MapCache(Dictionary<string, List<SchoolCacheRecord>> cache)
    {
        var result = new Dictionary<string, List<School>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (area, records) in cache)
        {
            var list = new List<School>(records.Count);
            foreach (var r in records)
            {
                var addressId = AddressId.Encode(
                    streetName: r.Address,
                    postalCode: r.PostalCode);
                list.Add(new School(
                    Name: r.Name,
                    Address: new Address(addressId),
                    Level: r.Level,
                    Zone: r.Zone,
                    SpecialProgrammes: r.SpecialProgrammes));
            }
            result[area] = list;
        }
        return result;
    }

    private static Dictionary<string, List<SchoolCacheRecord>> ParseCsv(string csv)
    {
        var result = new Dictionary<string, List<SchoolCacheRecord>>(StringComparer.OrdinalIgnoreCase);
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        if (lines.Length < 2)
        {
            return result;
        }

        var headers = ParseCsvLine(lines[0]);
        var headerIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headers.Length; i++)
        {
            headerIndex[headers[i].Trim()] = i;
        }

        for (var i = 1; i < lines.Length; i++)
        {
            var fields = ParseCsvLine(lines[i]);
            if (fields.Length < headers.Length)
            {
                continue;
            }

            var schoolName = GetField(fields, headerIndex, "school_name");
            var address = GetField(fields, headerIndex, "address");
            var postalCode = GetField(fields, headerIndex, "postal_code");
            var zoneCode = GetField(fields, headerIndex, "zone_code");
            var dgpCode = GetField(fields, headerIndex, "dgp_code");
            var mainlevelCode = GetField(fields, headerIndex, "mainlevel_code");
            var sapInd = GetField(fields, headerIndex, "sap_ind");
            var autonomousInd = GetField(fields, headerIndex, "autonomous_ind");
            var giftedInd = GetField(fields, headerIndex, "gifted_ind");
            var ipInd = GetField(fields, headerIndex, "ip_ind");

            if (string.IsNullOrWhiteSpace(schoolName))
            {
                continue;
            }

            var areaName = MapDgpCodeToArea(dgpCode);
            var level = MapMainlevelCode(mainlevelCode);
            var programmes = BuildSpecialProgrammes(sapInd, autonomousInd, giftedInd, ipInd);

            var record = new SchoolCacheRecord(
                Name: schoolName.Trim(),
                Address: address.Trim(),
                PostalCode: postalCode.Trim(),
                Level: level,
                Zone: zoneCode.Trim(),
                SpecialProgrammes: programmes);

            if (!result.TryGetValue(areaName, out var list))
            {
                list = new List<SchoolCacheRecord>();
                result[areaName] = list;
            }

            list.Add(record);
        }

        return result;
    }

    /// <summary>
    /// On-disk cache representation of a <see cref="School"/>. Stores the
    /// raw address + postal code strings (the form they come from the MOE
    /// dataset in) instead of the federated <see cref="Address"/> entity,
    /// so the cache file remains stable across changes to the GraphQL schema
    /// and is also the type used by the REST passthrough endpoint.
    /// </summary>
    /// <param name="Name">
    /// Official school name from the dataset's <c>school_name</c> column,
    /// trimmed of surrounding whitespace.
    /// </param>
    /// <param name="Address">
    /// Raw street address from the dataset's <c>address</c> column.
    /// </param>
    /// <param name="PostalCode">
    /// Six-digit Singapore postal code from the dataset's <c>postal_code</c>
    /// column. Stored as a string to preserve any leading zeros.
    /// </param>
    /// <param name="Level">
    /// Education level derived from the dataset's <c>mainlevel_code</c>
    /// column — see <see cref="SchoolLevel"/>.
    /// </param>
    /// <param name="Zone">
    /// MOE administrative zone from the dataset's <c>zone_code</c> column
    /// (one of <c>"NORTH"</c>, <c>"SOUTH"</c>, <c>"EAST"</c>, <c>"WEST"</c>).
    /// </param>
    /// <param name="SpecialProgrammes">
    /// Tags derived from the boolean indicator columns <c>sap_ind</c>,
    /// <c>autonomous_ind</c>, <c>gifted_ind</c>, <c>ip_ind</c>: any
    /// combination of <c>"SAP"</c>, <c>"Autonomous"</c>, <c>"Gifted"</c>,
    /// <c>"IP"</c>.
    /// </param>
    public sealed record SchoolCacheRecord(
        string Name,
        string Address,
        string PostalCode,
        SchoolLevel Level,
        string Zone,
        IReadOnlyList<string> SpecialProgrammes);

    private static string MapDgpCodeToArea(string dgpCode)
    {
        var upper = dgpCode.Trim().ToUpperInvariant();
        return upper switch
        {
            "CENTRAL" => "City",
            "SENG KANG" => "Sengkang",
            _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(upper.ToLowerInvariant())
        };
    }

    private static SchoolLevel MapMainlevelCode(string code)
    {
        return code.Trim().ToUpperInvariant() switch
        {
            "PRIMARY" => SchoolLevel.PRIMARY,
            "SECONDARY" => SchoolLevel.SECONDARY,
            "JUNIOR COLLEGE" => SchoolLevel.JUNIOR_COLLEGE,
            "MIXED LEVELS" => SchoolLevel.MIXED_LEVELS,
            _ => SchoolLevel.PRIMARY
        };
    }

    private static List<string> BuildSpecialProgrammes(string sap, string autonomous, string gifted, string ip)
    {
        var programmes = new List<string>();
        if (string.Equals(sap.Trim(), "Yes", StringComparison.OrdinalIgnoreCase))
        {
            programmes.Add("SAP");
        }
        if (string.Equals(autonomous.Trim(), "Yes", StringComparison.OrdinalIgnoreCase))
        {
            programmes.Add("Autonomous");
        }
        if (string.Equals(gifted.Trim(), "Yes", StringComparison.OrdinalIgnoreCase))
        {
            programmes.Add("Gifted");
        }
        if (string.Equals(ip.Trim(), "Yes", StringComparison.OrdinalIgnoreCase))
        {
            programmes.Add("IP");
        }
        return programmes;
    }

    private static string GetField(string[] fields, Dictionary<string, int> headerIndex, string name)
    {
        if (headerIndex.TryGetValue(name, out var idx) && idx < fields.Length)
        {
            return fields[idx];
        }
        return string.Empty;
    }

    private static string[] ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else if (c == '\r')
            {
                // skip carriage return
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return fields.ToArray();
    }

    /// <summary>
    /// Wire shape of the data.gov.sg <c>/poll-download</c> envelope. The API
    /// nests the actual download URL under a single <c>data</c> field, which
    /// is the only fragment this subgraph cares about.
    /// </summary>
    private sealed class PollDownloadResponse
    {
        /// <summary>
        /// The nested payload containing the temporary CSV download URL, or
        /// <see langword="null"/> when the dataset is not yet ready.
        /// </summary>
        [JsonPropertyName("data")]
        public PollDownloadData? Data { get; set; }
    }

    /// <summary>
    /// Inner payload of <see cref="PollDownloadResponse"/>. Carries the
    /// pre-signed URL that the data.gov.sg API generates for one-shot
    /// dataset downloads.
    /// </summary>
    private sealed class PollDownloadData
    {
        /// <summary>
        /// Pre-signed URL pointing at the dataset's CSV export. Time-limited
        /// and intended for a single fetch; the subgraph downloads the CSV
        /// once and persists the parsed result to disk.
        /// </summary>
        [JsonPropertyName("url")]
        public string? Url { get; set; }
    }
}
