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

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();

app.MapGet("/api/healthcare/clinics", () =>
        JsonSerializer.Deserialize<List<HealthcareDataStore.ClinicEntry>>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "cache", "clinics.json"))))
    .WithName("GetClinics").WithTags("Healthcare");

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
