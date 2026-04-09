using ServiceDefaults;
using SourceSchemaDefaults;
using Traffic.Properties;
using Traffic.Services;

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

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
