using ServiceDefaults;
using SourceSchemaDefaults;
using Education.Properties;
using Education.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient<EducationDataStore>();
builder.Services.AddSingleton<EducationDataStore>();

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddEducationTypes();

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
