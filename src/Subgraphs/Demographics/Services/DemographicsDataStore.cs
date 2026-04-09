using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Demographics.Types;

namespace Demographics.Services;

public sealed class DemographicsDataStore
{
    private const string DatasetId = "d_e7ae90176a68945837ad67892b898466";
    private static readonly string CachePath = System.IO.Path.Combine(AppContext.BaseDirectory, "Data", "cache", "population.json");

    // Planning areas that map to "City"
    private static readonly HashSet<string> CityPlanningAreas = new(StringComparer.OrdinalIgnoreCase)
    {
        "DOWNTOWN CORE",
        "OUTRAM",
        "ROCHOR",
        "MUSEUM",
        "SINGAPORE RIVER",
        "STRAITS VIEW"
    };

    private readonly HttpClient _httpClient;
    private Dictionary<string, Population>? _populationByArea;

    public DemographicsDataStore(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public Population? GetPopulation(string areaName)
    {
        EnsureLoaded();
        if (_populationByArea!.TryGetValue(areaName, out var population))
        {
            return population;
        }
        return null;
    }

    public int GetTotalPopulation()
    {
        EnsureLoaded();
        return _populationByArea!.Values.Sum(p => p.Total);
    }

    private void EnsureLoaded()
    {
        if (_populationByArea is not null)
        {
            return;
        }

        _populationByArea = LoadDataAsync().GetAwaiter().GetResult();
    }

    private async Task<Dictionary<string, Population>> LoadDataAsync()
    {
        if (File.Exists(CachePath))
        {
            var json = await File.ReadAllTextAsync(CachePath);
            return JsonSerializer.Deserialize<Dictionary<string, Population>>(json) ?? new();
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

    private static Dictionary<string, Population> ParseCsv(string csv)
    {
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        if (lines.Length < 2)
        {
            return new();
        }

        var headers = ParseCsvLine(lines[0]);
        var headerIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headers.Length; i++)
        {
            headerIndex[headers[i].Trim()] = i;
        }

        // Accumulate populations per area (City needs summing from multiple planning areas)
        var accumulator = new Dictionary<string, PopulationAccumulator>(StringComparer.OrdinalIgnoreCase);

        for (var i = 1; i < lines.Length; i++)
        {
            var fields = ParseCsvLine(lines[i]);
            if (fields.Length < 2)
            {
                continue;
            }

            var planningArea = GetField(fields, headerIndex, "planning_area").Trim();

            // Only use rows with "- Total" suffix (aggregate rows, not subzone rows)
            // But some CSVs have the planning area directly without subzone breakdown
            // Check if there's a subzone column — if so, only take "Total" subzone rows
            var subzone = GetField(fields, headerIndex, "subzone").Trim();
            if (!string.IsNullOrEmpty(subzone) && !string.Equals(subzone, "Total", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(planningArea))
            {
                continue;
            }

            var total = ParseInt(GetField(fields, headerIndex, "Total_Total"));
            var male = ParseInt(GetField(fields, headerIndex, "Total_Males"));
            var female = ParseInt(GetField(fields, headerIndex, "Total_Females"));
            var chinese = ParseInt(GetField(fields, headerIndex, "Chinese_Total"));
            var malay = ParseInt(GetField(fields, headerIndex, "Malays_Total"));
            var indian = ParseInt(GetField(fields, headerIndex, "Indians_Total"));
            var others = ParseInt(GetField(fields, headerIndex, "Others_Total"));

            if (total == 0)
            {
                continue;
            }

            var areaName = MapPlanningAreaToArea(planningArea);

            if (!accumulator.TryGetValue(areaName, out var acc))
            {
                acc = new PopulationAccumulator();
                accumulator[areaName] = acc;
            }

            acc.Total += total;
            acc.Chinese += chinese;
            acc.Malay += malay;
            acc.Indian += indian;
            acc.Others += others;
            acc.Male += male;
            acc.Female += female;
        }

        var result = new Dictionary<string, Population>(StringComparer.OrdinalIgnoreCase);
        foreach (var (area, acc) in accumulator)
        {
            result[area] = new Population(
                Total: acc.Total,
                Chinese: acc.Chinese,
                Malay: acc.Malay,
                Indian: acc.Indian,
                Others: acc.Others,
                Male: acc.Male,
                Female: acc.Female);
        }

        return result;
    }

    private static string MapPlanningAreaToArea(string planningArea)
    {
        var upper = planningArea.ToUpperInvariant();

        if (CityPlanningAreas.Contains(upper))
        {
            return "City";
        }

        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(upper.ToLowerInvariant());
    }

    private static int ParseInt(string value)
    {
        if (int.TryParse(value.Trim(), CultureInfo.InvariantCulture, out var result))
        {
            return result;
        }
        return 0;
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

    private sealed class PopulationAccumulator
    {
        public int Total { get; set; }
        public int Chinese { get; set; }
        public int Malay { get; set; }
        public int Indian { get; set; }
        public int Others { get; set; }
        public int Male { get; set; }
        public int Female { get; set; }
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
