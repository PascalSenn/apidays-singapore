var builder = DistributedApplication.CreateBuilder(args);

builder.AddGraphQLOrchestrator();

// --- Subgraphs ---
var weatherApi = builder.AddProject<Projects.Weather>("weather-api")
    .WithGraphQLSchemaEndpoint();

var airQualityApi = builder.AddProject<Projects.AirQuality>("airquality-api")
    .WithGraphQLSchemaEndpoint();

var trafficApi = builder.AddProject<Projects.Traffic>("traffic-api")
    .WithGraphQLSchemaEndpoint();

var parkingApi = builder.AddProject<Projects.Parking>("parking-api")
    .WithGraphQLSchemaEndpoint();

var dengueApi = builder.AddProject<Projects.Dengue>("dengue-api")
    .WithGraphQLSchemaEndpoint();

var foodApi = builder.AddProject<Projects.Food>("food-api")
    .WithGraphQLSchemaEndpoint();

var healthcareApi = builder.AddProject<Projects.Healthcare>("healthcare-api")
    .WithGraphQLSchemaEndpoint();

var educationApi = builder.AddProject<Projects.Education>("education-api")
    .WithGraphQLSchemaEndpoint();

var housingApi = builder.AddProject<Projects.Housing>("housing-api")
    .WithGraphQLSchemaEndpoint();

var demographicsApi = builder.AddProject<Projects.Demographics>("demographics-api")
    .WithGraphQLSchemaEndpoint();

var addressesApi = builder.AddProject<Projects.Addresses>("addresses-api")
    .WithGraphQLSchemaEndpoint();

// --- Gateway ---
builder.AddProject<Projects.Gateway>("gateway-api")
    .WithGraphQLSchemaComposition(
        settings: new GraphQLCompositionSettings
        {
            EnvironmentName = "aspire"
        })
    .WithReference(weatherApi)
    .WithReference(airQualityApi)
    .WithReference(trafficApi)
    .WithReference(parkingApi)
    .WithReference(dengueApi)
    .WithReference(foodApi)
    .WithReference(healthcareApi)
    .WithReference(educationApi)
    .WithReference(housingApi)
    .WithReference(demographicsApi)
    .WithReference(addressesApi);

// --- Standalone semantic-search exposure of GitHub's public schema ---
// Not a subgraph; not referenced by the gateway. Loads the SDL, registers a
// no-op field middleware so the schema compiles, exposes the slice endpoint.
builder.AddProject<Projects.GitHubExplore>("github-explore");

builder.Build().Run();
