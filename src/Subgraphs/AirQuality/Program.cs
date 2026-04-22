using AirQuality.Properties;
using AirQuality.Services;
using ServiceDefaults;
using SourceSchemaDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<AirQualityApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.data.gov.sg");
});

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddAirQualityTypes();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();

var cacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");

app.MapGet("/v1/environment/pm25", () =>
        JsonSerializer.Deserialize<AirQualityApiClient.Pm25Response>(
            File.ReadAllText(Path.Combine(cacheDir, "pm25.json"))))
    .WithName("GetPm25").WithTags("AirQuality");

app.MapGet("/v1/environment/psi", () =>
        JsonSerializer.Deserialize<AirQualityApiClient.PsiResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "psi.json"))))
    .WithName("GetPsi").WithTags("AirQuality");

app.MapGet("/v1/environment/uv-index", () =>
        JsonSerializer.Deserialize<AirQualityApiClient.UvResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "uv-index.json"))))
    .WithName("GetUvIndex").WithTags("AirQuality");

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
