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

var app = builder.Build();
app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
