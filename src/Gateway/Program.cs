using System.Text.Json.Nodes;
using ChilliCream.Nitro.App;
using Gateway.Properties;
using ServiceDefaults;
using Yarp.ReverseProxy.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient("fusion");
builder.Services.AddCors();

builder
    .AddGraphQLGateway()
    .ModifyRequestOptions(o => o.CollectOperationPlanTelemetry = true)
    .ModifyOptions(x => x.EnableSemanticIntrospection = true)
    .ModifyRequestOptions(o => o.IncludeExceptionDetails = true)
    .AddFileSystemConfiguration("./gateway.far");

var openAiKey =
    builder.Configuration["OpenAI:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");

if (openAiKey is not null)
{
    builder
        .Services.AddGraphQLGateway()
        .AddSemanticSchemaSearch(
            openAiKey,
            _ => new HotChocolate.SemanticSearch.InMemory.InMemoryVectorStore(),
            model: "text-embedding-3-small",
            dimensions: 1536
        );

    builder
        .Services.AddGraphQLGateway()
        .AddSemanticSchemaSlice(
            openAiKey,
            _ => new HotChocolate.SemanticSearch.InMemory.InMemoryVectorStore(),
            model: "text-embedding-3-small",
            dimensions: 1536
        );
}

// --- YARP Reverse Proxy ---
builder
    .Services.AddReverseProxy()
    .LoadFromMemory(
        routes:
        [
            // AirQuality (exact paths take priority over the weather catch-all)
            Route("airquality-pm25", "airquality", "/v1/environment/pm25"),
            Route("airquality-psi", "airquality", "/v1/environment/psi"),
            Route("airquality-uv", "airquality", "/v1/environment/uv-index"),
            // Weather (catch-all for remaining /v1/environment/ paths)
            Route("weather", "weather", "/v1/environment/{**remainder}", order: 100),
            // Traffic
            Route("traffic-cameras", "traffic", "/v1/transport/traffic-images"),
            Route("traffic-taxis", "traffic", "/v1/transport/taxi-availability"),
            // Parking availability
            Route("parking-avail", "parking", "/v1/transport/carpark-availability"),
            // Dataset subgraph APIs
            Route("dengue-data", "dengue", "/api/dengue/{**remainder}"),
            Route("food-data", "food", "/api/food/{**remainder}"),
            Route("healthcare-data", "healthcare", "/api/healthcare/{**remainder}"),
            Route("education-data", "education", "/api/education/{**remainder}"),
            Route("housing-data", "housing", "/api/housing/{**remainder}"),
            Route("demographics-data", "demographics", "/api/demographics/{**remainder}"),
            Route("parking-info", "parking", "/api/parking/{**remainder}"),
        ],
        clusters:
        [
            Cluster("weather", "http://weather-api"),
            Cluster("airquality", "http://airquality-api"),
            Cluster("traffic", "http://traffic-api"),
            Cluster("parking", "http://parking-api"),
            Cluster("dengue", "http://dengue-api"),
            Cluster("food", "http://food-api"),
            Cluster("healthcare", "http://healthcare-api"),
            Cluster("education", "http://education-api"),
            Cluster("housing", "http://housing-api"),
            Cluster("demographics", "http://demographics-api"),
        ]
    )
    .AddServiceDiscoveryDestinationResolver();

var app = builder.Build();

app.UseCors(c => c.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin());
app.MapDefaultEndpoints();
app.MapGraphQL().WithOptions(x => x.Tool.ServeMode = ServeMode.Embedded);
app.MapSemanticSchemaSlice("/graphql/schema");

app.MapGet(
    "/openapi/v1.json",
    async (IHttpClientFactory clientFactory) =>
    {
        var subgraphs = new[]
        {
            "http://weather-api",
            "http://airquality-api",
            "http://traffic-api",
            "http://parking-api",
            "http://dengue-api",
            "http://food-api",
            "http://healthcare-api",
            "http://education-api",
            "http://housing-api",
            "http://demographics-api",
            "http://addresses-api",
        };

        var mergedPaths = new JsonObject();
        var mergedSchemas = new JsonObject();

        var fetchTasks = subgraphs.Select(async baseUrl =>
        {
            try
            {
                var client = clientFactory.CreateClient();
                var doc = await client.GetFromJsonAsync<JsonObject>($"{baseUrl}/openapi/v1.json");
                return doc;
            }
            catch
            {
                return null;
            }
        });

        var docs = await Task.WhenAll(fetchTasks);

        foreach (var doc in docs)
        {
            if (doc is null)
                continue;

            if (doc["paths"] is JsonObject paths)
            {
                foreach (var (path, value) in paths)
                    mergedPaths[path] = value!.DeepClone();
            }

            if (doc["components"]?["schemas"] is JsonObject schemas)
            {
                foreach (var (name, value) in schemas)
                    mergedSchemas[name] = value!.DeepClone();
            }
        }

        var merged = new JsonObject
        {
            ["openapi"] = "3.0.1",
            ["info"] = new JsonObject
            {
                ["title"] = "Singapore Data Gateway API",
                ["version"] = "1.0.0",
            },
            ["paths"] = mergedPaths,
            ["components"] = new JsonObject { ["schemas"] = mergedSchemas },
        };

        return Results.Json(merged, contentType: "application/json");
    }
);

app.MapReverseProxy();
app.RunWithGraphQLCommands(args);

// --- Helpers ---

static RouteConfig Route(string id, string clusterId, string path, int order = 0) =>
    new()
    {
        RouteId = id,
        ClusterId = clusterId,
        Order = order,
        Match = new RouteMatch { Path = path },
    };

static ClusterConfig Cluster(string id, string address) =>
    new()
    {
        ClusterId = id,
        Destinations = new Dictionary<string, DestinationConfig>
        {
            {
                "default",
                new DestinationConfig { Address = address }
            },
        },
    };
