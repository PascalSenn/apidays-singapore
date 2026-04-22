using ServiceDefaults;
using SourceSchemaDefaults;
using Traffic.Properties;
using Traffic.Services;
using Traffic.Types;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddMemoryCache();

builder.Services.AddHttpClient<TrafficApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.data.gov.sg/");
});

builder.Services.AddHttpClient<TaxiApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.data.gov.sg/");
});

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddTrafficTypes();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();

var cacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");

app.MapGet("/v1/transport/traffic-images", () =>
        JsonSerializer.Deserialize<TrafficImagesResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "traffic-images.json"))))
    .WithName("GetTrafficImages").WithTags("Traffic");

app.MapGet("/v1/transport/taxi-availability", () =>
        JsonSerializer.Deserialize<TaxiAvailabilityResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "taxi-availability.json"))))
    .WithName("GetTaxiAvailability").WithTags("Traffic");

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
