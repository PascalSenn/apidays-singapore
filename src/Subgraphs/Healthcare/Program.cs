using Healthcare.Properties;
using Healthcare.Services;
using ServiceDefaults;
using SourceSchemaDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddSingleton<HealthcareDataStore>();
builder.Services.AddHttpClient<HealthcareDataStore>();
builder.AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddHealthcareTypes();

var app = builder.Build();
app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
