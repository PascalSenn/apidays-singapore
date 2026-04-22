using ServiceDefaults;
using SourceSchemaDefaults;
using Weather.Properties;
using Weather.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<WeatherApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.data.gov.sg");
});

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddWeatherTypes();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();

var cacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");

app.MapGet("/v1/environment/2-hour-weather-forecast", () =>
        JsonSerializer.Deserialize<WeatherApiClient.TwoHourResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "2-hour-weather-forecast.json"))))
    .WithName("Get2HourForecast").WithTags("Weather");

app.MapGet("/v1/environment/24-hour-weather-forecast", () =>
        JsonSerializer.Deserialize<WeatherApiClient.TwentyFourHourResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "24-hour-weather-forecast.json"))))
    .WithName("Get24HourForecast").WithTags("Weather");

app.MapGet("/v1/environment/4-day-weather-forecast", () =>
        JsonSerializer.Deserialize<WeatherApiClient.FourDayResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "4-day-weather-forecast.json"))))
    .WithName("Get4DayForecast").WithTags("Weather");

app.MapGet("/v1/environment/rainfall", () =>
        JsonSerializer.Deserialize<WeatherApiClient.StationReadingResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "rainfall.json"))))
    .WithName("GetRainfall").WithTags("Weather");

app.MapGet("/v1/environment/air-temperature", () =>
        JsonSerializer.Deserialize<WeatherApiClient.StationReadingResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "air-temperature.json"))))
    .WithName("GetAirTemperature").WithTags("Weather");

app.MapGet("/v1/environment/relative-humidity", () =>
        JsonSerializer.Deserialize<WeatherApiClient.StationReadingResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "relative-humidity.json"))))
    .WithName("GetRelativeHumidity").WithTags("Weather");

app.MapGet("/v1/environment/wind-direction", () =>
        JsonSerializer.Deserialize<WeatherApiClient.StationReadingResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "wind-direction.json"))))
    .WithName("GetWindDirection").WithTags("Weather");

app.MapGet("/v1/environment/wind-speed", () =>
        JsonSerializer.Deserialize<WeatherApiClient.StationReadingResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "wind-speed.json"))))
    .WithName("GetWindSpeed").WithTags("Weather");

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
