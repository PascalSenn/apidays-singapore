using ServiceDefaults;
using SourceSchemaDefaults;
using Housing.Properties;
using Housing.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient<HousingDataStore>();
builder.Services.AddSingleton<HousingDataStore>();

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddHousingTypes();

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
