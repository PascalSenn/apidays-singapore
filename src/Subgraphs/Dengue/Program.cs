using Dengue.Properties;
using Dengue.Services;
using ServiceDefaults;
using SourceSchemaDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddSingleton<DengueDataStore>();
builder.Services.AddHttpClient<DengueDataStore>();
builder.AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddDengueTypes();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();

app.MapGet("/api/dengue/clusters", () =>
        JsonSerializer.Deserialize<List<DengueDataStore.DengueClusterEntry>>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "cache", "dengue-clusters.json"))))
    .WithName("GetDengueClusters").WithTags("Dengue");

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
