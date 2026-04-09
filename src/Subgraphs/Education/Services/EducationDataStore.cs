using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Education.Types;

namespace Education.Services;

public sealed class EducationDataStore
{
    private const string DatasetId = "d_688b934f82c1059ed0a6993d2a829089";
    private static readonly string CachePath = System.IO.Path.Combine(AppContext.BaseDirectory, "Data", "cache", "schools.json");

    private readonly HttpClient _httpClient;
    private Dictionary<string, List<School>>? _schoolsByArea;

    public EducationDataStore(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public IReadOnlyList<School> GetSchoolsForArea(string areaName)
    {
        EnsureLoaded();
        if (_schoolsByArea!.TryGetValue(areaName, out var schools))
        {
            return schools;
        }
        return [];
    }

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
            return JsonSerializer.Deserialize<Dictionary<string, List<School>>>(json) ?? new();
        }

        var pollResponse = await _httpClient.GetFromJsonAsync<PollDownloadResponse>(
            $"https://api-open.data.gov.sg/v1/public/api/datasets/{DatasetId}/poll-download");

        if (pollResponse?.Data?.Url is null)
        {
            return new();
        }

        var csvContent = await _httpClient.GetStringAsync(pollResponse.Data.Url);
        var result = ParseCsv(csvContent);

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CachePath)!);
        await File.WriteAllTextAsync(CachePath, JsonSerializer.Serialize(result));

        return result;
    }

    private static Dictionary<string, List<School>> ParseCsv(string csv)
    {
        var result = new Dictionary<string, List<School>>(StringComparer.OrdinalIgnoreCase);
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

            var school = new School(
                Name: schoolName.Trim(),
                Address: address.Trim(),
                PostalCode: postalCode.Trim(),
                Level: level,
                Zone: zoneCode.Trim(),
                SpecialProgrammes: programmes);

            if (!result.TryGetValue(areaName, out var list))
            {
                list = new List<School>();
                result[areaName] = list;
            }

            list.Add(school);
        }

        return result;
    }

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

    private sealed class PollDownloadResponse
    {
        [JsonPropertyName("data")]
        public PollDownloadData? Data { get; set; }
    }

    private sealed class PollDownloadData
    {
        [JsonPropertyName("url")]
        public string? Url { get; set; }
    }
}
