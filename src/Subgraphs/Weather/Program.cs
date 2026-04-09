using ServiceDefaults;
using SourceSchemaDefaults;
using Weather.Properties;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<Weather.Services.WeatherApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.data.gov.sg");
});

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddWeatherTypes();

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
