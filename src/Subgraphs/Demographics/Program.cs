using ServiceDefaults;
using SourceSchemaDefaults;
using Demographics.Properties;
using Demographics.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient<DemographicsDataStore>();
builder.Services.AddSingleton<DemographicsDataStore>();

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddDemographicsTypes();

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
