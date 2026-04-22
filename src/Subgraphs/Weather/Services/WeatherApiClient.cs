using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Weather.Types;

namespace Weather.Services;

public sealed class WeatherApiClient(HttpClient httpClient, IMemoryCache cache)
{
    private static readonly AreaDefinition[] _areas =
    [
        new("Ang Mo Kio", 1.3750, 103.8500, RegionName.CENTRAL),
        new("Bedok", 1.3210, 103.9240, RegionName.EAST),
        new("Bishan", 1.3500, 103.8490, RegionName.CENTRAL),
        new("Boon Lay", 1.3040, 103.7010, RegionName.WEST),
        new("Bukit Batok", 1.3530, 103.7540, RegionName.WEST),
        new("Bukit Merah", 1.2770, 103.8190, RegionName.SOUTH),
        new("Bukit Panjang", 1.3800, 103.7620, RegionName.WEST),
        new("Bukit Timah", 1.3250, 103.7910, RegionName.CENTRAL),
        new("Central Water Catchment", 1.3800, 103.8050, RegionName.CENTRAL),
        new("Changi", 1.3570, 103.9870, RegionName.EAST),
        new("Choa Chu Kang", 1.3780, 103.7440, RegionName.WEST),
        new("City", 1.2920, 103.8440, RegionName.SOUTH),
        new("Clementi", 1.3150, 103.7650, RegionName.WEST),
        new("Geylang", 1.3180, 103.8840, RegionName.EAST),
        new("Hougang", 1.3610, 103.8860, RegionName.EAST),
        new("Jalan Bahar", 1.3470, 103.6700, RegionName.WEST),
        new("Jurong East", 1.3330, 103.7420, RegionName.WEST),
        new("Jurong Island", 1.2660, 103.6990, RegionName.WEST),
        new("Jurong West", 1.3400, 103.7090, RegionName.WEST),
        new("Kallang", 1.3120, 103.8620, RegionName.SOUTH),
        new("Lim Chu Kang", 1.4380, 103.7170, RegionName.NORTH),
        new("Mandai", 1.4190, 103.8120, RegionName.NORTH),
        new("Marine Parade", 1.3020, 103.8950, RegionName.SOUTH),
        new("Novena", 1.3200, 103.8380, RegionName.CENTRAL),
        new("Pasir Ris", 1.3700, 103.9480, RegionName.EAST),
        new("Paya Lebar", 1.3580, 103.9140, RegionName.EAST),
        new("Pioneer", 1.3150, 103.6750, RegionName.WEST),
        new("Pulau Tekong", 1.4030, 104.0530, RegionName.EAST),
        new("Pulau Ubin", 1.4040, 103.9600, RegionName.EAST),
        new("Queenstown", 1.2960, 103.7860, RegionName.SOUTH),
        new("Seletar", 1.4080, 103.8680, RegionName.NORTH),
        new("Sembawang", 1.4450, 103.8200, RegionName.NORTH),
        new("Sengkang", 1.3870, 103.8910, RegionName.EAST),
        new("Sentosa", 1.2430, 103.8320, RegionName.SOUTH),
        new("Serangoon", 1.3570, 103.8660, RegionName.EAST),
        new("Southern Islands", 1.2080, 103.8420, RegionName.SOUTH),
        new("Sungei Kadut", 1.4130, 103.7620, RegionName.NORTH),
        new("Tampines", 1.3540, 103.9440, RegionName.EAST),
        new("Tanglin", 1.3080, 103.8130, RegionName.CENTRAL),
        new("Tengah", 1.3740, 103.7220, RegionName.WEST),
        new("Toa Payoh", 1.3340, 103.8560, RegionName.CENTRAL),
        new("Tuas", 1.2940, 103.6350, RegionName.WEST),
        new("Western Islands", 1.2060, 103.7470, RegionName.WEST),
        new("Western Water Catchment", 1.4050, 103.6890, RegionName.NORTH),
        new("Woodlands", 1.4320, 103.7870, RegionName.NORTH),
        new("Yishun", 1.4180, 103.8390, RegionName.NORTH),
    ];

