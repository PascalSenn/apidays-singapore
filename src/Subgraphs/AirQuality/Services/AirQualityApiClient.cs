using System.Text.Json;
using System.Text.Json.Serialization;
using AirQuality.Types;
using Microsoft.Extensions.Caching.Memory;

namespace AirQuality.Services;

/// <summary>
/// Typed HTTP client that reads NEA environmental observations (PM2.5, PSI
/// and UV index) from the data.gov.sg public API and exposes them as the
/// domain types consumed by the GraphQL layer.
/// </summary>
/// <remarks>
/// Responses are memoised in <see cref="IMemoryCache"/> for 15 minutes per
/// dataset to absorb spikes and to keep the subgraph responsive during the
/// apidays-singapore demo. When the project ships with a local cache fixture
/// under <c>Data/cache/</c> the client will short-circuit the HTTP call and
/// read the JSON file from disk instead, so the subgraph also works in
/// fully offline scenarios.
/// </remarks>
/// <param name="httpClient">
/// HTTP client configured by DI with a base address of
/// <c>https://api.data.gov.sg</c>.
/// </param>
/// <param name="cache">
/// In-memory cache used to memoise deserialised dataset responses for the TTL
/// defined by <see cref="_cacheTtl"/>.
/// </param>
public sealed class AirQualityApiClient(HttpClient httpClient, IMemoryCache cache)
{
    /// <summary>
    /// How long deserialised dataset responses are retained in
    /// <see cref="IMemoryCache"/> before being re-fetched.
    /// </summary>
    private static readonly TimeSpan _cacheTtl = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Builds a composite <see cref="AirQualityReading"/> for the supplied
    /// NEA region from the latest PM2.5, PSI and UV datasets.
    /// </summary>
    /// <param name="region">
    /// The cardinal NEA region (NORTH, SOUTH, EAST, WEST, CENTRAL). Unknown
    /// values defensively fall back to <see cref="RegionName.CENTRAL"/>.
    /// </param>
    /// <returns>
    /// A populated <see cref="AirQualityReading"/>. When a particular dataset
    /// or per-region entry is unavailable, the corresponding field defaults
    /// to <c>0</c>; this method does not return <see langword="null"/>.
    /// PM2.5 is expressed in μg/m³, PSI and its sub-indices are
    /// dimensionless, and the UV value is dimensionless and typically in the
    /// 0-11+ range.
    /// </returns>
    public AirQualityReading? GetAirQuality(RegionName region)
    {
        var regionKey = region switch
        {
            RegionName.NORTH => "north",
            RegionName.SOUTH => "south",
            RegionName.EAST => "east",
            RegionName.WEST => "west",
            RegionName.CENTRAL => "central",
            _ => "central"
        };

        var pm25Data = GetCached("pm25", () =>
            FetchAsync<Pm25Response>("/v1/environment/pm25"));
        var psiData = GetCached("psi", () =>
            FetchAsync<PsiResponse>("/v1/environment/psi"));
        var uvData = GetCached("uv", () =>
            FetchAsync<UvResponse>("/v1/environment/uv-index"));

        var pm25Value = GetPm25Value(pm25Data, regionKey);
        var psiReadings = GetPsiReadings(psiData, regionKey);
        var uvValue = GetLatestUvValue(uvData);

        return new AirQualityReading
        {
            Pm25 = pm25Value,
            PsiTwentyFourHourly = psiReadings.PsiTwentyFourHourly,
            O3SubIndex = psiReadings.O3SubIndex,
            Pm10SubIndex = psiReadings.Pm10SubIndex,
            CoSubIndex = psiReadings.CoSubIndex,
            So2SubIndex = psiReadings.So2SubIndex,
            No2SubIndex = psiReadings.No2SubIndex,
            Pm25SubIndex = psiReadings.Pm25SubIndex,
            UvValue = uvValue
        };
    }

