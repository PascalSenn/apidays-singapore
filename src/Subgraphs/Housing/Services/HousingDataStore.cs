using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Housing.Types;

namespace Housing.Services;

public sealed class HousingDataStore
{
    private const string DatasetId = "d_8b84c4ee58e3cfc0ece0d773c8ca6abc";
    private const string MinMonth = "2025-04";
    private static readonly string CachePath = System.IO.Path.Combine(AppContext.BaseDirectory, "Data", "cache", "resale-prices.json");

    private readonly HttpClient _httpClient;
    private Dictionary<string, List<ResaleTransaction>>? _transactionsByArea;
    private Dictionary<string, ResaleSummary>? _summariesByArea;

    public HousingDataStore(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public ResaleSummary? GetResaleSummary(string areaName)
    {
        EnsureLoaded();
        if (_summariesByArea!.TryGetValue(areaName, out var summary))
        {
            return summary;
        }
        return null;
    }

    public IReadOnlyList<ResaleTransaction> GetRecentTransactions(string areaName, int limit)
    {
        EnsureLoaded();
        if (_transactionsByArea!.TryGetValue(areaName, out var transactions))
        {
            return transactions
                .OrderByDescending(t => t.Month)
                .Take(limit)
                .ToList();
        }
        return [];
    }

    private void EnsureLoaded()
    {
        if (_transactionsByArea is not null)
        {
            return;
        }

        var data = LoadDataAsync().GetAwaiter().GetResult();
        _transactionsByArea = data.Transactions;
        _summariesByArea = data.Summaries;
    }

    private async Task<(Dictionary<string, List<ResaleTransaction>> Transactions, Dictionary<string, ResaleSummary> Summaries)> LoadDataAsync()
    {
        Dictionary<string, List<ResaleTransaction>> transactions;

        if (File.Exists(CachePath))
        {
            var json = await File.ReadAllTextAsync(CachePath);
            transactions = JsonSerializer.Deserialize<Dictionary<string, List<ResaleTransaction>>>(json) ?? new();
        }
        else
        {
            var pollResponse = await _httpClient.GetFromJsonAsync<PollDownloadResponse>(
                $"https://api-open.data.gov.sg/v1/public/api/datasets/{DatasetId}/poll-download");

            if (pollResponse?.Data?.Url is null)
            {
                return (new(), new());
            }

            var csvContent = await _httpClient.GetStringAsync(pollResponse.Data.Url);
            transactions = ParseCsv(csvContent);

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(CachePath)!);
            await File.WriteAllTextAsync(CachePath, JsonSerializer.Serialize(transactions));
        }

        var summaries = BuildSummaries(transactions);
        return (transactions, summaries);
    }

    private static Dictionary<string, List<ResaleTransaction>> ParseCsv(string csv)
    {
        var result = new Dictionary<string, List<ResaleTransaction>>(StringComparer.OrdinalIgnoreCase);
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

            var month = GetField(fields, headerIndex, "month");

            // Only keep last 12 months of data
            if (string.Compare(month.Trim(), MinMonth, StringComparison.Ordinal) < 0)
            {
                continue;
            }

            var town = GetField(fields, headerIndex, "town");
            var flatType = GetField(fields, headerIndex, "flat_type");
            var block = GetField(fields, headerIndex, "block");
            var streetName = GetField(fields, headerIndex, "street_name");
            var storeyRange = GetField(fields, headerIndex, "storey_range");
            var floorAreaStr = GetField(fields, headerIndex, "floor_area_sqm");
            var remainingLease = GetField(fields, headerIndex, "remaining_lease");
            var resalePriceStr = GetField(fields, headerIndex, "resale_price");

            if (string.IsNullOrWhiteSpace(town))
            {
                continue;
            }

            if (!float.TryParse(floorAreaStr.Trim(), CultureInfo.InvariantCulture, out var floorArea))
            {
                continue;
            }

            if (!float.TryParse(resalePriceStr.Trim(), CultureInfo.InvariantCulture, out var resalePrice))
            {
                continue;
            }

            var areaName = MapTownToArea(town.Trim());
            var transaction = new ResaleTransaction(
                Month: month.Trim(),
                FlatType: flatType.Trim(),
                Block: block.Trim(),
                StreetName: streetName.Trim(),
                StoreyRange: storeyRange.Trim(),
                FloorAreaSqm: floorArea,
                ResalePrice: resalePrice,
                RemainingLease: remainingLease.Trim());

            if (!result.TryGetValue(areaName, out var list))
            {
                list = new List<ResaleTransaction>();
                result[areaName] = list;
            }

            list.Add(transaction);
        }

        return result;
    }

    private static Dictionary<string, ResaleSummary> BuildSummaries(Dictionary<string, List<ResaleTransaction>> transactionsByArea)
    {
        var summaries = new Dictionary<string, ResaleSummary>(StringComparer.OrdinalIgnoreCase);

        foreach (var (area, transactions) in transactionsByArea)
        {
            if (transactions.Count == 0)
            {
                continue;
            }

            var prices = transactions.Select(t => t.ResalePrice).OrderBy(p => p).ToList();
            var medianPrice = prices.Count % 2 == 0
                ? (prices[prices.Count / 2 - 1] + prices[prices.Count / 2]) / 2f
                : prices[prices.Count / 2];
            var averagePrice = prices.Average();
            var avgPricePerSqm = transactions.Average(t => t.ResalePrice / t.FloorAreaSqm);
            var mostCommonFlatType = transactions
                .GroupBy(t => t.FlatType)
                .OrderByDescending(g => g.Count())
                .First()
                .Key;
            var priceRange = new PriceRange(prices[0], prices[^1]);

            summaries[area] = new ResaleSummary(
                MedianPrice: medianPrice,
                AveragePrice: averagePrice,
                TransactionCount: transactions.Count,
                AveragePricePerSqm: avgPricePerSqm,
                MostCommonFlatType: mostCommonFlatType,
                PriceRange: priceRange);
        }

        return summaries;
    }

    private static string MapTownToArea(string town)
    {
        var upper = town.ToUpperInvariant();
        return upper switch
        {
            "CENTRAL AREA" => "City",
            "KALLANG/WHAMPOA" => "Kallang",
            _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(upper.ToLowerInvariant())
        };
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
