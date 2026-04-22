using System.Text.Json;
using System.Text.Json.Serialization;
using AirQuality.Types;
using Microsoft.Extensions.Caching.Memory;

namespace AirQuality.Services;

public sealed class AirQualityApiClient(HttpClient httpClient, IMemoryCache cache)
{
    private static readonly TimeSpan _cacheTtl = TimeSpan.FromMinutes(15);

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

    private static int GetRegionValue(Dictionary<string, double>? dict, string regionKey)
    {
        if (dict is not null && dict.TryGetValue(regionKey, out var value))
        {
            return (int)value;
        }
        return 0;
    }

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

    private static readonly string CacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");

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

    private readonly record struct PsiReadings(
        int PsiTwentyFourHourly,
        int O3SubIndex,
        int Pm10SubIndex,
        int CoSubIndex,
        int So2SubIndex,
        int No2SubIndex,
        int Pm25SubIndex);

    // --- API DTOs ---

    internal sealed class Pm25Response
    {
        [JsonPropertyName("items")]
        public List<Pm25Item>? Items { get; set; }
    }

    internal sealed class Pm25Item
    {
        [JsonPropertyName("readings")]
        public Pm25Readings? Readings { get; set; }
    }

    internal sealed class Pm25Readings
    {
        [JsonPropertyName("pm25_one_hourly")]
        public Dictionary<string, double>? Pm25OneHourly { get; set; }
    }

    internal sealed class PsiResponse
    {
        [JsonPropertyName("items")]
        public List<PsiItem>? Items { get; set; }
    }

    internal sealed class PsiItem
    {
        [JsonPropertyName("readings")]
        public PsiItemReadings? Readings { get; set; }
    }

    internal sealed class PsiItemReadings
    {
        [JsonPropertyName("psi_twenty_four_hourly")]
        public Dictionary<string, double>? PsiTwentyFourHourly { get; set; }

        [JsonPropertyName("o3_sub_index")]
        public Dictionary<string, double>? O3SubIndex { get; set; }

        [JsonPropertyName("pm10_sub_index")]
        public Dictionary<string, double>? Pm10SubIndex { get; set; }

        [JsonPropertyName("co_sub_index")]
        public Dictionary<string, double>? CoSubIndex { get; set; }

        [JsonPropertyName("so2_sub_index")]
        public Dictionary<string, double>? So2SubIndex { get; set; }

        [JsonPropertyName("no2_one_hour_max")]
        public Dictionary<string, double>? No2SubIndex { get; set; }

        [JsonPropertyName("pm25_sub_index")]
        public Dictionary<string, double>? Pm25SubIndex { get; set; }
    }

    internal sealed class UvResponse
    {
        [JsonPropertyName("items")]
        public List<UvItem>? Items { get; set; }
    }

    internal sealed class UvItem
    {
        [JsonPropertyName("index")]
        public List<UvReading>? Index { get; set; }
    }

    internal sealed class UvReading
    {
        [JsonPropertyName("value")]
        public double? Value { get; set; }

        [JsonPropertyName("timestamp")]
        public DateTime? Timestamp { get; set; }
    }
}
