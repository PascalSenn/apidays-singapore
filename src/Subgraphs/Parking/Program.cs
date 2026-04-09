using Parking.Properties;
using Parking.Services;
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

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
