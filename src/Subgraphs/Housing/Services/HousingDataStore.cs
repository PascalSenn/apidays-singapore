using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Housing.Data;
using Housing.Types;

namespace Housing.Services;

/// <summary>
/// In-process data store for the data.gov.sg HDB Resale Flat Prices dataset.
/// Lazily downloads the CSV through the data.gov.sg <c>poll-download</c>
/// endpoint on first use, parses it into <see cref="ResaleTransaction"/>
/// records grouped by area, and precomputes a per-area
/// <see cref="ResaleSummary"/>.
/// </summary>
/// <remarks>
/// The store keeps both a textual on-disk cache
/// (<c>Data/cache/resale-prices.json</c>, preserved across rebuilds) and an
/// in-memory projection. Once loaded the in-memory state is immutable for the
/// lifetime of the process; the singleton thus serves all GraphQL requests
/// without further IO. The <c>resale_price</c> month filter retains only
/// transactions from <c>2025-04</c> onward to keep the dataset small enough to
/// ship with the demo.
/// </remarks>
public sealed class HousingDataStore
{
    private const string DatasetId = "d_8b84c4ee58e3cfc0ece0d773c8ca6abc";
    private const string MinMonth = "2025-04";
    private static readonly string CachePath = Path.Combine(AppContext.BaseDirectory, "Data", "cache", "resale-prices.json");

    private readonly HttpClient _httpClient;
    private Dictionary<string, List<ResaleTransaction>>? _transactionsByArea;
    private Dictionary<string, ResaleSummary>? _summariesByArea;

    /// <summary>
    /// Creates a new <see cref="HousingDataStore"/> using the supplied
    /// <see cref="HttpClient"/> for any data.gov.sg calls. The instance is
    /// expected to be registered as a singleton.
    /// </summary>
    /// <param name="httpClient">
    /// HTTP client used for the data.gov.sg <c>poll-download</c> call and the
    /// subsequent CSV download. Configured via
    /// <see cref="Microsoft.Extensions.DependencyInjection.HttpClientFactoryServiceCollectionExtensions.AddHttpClient{TClient}(Microsoft.Extensions.DependencyInjection.IServiceCollection)"/>.
    /// </param>
    public HousingDataStore(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    /// <summary>
    /// Returns the precomputed <see cref="ResaleSummary"/> for the supplied
    /// area, lazily loading the dataset on first call.
    /// </summary>
    /// <param name="areaName">
    /// Canonical area name as produced by the internal <c>town</c>-to-area
    /// mapping (e.g. <c>"Bishan"</c>). Lookup is case-insensitive.
    /// </param>
    /// <returns>
    /// The <see cref="ResaleSummary"/> for <paramref name="areaName"/> or
    /// <see langword="null"/> if no transactions were recorded.
    /// </returns>
    public ResaleSummary? GetResaleSummary(string areaName)
    {
        EnsureLoaded();
        if (_summariesByArea!.TryGetValue(areaName, out var summary))
        {
            return summary;
        }
        return null;
    }

    /// <summary>
    /// Returns the most recent <see cref="ResaleTransaction"/> records for an
    /// area, ordered by <c>month</c> descending.
    /// </summary>
    /// <param name="areaName">
    /// Canonical area name as produced by the internal <c>town</c>-to-area
    /// mapping. Lookup is case-insensitive.
    /// </param>
    /// <param name="limit">
    /// Maximum number of transactions to return.
    /// </param>
    /// <returns>
    /// Up to <paramref name="limit"/> transactions, or an empty list when the
    /// area is unknown or has no transactions.
    /// </returns>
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
        Dictionary<string, List<ResaleTransactionCacheRecord>> raw;

        if (File.Exists(CachePath))
        {
            var json = await File.ReadAllTextAsync(CachePath);
            raw = JsonSerializer.Deserialize<Dictionary<string, List<ResaleTransactionCacheRecord>>>(json) ?? new();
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
            raw = ParseCsv(csvContent);

            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            await File.WriteAllTextAsync(CachePath, JsonSerializer.Serialize(raw));
        }

        var transactions = MapCache(raw);
        var summaries = BuildSummaries(transactions);
        return (transactions, summaries);
    }

    /// <summary>
    /// Converts the cache representation (raw <c>block</c> + <c>streetName</c>
    /// strings) into the domain model by encoding the federated address id.
    /// Keeping the cache textual means the JSON file on disk stays
    /// human-readable and survives schema changes to the public
    /// <see cref="ResaleTransaction"/> type.
    /// </summary>
    private static Dictionary<string, List<ResaleTransaction>> MapCache(
        Dictionary<string, List<ResaleTransactionCacheRecord>> cache)
    {
        var result = new Dictionary<string, List<ResaleTransaction>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (area, records) in cache)
        {
            var list = new List<ResaleTransaction>(records.Count);
            foreach (var r in records)
            {
                var addressId = AddressId.Encode(
                    streetName: r.StreetName,
                    block: r.Block);
                list.Add(new ResaleTransaction(
                    Month: r.Month,
                    FlatType: r.FlatType,
                    Address: new Address(addressId),
                    StoreyRange: r.StoreyRange,
                    FloorAreaSqm: r.FloorAreaSqm,
                    ResalePrice: r.ResalePrice,
                    RemainingLease: r.RemainingLease));
            }
            result[area] = list;
        }
        return result;
    }

    private static Dictionary<string, List<ResaleTransactionCacheRecord>> ParseCsv(string csv)
    {
        var result = new Dictionary<string, List<ResaleTransactionCacheRecord>>(StringComparer.OrdinalIgnoreCase);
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
            var record = new ResaleTransactionCacheRecord(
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
                list = new List<ResaleTransactionCacheRecord>();
                result[areaName] = list;
            }

            list.Add(record);
        }

        return result;
    }

    /// <summary>
    /// On-disk cache representation of a <see cref="ResaleTransaction"/>.
    /// Stores raw block + street name strings instead of the federated
    /// <see cref="Address"/> entity so the cache file remains stable across
    /// changes to the public GraphQL schema and is also the type used by
    /// the REST passthrough endpoint.
    /// </summary>
    public sealed record ResaleTransactionCacheRecord(
        string Month,
        string FlatType,
        string Block,
        string StreetName,
        string StoreyRange,
        float FloorAreaSqm,
        float ResalePrice,
        string RemainingLease);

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

    /// <summary>
    /// Envelope returned by the data.gov.sg
    /// <c>/v1/public/api/datasets/{id}/poll-download</c> endpoint. Wraps a
    /// <see cref="PollDownloadData"/> payload that contains the signed URL
    /// from which the dataset CSV can be downloaded.
    /// </summary>
    private sealed class PollDownloadResponse
    {
        /// <summary>
        /// Payload object holding the signed download URL. Mapped from the
        /// JSON <c>data</c> property.
        /// </summary>
        [JsonPropertyName("data")]
        public PollDownloadData? Data { get; set; }
    }

    /// <summary>
    /// Inner payload returned alongside the data.gov.sg poll-download
    /// envelope. Exposes the short-lived signed URL used to fetch the
    /// dataset's CSV body.
    /// </summary>
    private sealed class PollDownloadData
    {
        /// <summary>
        /// Signed URL from which the HDB Resale Flat Prices CSV can be
        /// retrieved. Mapped from the JSON <c>url</c> property.
        /// </summary>
        [JsonPropertyName("url")]
        public string? Url { get; set; }
    }
}
