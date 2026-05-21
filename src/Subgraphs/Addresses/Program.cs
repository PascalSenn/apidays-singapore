using Addresses.Properties;
using Addresses.Services;
using ServiceDefaults;
using SourceSchemaDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddSingleton<AddressResolver>();

builder
    .AddGraphQL(Env.ServiceName)
    .AddDefaultSettings()
    .AddAddressesTypes();

builder.Services.AddOpenApi();

var app = builder.Build();

app.MapOpenApi();
app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapGraphQLSchema();
app.RunWithGraphQLCommands(args);