    private static readonly Dictionary<string, AreaDefinition> _areasByName =
        _areas.ToDictionary(a => a.Name, StringComparer.OrdinalIgnoreCase);

    public Area? GetArea(string name)
    {
        if (!_areasByName.TryGetValue(name, out var def))
        {
            return null;
        }

        var forecasts = GetTwoHourForecasts();
        forecasts.TryGetValue(name, out var forecast);

        return new Area
        {
            Name = def.Name,
            Latitude = def.Latitude,
            Longitude = def.Longitude,
            RegionName = def.Region,
            Forecast = forecast
        };
    }

    public IReadOnlyList<Area> GetAllAreas()
    {
        var forecasts = GetTwoHourForecasts();

        return _areas.Select(def =>
        {
            forecasts.TryGetValue(def.Name, out var forecast);
            return new Area
            {
                Name = def.Name,
                Latitude = def.Latitude,
                Longitude = def.Longitude,
                RegionName = def.Region,
                Forecast = forecast
            };
        }).ToList();
    }

    public IReadOnlyList<Area> GetAreasInRegion(RegionName region)
    {
        var forecasts = GetTwoHourForecasts();

        return _areas
            .Where(a => a.Region == region)
            .Select(def =>
            {
                forecasts.TryGetValue(def.Name, out var forecast);
                return new Area
                {
                    Name = def.Name,
                    Latitude = def.Latitude,
                    Longitude = def.Longitude,
                    RegionName = def.Region,
                    Forecast = forecast
                };
            }).ToList();
    }

    public RegionForecast? GetRegionForecast(RegionName region)
    {
        var data = GetCached("24hr-forecast", TimeSpan.FromMinutes(30), () =>
            FetchAsync<TwentyFourHourResponse>("/v1/environment/24-hour-weather-forecast"));

        if (data?.Items is not { Count: > 0 })
        {
            return null;
        }

        var item = data.Items[0];
        var regionKey = region switch
        {
            RegionName.NORTH => "north",
            RegionName.SOUTH => "south",
            RegionName.EAST => "east",
            RegionName.WEST => "west",
            RegionName.CENTRAL => "central",
            _ => "central"
        };

        var periods = item.Periods;
        if (periods is not { Count: > 0 })
        {
            return null;
        }

        var period = periods[0];
        if (!period.Regions.TryGetValue(regionKey, out var forecast))
        {
            return null;
        }

        return new RegionForecast(
            Forecast: forecast,
            TemperatureLow: item.General?.Temperature?.Low ?? 0,
            TemperatureHigh: item.General?.Temperature?.High ?? 0,
            HumidityLow: item.General?.RelativeHumidity?.Low ?? 0,
            HumidityHigh: item.General?.RelativeHumidity?.High ?? 0,
            WindSpeed: item.General?.Wind?.Speed?.Low is not null
                ? $"{item.General.Wind.Speed.Low}-{item.General.Wind.Speed.High} km/h"
                : "N/A",
            WindDirection: item.General?.Wind?.Direction ?? "N/A"
        );
    }

    public IReadOnlyList<DayForecast> GetFourDayForecast()
    {
        var data = GetCached("4day-forecast", TimeSpan.FromHours(2), () =>
            FetchAsync<FourDayResponse>("/v1/environment/4-day-weather-forecast"));

        if (data?.Items is not { Count: > 0 })
        {
            return [];
        }

        var forecasts = data.Items[0].Forecasts;
        if (forecasts is null)
        {
            return [];
        }

        return forecasts.Select(f => new DayForecast(
            Date: DateOnly.TryParse(f.Date, out var d) ? d : DateOnly.FromDateTime(DateTime.Today),
            Forecast: f.Forecast ?? "N/A",
            TemperatureLow: f.Temperature?.Low ?? 0,
            TemperatureHigh: f.Temperature?.High ?? 0,
            HumidityLow: f.RelativeHumidity?.Low ?? 0,
            HumidityHigh: f.RelativeHumidity?.High ?? 0,
            WindSpeed: f.Wind?.Speed?.Low is not null
                ? $"{f.Wind.Speed.Low}-{f.Wind.Speed.High} km/h"
                : "N/A",
            WindDirection: f.Wind?.Direction ?? "N/A"
        )).ToList();
    }

