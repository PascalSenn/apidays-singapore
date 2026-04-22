using Food.Properties;
using Food.Services;
using ServiceDefaults;
using SourceSchemaDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddSingleton<FoodDataStore>();
builder.Services.AddHttpClient<FoodDataStore>();
builder.AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddFoodTypes();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();

app.MapGet("/api/food/hawker-centres", () =>
        JsonSerializer.Deserialize<List<FoodDataStore.HawkerCentreEntry>>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "cache", "hawker-centres.json"))))
    .WithName("GetHawkerCentres").WithTags("Food");

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
