using HotChocolate.Language;
using HotChocolate.SemanticSearch.InMemory;
using HotChocolate.Types;
using Microsoft.AspNetCore.Builder;
using ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

var schemaPath = Path.Combine(AppContext.BaseDirectory, "github.graphql");
var sdl = File.ReadAllText(schemaPath);

// Parse the SDL so we can stub out any non-built-in scalars (URI, DateTime,
// GitObjectID, …). Without an explicit type registration the schema build
// fails on these. We bind every unknown scalar to AnyType so the schema
// compiles; we never actually execute queries against it.
var document = Utf8GraphQLParser.Parse(sdl);

var builtInScalars = new HashSet<string>(StringComparer.Ordinal)
{
    "String", "Int", "Float", "Boolean", "ID",
};

var graphqlBuilder = builder.Services
    .AddGraphQLServer()
    .ModifyOptions(o =>
    {
        o.RemoveUnreachableTypes = false;
        o.RemoveUnusedTypeSystemDirectives = false;
        o.StrictValidation = false;
        o.EnableTag = false;
    });

foreach (var def in document.Definitions)
{
    if (def is ScalarTypeDefinitionNode scalar
        && !builtInScalars.Contains(scalar.Name.Value))
    {
        graphqlBuilder.AddType(new AnyType(scalar.Name.Value, scalar.Description?.Value));
    }
}

graphqlBuilder
    .AddDocumentFromString(sdl)
    // Schema-first SDL has no resolvers attached. A global field middleware
    // that short-circuits execution lets HotChocolate build the schema
    // without per-field resolvers — every field resolves to null/default.
    // We never plan to execute queries against this schema; we only expose
    // its SDL via the semantic-slice endpoint.
    .UseField(next => ctx => default);

var openAiKey =
    builder.Configuration["OpenAI:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");

if (openAiKey is not null)
{
    graphqlBuilder.AddSemanticSchemaSlice(
        openAiKey,
        _ => new InMemoryVectorStore(),
        model: "text-embedding-3-small",
        dimensions: 1536,
        configure: o =>
        {
            // GitHub's schema is ~15k chunks once the compaction element axis is
            // included; the default 60s warmup can't embed that cold against an
            // in-memory (non-persistent) store. Give it ample headroom and more
            // concurrency so the snapshot actually publishes.
            o.WarmupTimeout = TimeSpan.FromMinutes(10);
            o.MaxConcurrency = 8;
        });
}

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGraphQL();
app.MapSemanticSchemaSlice("/foo/search");

app.Run();
