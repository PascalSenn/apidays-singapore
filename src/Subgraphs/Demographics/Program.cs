using ServiceDefaults;
using SourceSchemaDefaults;
using Demographics.Properties;
using Demographics.Services;
using Demographics.Types;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient<DemographicsDataStore>();
builder.Services.AddSingleton<DemographicsDataStore>();

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddDemographicsTypes();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();

app.MapGet("/api/demographics/population", () =>
        JsonSerializer.Deserialize<Dictionary<string, Population>>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "cache", "population.json"))))
    .WithName("GetPopulation").WithTags("Demographics");

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
