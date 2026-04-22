using Parking.Properties;
using Parking.Services;
using Parking.Types;
using ServiceDefaults;
using SourceSchemaDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddMemoryCache();

builder.Services.AddHttpClient<ParkingService>(client =>
{
    client.BaseAddress = new Uri("https://api.data.gov.sg/");
});

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddParkingTypes();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();

var cacheDir = Path.Combine(AppContext.BaseDirectory, "Data", "cache");

app.MapGet("/v1/transport/carpark-availability", () =>
        JsonSerializer.Deserialize<CarparkAvailabilityResponse>(
            File.ReadAllText(Path.Combine(cacheDir, "carpark-availability.json"))))
    .WithName("GetCarparkAvailability").WithTags("Parking");

app.MapGet("/api/parking/carpark-info", () =>
        JsonSerializer.Deserialize<List<ParkingService.CarparkInfo>>(
            File.ReadAllText(Path.Combine(cacheDir, "carpark-info.json"))))
    .WithName("GetCarparkInfo").WithTags("Parking");

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