    public WeatherStation? GetNearestStation(double lat, double lng)
    {
        var today = DateTime.Today.ToString("yyyy-MM-dd");

        var rainfall = GetCached($"rainfall-{today}", TimeSpan.FromMinutes(2), () =>
            FetchAsync<StationReadingResponse>($"/v1/environment/rainfall?date={today}"));
        var temperature = GetCached($"temperature-{today}", TimeSpan.FromMinutes(2), () =>
            FetchAsync<StationReadingResponse>($"/v1/environment/air-temperature?date={today}"));
        var humidity = GetCached($"humidity-{today}", TimeSpan.FromMinutes(2), () =>
            FetchAsync<StationReadingResponse>($"/v1/environment/relative-humidity?date={today}"));
        var windDir = GetCached($"wind-direction-{today}", TimeSpan.FromMinutes(2), () =>
            FetchAsync<StationReadingResponse>($"/v1/environment/wind-direction?date={today}"));
        var windSpd = GetCached($"wind-speed-{today}", TimeSpan.FromMinutes(2), () =>
            FetchAsync<StationReadingResponse>($"/v1/environment/wind-speed?date={today}"));

        var stations = BuildStationIndex(rainfall);
        if (stations.Count == 0)
        {
            stations = BuildStationIndex(temperature);
        }

        if (stations.Count == 0)
        {
            return null;
        }

        var nearest = stations.Values
            .OrderBy(s => HaversineDistance(lat, lng, s.Latitude, s.Longitude))
            .First();

        var tempReading = GetLatestReading(temperature, nearest.Id);
        var humidityReading = GetLatestReading(humidity, nearest.Id);
        var rainfallReading = GetLatestReading(rainfall, nearest.Id);
        var windDirReading = GetLatestReading(windDir, nearest.Id);
        var windSpdReading = GetLatestReading(windSpd, nearest.Id);

        return new WeatherStation(
            Id: nearest.Id,
            Name: nearest.Name,
            Latitude: nearest.Latitude,
            Longitude: nearest.Longitude,
            Temperature: tempReading,
            Humidity: humidityReading,
            Rainfall: rainfallReading,
            WindDirection: windDirReading is not null ? (int)windDirReading : null,
            WindSpeed: windSpdReading
        );
    }

