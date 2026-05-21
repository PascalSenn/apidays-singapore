using ServiceDefaults;
using SourceSchemaDefaults;
using Education.Properties;
using Education.Services;
using Education.Types;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient<EducationDataStore>();
builder.Services.AddSingleton<EducationDataStore>();

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddEducationTypes();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();

app.MapGet("/api/education/schools", () =>
        JsonSerializer.Deserialize<Dictionary<string, List<EducationDataStore.SchoolCacheRecord>>>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "cache", "schools.json"))))
    .WithName("GetSchools").WithTags("Education");

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
