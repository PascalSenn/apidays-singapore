using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Weather.Types;

namespace Weather.Services;

/// <summary>
/// HTTP client wrapper that fetches Singapore National Environment Agency (NEA)
/// weather data from data.gov.sg, exposes it as strongly-typed
/// <see cref="Weather.Types"/> records, and caches responses in process memory.
/// </summary>
/// <remarks>
/// <para>
/// The client is the single integration point between the GraphQL resolvers in
/// <see cref="Weather.Types"/> and the upstream NEA environment endpoints:
/// </para>
/// <list type="bullet">
///   <item><description><c>/v1/environment/2-hour-weather-forecast</c> - per-area short-term forecast.</description></item>
///   <item><description><c>/v1/environment/24-hour-weather-forecast</c> - per-region 24-hour outlook (temperature in °C, humidity in %, wind speed in km/h).</description></item>
///   <item><description><c>/v1/environment/4-day-weather-forecast</c> - 4-day outlook for Singapore as a whole.</description></item>
///   <item><description><c>/v1/environment/rainfall</c> - real-time station rainfall in millimetres.</description></item>
///   <item><description><c>/v1/environment/air-temperature</c> - real-time station air temperature in °C.</description></item>
///   <item><description><c>/v1/environment/relative-humidity</c> - real-time station humidity in %.</description></item>
///   <item><description><c>/v1/environment/wind-direction</c> - real-time wind direction in degrees from north (0-359).</description></item>
///   <item><description><c>/v1/environment/wind-speed</c> - real-time wind speed in knots.</description></item>
/// </list>
/// <para>
/// Results are cached per endpoint via <see cref="IMemoryCache"/> with TTLs tuned
/// to NEA's update cadence: 5 minutes for 2-hour forecasts, 30 minutes for 24-hour
/// forecasts, 2 hours for 4-day forecasts, and 2 minutes for live station
/// readings. On any HTTP failure the cached value (if any) continues to be served
/// and the request fails gracefully by returning <c>null</c> / an empty list.
/// </para>
/// <para>
/// The client also transparently falls back to bundled JSON cache files under
/// <c>Data/cache/</c> when present, which is convenient for offline development
/// and demos.
/// </para>
/// </remarks>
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

    /// <summary>
    /// Looks up a single Singapore <see cref="Area"/> by its canonical NEA name and
    /// attaches the most recent 2-hour forecast text for that area.
    /// </summary>
    /// <param name="name">
    /// The NEA area name (case-insensitive), e.g. "Tampines", "ang mo kio",
    /// "Pulau Ubin".
    /// </param>
    /// <returns>
    /// The corresponding <see cref="Area"/> with its <see cref="Area.Forecast"/>
    /// populated from the latest NEA 2-hour forecast item, or <c>null</c> if no
    /// area with that name exists in the catalogue.
    /// </returns>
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

    /// <summary>
    /// Returns every NEA area defined for Singapore, each hydrated with its
    /// current 2-hour forecast text where available.
    /// </summary>
    /// <returns>
    /// A read-only list of <see cref="Area"/> records covering all NEA sub-zones
    /// (Ang Mo Kio, Bedok, ..., Yishun). The <see cref="Area.Forecast"/> field may
    /// be <c>null</c> for areas missing from the latest 2-hour forecast item.
    /// </returns>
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

    /// <summary>
    /// Returns the subset of NEA areas that belong to the given Singapore
    /// <see cref="RegionName"/>, each hydrated with its current 2-hour forecast.
    /// </summary>
    /// <param name="region">
    /// The compass-style region whose member areas to return.
    /// </param>
    /// <returns>
    /// A read-only list of <see cref="Area"/> records whose
    /// <see cref="Area.RegionName"/> matches <paramref name="region"/>. Empty if
    /// no areas are catalogued for that region.
    /// </returns>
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

    /// <summary>
    /// Fetches the NEA 24-hour weather forecast for Singapore and projects the
    /// entry for the given <see cref="RegionName"/> into a <see cref="RegionForecast"/>.
    /// </summary>
    /// <remarks>
    /// Reads the first forecast period from the NEA <c>items[0].periods[0]</c>
    /// payload, then looks up the per-region forecast phrase under the
    /// <c>regions.&lt;name&gt;</c> key. Temperature is reported in °C, humidity in %,
    /// and wind speed is preserved as the original "<c>low-high km/h</c>" string.
    /// Responses are cached for 30 minutes.
    /// </remarks>
    /// <param name="region">The Singapore region whose 24-hour forecast to return.</param>
    /// <returns>
    /// A <see cref="RegionForecast"/> describing the current 24-hour outlook, or
    /// <c>null</c> if the upstream NEA payload is empty, the requested region is
    /// missing from the first forecast period, or the upstream request failed.
    /// </returns>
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

    /// <summary>
    /// Fetches the NEA 4-day weather forecast for Singapore and projects it into
    /// a list of <see cref="DayForecast"/> entries (one per upcoming day).
    /// </summary>
    /// <remarks>
    /// Temperature values are in °C, humidity values are in %, wind speed is
    /// pre-formatted as "<c>low-high km/h</c>", and wind direction is the
    /// cardinal/intercardinal label from NEA. Responses are cached for 2 hours.
    /// </remarks>
    /// <returns>
    /// A read-only list of day-by-day forecasts, or an empty list if the upstream
    /// NEA payload is missing, empty, or unreachable.
    /// </returns>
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

    /// <summary>
    /// Finds the NEA weather observation station closest to a WGS84 coordinate
    /// and hydrates it with the most recent live readings.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The station catalogue is built from the rainfall feed (falling back to the
    /// air-temperature feed if no rainfall stations are available). Distance is
    /// calculated with the great-circle haversine formula. The returned station
    /// reports:
    /// </para>
    /// <list type="bullet">
    ///   <item><description><see cref="WeatherStation.Temperature"/> in degrees Celsius (°C).</description></item>
    ///   <item><description><see cref="WeatherStation.Humidity"/> in percent (%).</description></item>
    ///   <item><description><see cref="WeatherStation.Rainfall"/> in millimetres (mm) for the most recent reporting interval.</description></item>
    ///   <item><description><see cref="WeatherStation.WindDirection"/> in degrees clockwise from true north (0-359).</description></item>
    ///   <item><description><see cref="WeatherStation.WindSpeed"/> in knots.</description></item>
    /// </list>
    /// <para>
    /// Each underlying feed is cached for 2 minutes per request day.
    /// </para>
    /// </remarks>
    /// <param name="lat">WGS84 latitude in decimal degrees of the point to search from.</param>
    /// <param name="lng">WGS84 longitude in decimal degrees of the point to search from.</param>
    /// <returns>
    /// The closest <see cref="WeatherStation"/> with its latest readings, or
    /// <c>null</c> if neither the rainfall nor air-temperature feed exposed any
    /// usable station metadata.
    /// </returns>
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

    /// <summary>
    /// Root deserialisation DTO for the NEA
    /// <c>/v1/environment/2-hour-weather-forecast</c> response from data.gov.sg.
    /// Mirrors the upstream JSON shape (<c>{"items": [...]}</c>).
    /// </summary>
    internal sealed class TwoHourResponse
    {
        /// <summary>
        /// The <c>items</c> array of timestamped forecast snapshots. The Weather
        /// subgraph reads the most recent entry (<c>items[^1]</c>) to find
        /// per-area forecast strings.
        /// </summary>
        [JsonPropertyName("items")]
        public List<TwoHourItem>? Items { get; set; }
    }

    /// <summary>
    /// A single timestamped item of the NEA 2-hour forecast response, holding the
    /// per-area forecast list for that observation.
    /// </summary>
    internal sealed class TwoHourItem
    {
        /// <summary>
        /// The <c>forecasts</c> array - one entry per NEA area with that area's
        /// forecast phrase.
        /// </summary>
        [JsonPropertyName("forecasts")]
        public List<TwoHourForecast>? Forecasts { get; set; }
    }

    /// <summary>
    /// A single per-area entry in the NEA 2-hour forecast item, pairing an area
    /// name with its short-term forecast description.
    /// </summary>
    internal sealed class TwoHourForecast
    {
        /// <summary>
        /// The NEA area name (e.g. "Tampines", "Pulau Ubin"). Matches the
        /// canonical names exposed by <see cref="Area.Name"/>.
        /// </summary>
        [JsonPropertyName("area")]
        public string? Area { get; set; }

        /// <summary>
        /// The short forecast description for the area (e.g. "Cloudy",
        /// "Light Rain", "Partly Cloudy (Day)").
        /// </summary>
        [JsonPropertyName("forecast")]
        public string? Forecast { get; set; }
    }

    /// <summary>
    /// Root deserialisation DTO for the NEA
    /// <c>/v1/environment/24-hour-weather-forecast</c> response from data.gov.sg.
    /// </summary>
    internal sealed class TwentyFourHourResponse
    {
        /// <summary>
        /// The <c>items</c> array of timestamped 24-hour forecast snapshots. The
        /// Weather subgraph reads <c>items[0]</c> as the current observation.
        /// </summary>
        [JsonPropertyName("items")]
        public List<TwentyFourHourItem>? Items { get; set; }
    }

    /// <summary>
    /// A single 24-hour forecast observation, containing the Singapore-wide
    /// "general" outlook plus per-region forecast periods.
    /// </summary>
    internal sealed class TwentyFourHourItem
    {
        /// <summary>
        /// Singapore-wide general outlook (temperature in °C, humidity in %,
        /// wind speed in km/h, wind direction as a cardinal label).
        /// </summary>
        [JsonPropertyName("general")]
        public GeneralForecast? General { get; set; }

        /// <summary>
        /// Per-region forecast periods. The Weather subgraph reads
        /// <c>periods[0]</c> to obtain the upcoming-period forecast for each
        /// <see cref="RegionName"/>.
        /// </summary>
        [JsonPropertyName("periods")]
        public List<ForecastPeriod>? Periods { get; set; }
    }

    /// <summary>
    /// The Singapore-wide "general" section of an NEA 24-hour forecast item,
    /// describing temperature, humidity and wind ranges.
    /// </summary>
    internal sealed class GeneralForecast
    {
        /// <summary>
        /// Expected temperature range for the day, in degrees Celsius (°C).
        /// </summary>
        [JsonPropertyName("temperature")]
        public RangeValue? Temperature { get; set; }

        /// <summary>
        /// Expected relative-humidity range for the day, as a percentage (%).
        /// </summary>
        [JsonPropertyName("relative_humidity")]
        public RangeValue? RelativeHumidity { get; set; }

        /// <summary>
        /// Expected wind speed range (km/h) and predominant direction (cardinal
        /// label) for the day.
        /// </summary>
        [JsonPropertyName("wind")]
        public WindForecast? Wind { get; set; }
    }

    /// <summary>
    /// Wind portion of an NEA forecast item: a speed range plus a cardinal /
    /// intercardinal direction label.
    /// </summary>
    internal sealed class WindForecast
    {
        /// <summary>
        /// Expected wind-speed range in kilometres per hour (km/h).
        /// </summary>
        [JsonPropertyName("speed")]
        public RangeValue? Speed { get; set; }

        /// <summary>
        /// Cardinal or intercardinal wind direction label (e.g. "N", "NE",
        /// "SSW") as published by NEA.
        /// </summary>
        [JsonPropertyName("direction")]
        public string? Direction { get; set; }
    }

    /// <summary>
    /// A simple integer range pair (low / high) as used by NEA forecast payloads
    /// for temperature, humidity and wind-speed bounds.
    /// </summary>
    internal sealed class RangeValue
    {
        /// <summary>
        /// The lower bound of the range. Units depend on the containing field
        /// (°C for temperature, % for humidity, km/h for wind speed).
        /// </summary>
        [JsonPropertyName("low")]
        public int? Low { get; set; }

        /// <summary>
        /// The upper bound of the range. Units depend on the containing field
        /// (°C for temperature, % for humidity, km/h for wind speed).
        /// </summary>
        [JsonPropertyName("high")]
        public int? High { get; set; }
    }

    /// <summary>
    /// A single forecast period inside an NEA 24-hour forecast item, mapping each
    /// region name (north, south, east, west, central) to its forecast phrase.
    /// </summary>
    internal sealed class ForecastPeriod
    {
        /// <summary>
        /// Region-keyed dictionary of forecast phrases. Keys are the lowercase
        /// region names used by NEA (matching the <see cref="RegionName"/> enum);
        /// values are short descriptions such as "Thundery Showers".
        /// </summary>
        [JsonPropertyName("regions")]
        public Dictionary<string, string> Regions { get; set; } = new();
    }

    /// <summary>
    /// Root deserialisation DTO for the NEA
    /// <c>/v1/environment/4-day-weather-forecast</c> response from data.gov.sg.
    /// </summary>
    internal sealed class FourDayResponse
    {
        /// <summary>
        /// The <c>items</c> array of timestamped 4-day forecast snapshots. The
        /// Weather subgraph reads <c>items[0]</c> as the current outlook.
        /// </summary>
        [JsonPropertyName("items")]
        public List<FourDayItem>? Items { get; set; }
    }

    /// <summary>
    /// A single 4-day forecast item, exposing the per-day forecast list under its
    /// <c>forecasts</c> field.
    /// </summary>
    internal sealed class FourDayItem
    {
        /// <summary>
        /// Day-by-day forecast list (typically four entries, one per upcoming
        /// day).
        /// </summary>
        [JsonPropertyName("forecasts")]
        public List<FourDayForecast>? Forecasts { get; set; }
    }

    /// <summary>
    /// A single day's entry inside the NEA 4-day forecast payload, mirroring the
    /// upstream JSON shape used to populate <see cref="DayForecast"/>.
    /// </summary>
    internal sealed class FourDayForecast
    {
        /// <summary>
        /// ISO-style calendar date of the forecast day (Singapore local time).
        /// Parsed into <see cref="DateOnly"/> when projecting to
        /// <see cref="DayForecast.Date"/>.
        /// </summary>
        [JsonPropertyName("date")]
        public string? Date { get; set; }

        /// <summary>
        /// Short forecast description for the day (e.g. "Thundery Showers").
        /// </summary>
        [JsonPropertyName("forecast")]
        public string? Forecast { get; set; }

        /// <summary>
        /// Expected daily temperature range, in degrees Celsius (°C).
        /// </summary>
        [JsonPropertyName("temperature")]
        public RangeValue? Temperature { get; set; }

        /// <summary>
        /// Expected daily relative-humidity range, as a percentage (%).
        /// </summary>
        [JsonPropertyName("relative_humidity")]
        public RangeValue? RelativeHumidity { get; set; }

        /// <summary>
        /// Expected daily wind speed range (km/h) and predominant direction
        /// (cardinal label).
        /// </summary>
        [JsonPropertyName("wind")]
        public WindForecast? Wind { get; set; }
    }

    /// <summary>
    /// Root deserialisation DTO for the NEA real-time station endpoints on
    /// data.gov.sg (rainfall, air temperature, relative humidity, wind direction
    /// and wind speed). All five endpoints share the same response shape, so the
    /// same DTO is used for each.
    /// </summary>
    /// <remarks>
    /// The reading units differ by endpoint:
    /// <list type="bullet">
    ///   <item><description>Air temperature - °C</description></item>
    ///   <item><description>Relative humidity - %</description></item>
    ///   <item><description>Rainfall - mm</description></item>
    ///   <item><description>Wind direction - degrees from north (0-359)</description></item>
    ///   <item><description>Wind speed - knots</description></item>
    /// </list>
    /// </remarks>
    internal sealed class StationReadingResponse
    {
        /// <summary>
        /// Catalogue of the stations referenced by this response (id, name,
        /// location). Drives the station index used for nearest-station lookups.
        /// </summary>
        [JsonPropertyName("metadata")]
        public StationMetadata? Metadata { get; set; }

        /// <summary>
        /// Timestamped list of reading snapshots. The Weather subgraph reads the
        /// most recent item (<c>items[^1]</c>) to obtain the latest values.
        /// </summary>
        [JsonPropertyName("items")]
        public List<ReadingItem>? Items { get; set; }
    }

    /// <summary>
    /// Station catalogue section of an NEA real-time reading response: a list of
    /// the stations that contributed values, with id, name and WGS84 location.
    /// </summary>
    internal sealed class StationMetadata
    {
        /// <summary>The list of stations that appear in the readings payload.</summary>
        [JsonPropertyName("stations")]
        public List<StationDto>? Stations { get; set; }
    }

    /// <summary>
    /// A single station entry inside the NEA metadata block, exposing the
    /// station's identifier, human-readable name, and location.
    /// </summary>
    internal sealed class StationDto
    {
        /// <summary>
        /// The NEA station identifier (e.g. "S109"). Stable across requests.
        /// </summary>
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        /// <summary>
        /// Human-readable station name as published by NEA (typically the site,
        /// e.g. "Ang Mo Kio Avenue 5").
        /// </summary>
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        /// <summary>
        /// WGS84 latitude/longitude pair for the station.
        /// </summary>
        [JsonPropertyName("location")]
        public LocationDto? Location { get; set; }
    }

    /// <summary>
    /// WGS84 location pair used inside an NEA <see cref="StationDto"/>.
    /// </summary>
    internal sealed class LocationDto
    {
        /// <summary>The station's WGS84 latitude in decimal degrees.</summary>
        [JsonPropertyName("latitude")]
        public double? Latitude { get; set; }

        /// <summary>The station's WGS84 longitude in decimal degrees.</summary>
        [JsonPropertyName("longitude")]
        public double? Longitude { get; set; }
    }

    /// <summary>
    /// A timestamped readings snapshot in the NEA real-time response, holding
    /// one <see cref="Reading"/> per reporting station for that interval.
    /// </summary>
    internal sealed class ReadingItem
    {
        /// <summary>The per-station readings for this snapshot.</summary>
        [JsonPropertyName("readings")]
        public List<Reading>? Readings { get; set; }
    }

    /// <summary>
    /// A single value reported by one station for the current reading interval.
    /// The unit of <see cref="Value"/> depends on the endpoint that produced the
    /// response (°C, %, mm, degrees-from-north, or knots).
    /// </summary>
    internal sealed class Reading
    {
        /// <summary>
        /// The NEA station identifier this reading was produced by; joins back
        /// to <see cref="StationDto.Id"/>.
        /// </summary>
        [JsonPropertyName("station_id")]
        public string? StationId { get; set; }

        /// <summary>
        /// The numeric value reported by the station for the current reporting
        /// interval. The unit depends on the source endpoint: °C for air
        /// temperature, % for humidity, mm for rainfall, degrees from north
        /// (0-359) for wind direction, and knots for wind speed.
        /// </summary>
        [JsonPropertyName("value")]
        public double? Value { get; set; }
    }
}