    private Dictionary<string, string> GetTwoHourForecasts()
    {
        var data = GetCached("2hr-forecast", TimeSpan.FromMinutes(5), () =>
            FetchAsync<TwoHourResponse>("/v1/environment/2-hour-weather-forecast"));

        if (data?.Items is not { Count: > 0 })
        {
            return new Dictionary<string, string>();
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var item = data.Items[^1];
        if (item.Forecasts is not null)
        {
            foreach (var f in item.Forecasts)
            {
                if (f.Area is not null && f.Forecast is not null)
                {
                    result[f.Area] = f.Forecast;
                }
            }
        }

        return result;
    }

    private static Dictionary<string, StationInfo> BuildStationIndex(StationReadingResponse? response)
    {
        var result = new Dictionary<string, StationInfo>();
        if (response?.Metadata?.Stations is null)
        {
            return result;
        }

        foreach (var station in response.Metadata.Stations)
        {
            if (station.Id is not null)
            {
                result[station.Id] = new StationInfo(
                    station.Id,
                    station.Name ?? station.Id,
                    station.Location?.Latitude ?? 0,
                    station.Location?.Longitude ?? 0
                );
            }
        }

        return result;
    }

    private static double? GetLatestReading(StationReadingResponse? response, string stationId)
    {
        if (response?.Items is not { Count: > 0 })
        {
            return null;
        }

        var item = response.Items[^1];
        var reading = item.Readings?.FirstOrDefault(r =>
            string.Equals(r.StationId, stationId, StringComparison.OrdinalIgnoreCase));

        return reading?.Value;
    }

    private T? GetCached<T>(string key, TimeSpan ttl, Func<Task<T?>> factory) where T : class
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
                cache.Set(key, result, ttl);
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

    private static double HaversineDistance(double lat1, double lng1, double lat2, double lng2)
    {
        const double r = 6371.0;
        var dLat = ToRadians(lat2 - lat1);
        var dLng = ToRadians(lng2 - lng1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2)) *
                Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return r * c;
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180.0;

    private sealed record AreaDefinition(string Name, double Latitude, double Longitude, RegionName Region);

    private sealed record StationInfo(string Id, string Name, double Latitude, double Longitude);

    // --- API DTOs ---

    internal sealed class TwoHourResponse
    {
        [JsonPropertyName("items")]
        public List<TwoHourItem>? Items { get; set; }
    }

    internal sealed class TwoHourItem
    {
        [JsonPropertyName("forecasts")]
        public List<TwoHourForecast>? Forecasts { get; set; }
    }

    internal sealed class TwoHourForecast
    {
        [JsonPropertyName("area")]
        public string? Area { get; set; }

        [JsonPropertyName("forecast")]
        public string? Forecast { get; set; }
    }

    internal sealed class TwentyFourHourResponse
    {
        [JsonPropertyName("items")]
        public List<TwentyFourHourItem>? Items { get; set; }
    }

    internal sealed class TwentyFourHourItem
    {
        [JsonPropertyName("general")]
        public GeneralForecast? General { get; set; }

        [JsonPropertyName("periods")]
        public List<ForecastPeriod>? Periods { get; set; }
    }

    internal sealed class GeneralForecast
    {
        [JsonPropertyName("temperature")]
        public RangeValue? Temperature { get; set; }

        [JsonPropertyName("relative_humidity")]
        public RangeValue? RelativeHumidity { get; set; }

        [JsonPropertyName("wind")]
        public WindForecast? Wind { get; set; }
    }

    internal sealed class WindForecast
    {
        [JsonPropertyName("speed")]
        public RangeValue? Speed { get; set; }

        [JsonPropertyName("direction")]
        public string? Direction { get; set; }
    }

    internal sealed class RangeValue
    {
        [JsonPropertyName("low")]
        public int? Low { get; set; }

        [JsonPropertyName("high")]
        public int? High { get; set; }
    }

    internal sealed class ForecastPeriod
    {
        [JsonPropertyName("regions")]
        public Dictionary<string, string> Regions { get; set; } = new();
    }

    internal sealed class FourDayResponse
    {
        [JsonPropertyName("items")]
        public List<FourDayItem>? Items { get; set; }
    }

    internal sealed class FourDayItem
    {
        [JsonPropertyName("forecasts")]
        public List<FourDayForecast>? Forecasts { get; set; }
    }

    internal sealed class FourDayForecast
    {
        [JsonPropertyName("date")]
        public string? Date { get; set; }

        [JsonPropertyName("forecast")]
        public string? Forecast { get; set; }

        [JsonPropertyName("temperature")]
        public RangeValue? Temperature { get; set; }

        [JsonPropertyName("relative_humidity")]
        public RangeValue? RelativeHumidity { get; set; }

        [JsonPropertyName("wind")]
        public WindForecast? Wind { get; set; }
    }

    internal sealed class StationReadingResponse
    {
        [JsonPropertyName("metadata")]
        public StationMetadata? Metadata { get; set; }

        [JsonPropertyName("items")]
        public List<ReadingItem>? Items { get; set; }
    }

    internal sealed class StationMetadata
    {
        [JsonPropertyName("stations")]
        public List<StationDto>? Stations { get; set; }
    }

    internal sealed class StationDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("location")]
        public LocationDto? Location { get; set; }
    }

    internal sealed class LocationDto
    {
        [JsonPropertyName("latitude")]
        public double? Latitude { get; set; }

        [JsonPropertyName("longitude")]
        public double? Longitude { get; set; }
    }

    internal sealed class ReadingItem
    {
        [JsonPropertyName("readings")]
        public List<Reading>? Readings { get; set; }
    }

    internal sealed class Reading
    {
        [JsonPropertyName("station_id")]
        public string? StationId { get; set; }

        [JsonPropertyName("value")]
        public double? Value { get; set; }
    }
}
