using AirQuality.Properties;
using ServiceDefaults;
using SourceSchemaDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<AirQuality.Services.AirQualityApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.data.gov.sg");
});

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddAirQualityTypes();

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