    /// <summary>
    /// Returns the latest UV-index reading from the data.gov.sg
    /// <c>/v1/environment/uv-index</c> dataset. NEA publishes UV island-wide
    /// and is therefore not parameterised by region.
    /// </summary>
    /// <returns>
    /// The most recent <see cref="UvIndex"/>, or <see langword="null"/> when
    /// the dataset is empty or contains no index entries. The value is
    /// dimensionless (0-11+); the timestamp is the UTC instant at which NEA
    /// recorded the reading.
    /// </returns>
    public UvIndex? GetUvIndex()
    {
        var uvData = GetCached("uv", () =>
            FetchAsync<UvResponse>("/v1/environment/uv-index"));

        if (uvData?.Items is not { Count: > 0 })
        {
            return null;
        }

        var item = uvData.Items[^1];
        if (item.Index is not { Count: > 0 })
        {
            return null;
        }

        var latest = item.Index[^1];
        return new UvIndex(
            Value: (int)(latest.Value ?? 0),
            Timestamp: latest.Timestamp ?? DateTime.UtcNow
        );
    }

    /// <summary>
    /// Extracts the PM2.5 one-hour-mean value for the requested region from a
    /// deserialised <see cref="Pm25Response"/>.
    /// </summary>
    /// <param name="data">
    /// The cached PM2.5 dataset response, or <see langword="null"/> when no
    /// data is available.
    /// </param>
    /// <param name="regionKey">
    /// The lowercase NEA region key (one of <c>north</c>, <c>south</c>,
    /// <c>east</c>, <c>west</c>, <c>central</c>).
    /// </param>
    /// <returns>
    /// The PM2.5 concentration in micrograms per cubic metre (μg/m³), or
    /// <c>0</c> when the dataset, the latest item, or the per-region value is
    /// missing.
    /// </returns>
    private static int GetPm25Value(Pm25Response? data, string regionKey)
    {
        if (data?.Items is not { Count: > 0 })
        {
            return 0;
        }

        var item = data.Items[^1];
        if (item.Readings?.Pm25OneHourly is null)
        {
            return 0;
        }

        if (item.Readings.Pm25OneHourly.TryGetValue(regionKey, out var value))
        {
            return (int)value;
        }

        return 0;
    }

    /// <summary>
    /// Projects the latest PSI item onto a flat <see cref="PsiReadings"/>
    /// tuple for the requested region.
    /// </summary>
    /// <param name="data">
    /// The cached PSI dataset response, or <see langword="null"/> when no
    /// data is available.
    /// </param>
    /// <param name="regionKey">
    /// The lowercase NEA region key (one of <c>north</c>, <c>south</c>,
    /// <c>east</c>, <c>west</c>, <c>central</c>).
    /// </param>
    /// <returns>
    /// A <see cref="PsiReadings"/> containing the 24-hour PSI and per-pollutant
    /// sub-indices for the region. Missing values default to <c>0</c>.
    /// </returns>
    private static PsiReadings GetPsiReadings(PsiResponse? data, string regionKey)
    {
        if (data?.Items is not { Count: > 0 })
        {
            return default;
        }

        var item = data.Items[^1];
        var readings = item.Readings;
        if (readings is null)
        {
            return default;
        }

        return new PsiReadings(
            PsiTwentyFourHourly: GetRegionValue(readings.PsiTwentyFourHourly, regionKey),
            O3SubIndex: GetRegionValue(readings.O3SubIndex, regionKey),
            Pm10SubIndex: GetRegionValue(readings.Pm10SubIndex, regionKey),
            CoSubIndex: GetRegionValue(readings.CoSubIndex, regionKey),
            So2SubIndex: GetRegionValue(readings.So2SubIndex, regionKey),
            No2SubIndex: GetRegionValue(readings.No2SubIndex, regionKey),
            Pm25SubIndex: GetRegionValue(readings.Pm25SubIndex, regionKey)
        );
    }

