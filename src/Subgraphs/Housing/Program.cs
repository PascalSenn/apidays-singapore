using ServiceDefaults;
using SourceSchemaDefaults;
using Housing.Properties;
using Housing.Services;
using Housing.Types;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient<HousingDataStore>();
builder.Services.AddSingleton<HousingDataStore>();

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddHousingTypes();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();

app.MapGet("/api/housing/resale-prices", () =>
        JsonSerializer.Deserialize<Dictionary<string, List<HousingDataStore.ResaleTransactionCacheRecord>>>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "cache", "resale-prices.json"))))
    .WithName("GetResalePrices").WithTags("Housing");

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