    /// <summary>
    /// Safely looks up a region-keyed value from one of the per-pollutant
    /// dictionaries returned by the PSI dataset.
    /// </summary>
    /// <param name="dict">
    /// The region-to-value map, or <see langword="null"/> when the dataset did
    /// not include this pollutant.
    /// </param>
    /// <param name="regionKey">
    /// The lowercase NEA region key.
    /// </param>
    /// <returns>
    /// The integer-cast value for the region, or <c>0</c> when the dictionary
    /// is missing or does not contain the requested key.
    /// </returns>
    private static int GetRegionValue(Dictionary<string, double>? dict, string regionKey)
    {
        if (dict is not null && dict.TryGetValue(regionKey, out var value))
        {
            return (int)value;
        }
        return 0;
    }

    /// <summary>
    /// Returns the most recent UV value from a deserialised
    /// <see cref="UvResponse"/>.
    /// </summary>
    /// <param name="data">
    /// The cached UV-index dataset response, or <see langword="null"/>.
    /// </param>
    /// <returns>
    /// The latest dimensionless UV index as an integer, or <c>0</c> when no
    /// reading is available.
    /// </returns>
    private static int GetLatestUvValue(UvResponse? data)
    {
        if (data?.Items is not { Count: > 0 })
        {
            return 0;
        }

        var item = data.Items[^1];
        if (item.Index is not { Count: > 0 })
        {
            return 0;
        }

        return (int)(item.Index[^1].Value ?? 0);
    }

    /// <summary>
    /// Retrieves a deserialised dataset from <see cref="IMemoryCache"/>,
    /// falling back to the supplied asynchronous <paramref name="factory"/>
    /// and caching the result for <see cref="_cacheTtl"/> on success.
    /// </summary>
    /// <typeparam name="T">The dataset response type.</typeparam>
    /// <param name="key">A unique cache key per dataset.</param>
    /// <param name="factory">
    /// Asynchronous loader invoked on cache miss. The result is fetched
    /// synchronously via <see cref="System.Runtime.CompilerServices.TaskAwaiter{TResult}.GetResult"/>.
    /// </param>
    /// <returns>
    /// The cached or newly fetched value, or <see langword="null"/> when the
    /// factory throws or returns <see langword="null"/>.
    /// </returns>
    private T? GetCached<T>(string key, Func<Task<T?>> factory) where T : class
    {
        if (cache.TryGetValue<T>(key, out var cached) && cached is not null)
        {
            return cached;
        }

        try
        {
            var result = factory().GetAwaiter().GetResult();
            if (result is not null)
            {
                cache.Set(key, result, _cacheTtl);
            }
            return result;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Directory containing the on-disk cache fixtures
    /// (<c>pm25.json</c>, <c>psi.json</c>, <c>uv-index.json</c>) shipped with
    /// the subgraph so that it remains functional offline.
    /// </summary>
    private static readonly string CacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");

    /// <summary>
    /// Fetches and deserialises a NEA dataset response from disk if a local
    /// fixture exists, falling back to an HTTP <c>GET</c> against
    /// <c>api.data.gov.sg</c> otherwise.
    /// </summary>
    /// <typeparam name="T">The expected response shape.</typeparam>
    /// <param name="path">
    /// The relative path of the NEA endpoint (for example
    /// <c>/v1/environment/pm25</c>); the trailing path segment is used to
    /// derive the on-disk fixture filename.
    /// </param>
    /// <returns>
    /// The deserialised response, or <see langword="null"/> when JSON
    /// deserialisation yields no object. HTTP failures surface as exceptions
    /// (and are swallowed by <see cref="GetCached{T}"/>).
    /// </returns>
    private async Task<T?> FetchAsync<T>(string path) where T : class
    {
        var segment = path.Split('?')[0].Split('/')[^1];
        var cacheFile = Path.Combine(CacheDir, segment + ".json");
        if (File.Exists(cacheFile))
        {
            var json = await File.ReadAllTextAsync(cacheFile);
            return JsonSerializer.Deserialize<T>(json);
        }

        var response = await httpClient.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>();
    }

    /// <summary>
    /// Flat projection of one NEA PSI item for a single region. Used as an
    /// internal carrier between <see cref="GetPsiReadings"/> and
    /// <see cref="GetAirQuality"/>.
    /// </summary>
    /// <param name="PsiTwentyFourHourly">The 24-hour PSI (dimensionless).</param>
    /// <param name="O3SubIndex">The ozone (O3) PSI sub-index (dimensionless).</param>
    /// <param name="Pm10SubIndex">The PM10 PSI sub-index (dimensionless).</param>
    /// <param name="CoSubIndex">The carbon monoxide (CO) PSI sub-index (dimensionless).</param>
    /// <param name="So2SubIndex">The sulfur dioxide (SO2) PSI sub-index (dimensionless).</param>
    /// <param name="No2SubIndex">The nitrogen dioxide (NO2) one-hour-max sub-index (dimensionless).</param>
    /// <param name="Pm25SubIndex">The PM2.5 PSI sub-index (dimensionless).</param>
    private readonly record struct PsiReadings(
        int PsiTwentyFourHourly,
        int O3SubIndex,
        int Pm10SubIndex,
        int CoSubIndex,
        int So2SubIndex,
        int No2SubIndex,
        int Pm25SubIndex);

    // --- API DTOs ---

    /// <summary>
    /// Top-level shape of the data.gov.sg <c>/v1/environment/pm25</c>
    /// response, retaining only the fields consumed by this subgraph.
    /// </summary>
    internal sealed class Pm25Response
    {
        /// <summary>
        /// The chronological list of PM2.5 snapshots; the subgraph reads the
        /// last entry as the freshest reading.
        /// </summary>
        [JsonPropertyName("items")]
        public List<Pm25Item>? Items { get; set; }
    }

    /// <summary>
    /// A single PM2.5 snapshot inside <see cref="Pm25Response.Items"/>.
    /// </summary>
    internal sealed class Pm25Item
    {
        /// <summary>
        /// The per-region PM2.5 readings carried by this snapshot.
        /// </summary>
        [JsonPropertyName("readings")]
        public Pm25Readings? Readings { get; set; }
    }

    /// <summary>
    /// Per-region readings inside a <see cref="Pm25Item"/>.
    /// </summary>
    internal sealed class Pm25Readings
    {
        /// <summary>
        /// One-hour mean PM2.5 concentrations in micrograms per cubic metre
        /// (μg/m³), keyed by NEA region (<c>north</c>, <c>south</c>,
        /// <c>east</c>, <c>west</c>, <c>central</c>). Sourced from the
        /// <c>pm25_one_hourly</c> field.
        /// </summary>
        [JsonPropertyName("pm25_one_hourly")]
        public Dictionary<string, double>? Pm25OneHourly { get; set; }
    }

    /// <summary>
    /// Top-level shape of the data.gov.sg <c>/v1/environment/psi</c>
    /// response, retaining only the fields consumed by this subgraph.
    /// </summary>
    internal sealed class PsiResponse
    {
        /// <summary>
        /// The chronological list of PSI snapshots; the subgraph reads the
        /// last entry as the freshest reading.
        /// </summary>
        [JsonPropertyName("items")]
        public List<PsiItem>? Items { get; set; }
    }

    /// <summary>
    /// A single PSI snapshot inside <see cref="PsiResponse.Items"/>.
    /// </summary>
    internal sealed class PsiItem
    {
        /// <summary>
        /// The per-region PSI and per-pollutant sub-indices carried by this
        /// snapshot.
        /// </summary>
        [JsonPropertyName("readings")]
        public PsiItemReadings? Readings { get; set; }
    }

    /// <summary>
    /// Per-region PSI and sub-index dictionaries from a <see cref="PsiItem"/>.
    /// Every value is dimensionless; keys are NEA region identifiers.
    /// </summary>
    internal sealed class PsiItemReadings
    {
        /// <summary>
        /// The 24-hour PSI per region. Sourced from the
        /// <c>psi_twenty_four_hourly</c> field.
        /// </summary>
        [JsonPropertyName("psi_twenty_four_hourly")]
        public Dictionary<string, double>? PsiTwentyFourHourly { get; set; }

        /// <summary>
        /// The ozone (O3) PSI sub-index per region. Sourced from the
        /// <c>o3_sub_index</c> field.
        /// </summary>
        [JsonPropertyName("o3_sub_index")]
        public Dictionary<string, double>? O3SubIndex { get; set; }

        /// <summary>
        /// The PM10 PSI sub-index per region. Sourced from the
        /// <c>pm10_sub_index</c> field.
        /// </summary>
        [JsonPropertyName("pm10_sub_index")]
        public Dictionary<string, double>? Pm10SubIndex { get; set; }

        /// <summary>
        /// The carbon monoxide (CO) PSI sub-index per region. Sourced from
        /// the <c>co_sub_index</c> field.
        /// </summary>
        [JsonPropertyName("co_sub_index")]
        public Dictionary<string, double>? CoSubIndex { get; set; }

        /// <summary>
        /// The sulfur dioxide (SO2) PSI sub-index per region. Sourced from
        /// the <c>so2_sub_index</c> field.
        /// </summary>
        [JsonPropertyName("so2_sub_index")]
        public Dictionary<string, double>? So2SubIndex { get; set; }

        /// <summary>
        /// The nitrogen dioxide (NO2) one-hour-max sub-index per region.
        /// Sourced from the <c>no2_one_hour_max</c> field; the upstream
        /// dataset reports NO2 as a one-hour maximum rather than as a
        /// canonical PSI sub-index.
        /// </summary>
        [JsonPropertyName("no2_one_hour_max")]
        public Dictionary<string, double>? No2SubIndex { get; set; }

        /// <summary>
        /// The PM2.5 PSI sub-index per region. Sourced from the
        /// <c>pm25_sub_index</c> field.
        /// </summary>
        [JsonPropertyName("pm25_sub_index")]
        public Dictionary<string, double>? Pm25SubIndex { get; set; }
    }

    /// <summary>
    /// Top-level shape of the data.gov.sg <c>/v1/environment/uv-index</c>
    /// response, retaining only the fields consumed by this subgraph.
    /// </summary>
    internal sealed class UvResponse
    {
        /// <summary>
        /// The list of UV-index time buckets; the subgraph reads the last
        /// entry to find the freshest sample.
        /// </summary>
        [JsonPropertyName("items")]
        public List<UvItem>? Items { get; set; }
    }

    /// <summary>
    /// A single time bucket inside <see cref="UvResponse.Items"/>, carrying a
    /// list of sub-hourly UV samples.
    /// </summary>
    internal sealed class UvItem
    {
        /// <summary>
        /// The chronological sequence of UV-index samples; the subgraph reads
        /// the last entry as the freshest reading.
        /// </summary>
        [JsonPropertyName("index")]
        public List<UvReading>? Index { get; set; }
    }

    /// <summary>
    /// One UV-index sample inside a <see cref="UvItem"/>.
    /// </summary>
    internal sealed class UvReading
    {
        /// <summary>
        /// The UV index value (dimensionless, typically 0-11+) for this
        /// sample. Sourced from the <c>value</c> field.
        /// </summary>
        [JsonPropertyName("value")]
        public double? Value { get; set; }

        /// <summary>
        /// The UTC timestamp at which NEA recorded this sample. Sourced from
        /// the <c>timestamp</c> field.
        /// </summary>
        [JsonPropertyName("timestamp")]
        public DateTime? Timestamp { get; set; }
    }
}
