# Hot Chocolate Fusion Demo Repository - Complete Analysis

**Repository**: https://github.com/ChilliCream/fusion-demo
**Branch**: main
**Target Framework**: .NET 10.0 (net10.0)
**HotChocolate Version**: 16.0.0-rc.1.23
**Aspire Version**: 13.0.2

---

## 1. Solution Structure

```
Demo.slnx (solution file - XML-based .slnx format)
Directory.Build.props          # Shared build properties
Directory.Packages.props       # Central package management
global.json                    # SDK version: 10.0.100
.config/dotnet-tools.json      # CLI tools

src/
├── AppHost/                   # .NET Aspire orchestrator
├── Defaults/
│   ├── ServiceDefaults/       # Shared service configuration (OTel, health checks)
│   └── SourceSchemaDefaults/  # Shared GraphQL subgraph settings
├── Gateway/                   # Fusion gateway (composes all subgraphs)
├── LoadGenerator/             # Load testing tool
├── SourceSchemas/             # Subgraph microservices
│   ├── Accounts/
│   ├── Cart/
│   ├── Inventory/
│   ├── Order/
│   ├── Payments/
│   ├── Products/
│   ├── Reviews/
│   └── Shipping/
└── frontend/                  # React + Relay frontend
```

## 2. Key Configuration Files

### Directory.Build.props
```xml
<Project>
    <PropertyGroup>
        <Nullable>enable</Nullable>
        <LangVersion>preview</LangVersion>
        <IsPackable>false</IsPackable>
        <NoWarn>$(NoWarn);AD0001;</NoWarn>
        <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
        <UseArtifactsOutput>false</UseArtifactsOutput>
        <ArtifactsPath>$(MSBuildThisFileDirectory)artifacts</ArtifactsPath>
        <TargetFramework>net10.0</TargetFramework>
        <ImplicitUsings>enable</ImplicitUsings>
    </PropertyGroup>
    <PropertyGroup>
        <ContainerPort>8080</ContainerPort>
        <ContainerBaseImage>mcr.microsoft.com/dotnet/aspnet:10.0</ContainerBaseImage>
        <PublishProfile>DefaultContainer</PublishProfile>
    </PropertyGroup>
</Project>
```

### Directory.Packages.props (Central Package Management)

**HotChocolate packages (all 16.0.0-rc.1.23)**:
- `HotChocolate`
- `HotChocolate.AspNetCore`
- `HotChocolate.AspNetCore.Authorization`
- `HotChocolate.AspNetCore.CommandLine`
- `HotChocolate.Data.EntityFramework`
- `HotChocolate.Fusion.Adapters.Mcp`
- `HotChocolate.Fusion.Adapters.OpenApi`
- `HotChocolate.Fusion.Composition`
- `HotChocolate.Fusion.Packaging`
- `HotChocolate.Subscriptions.Postgres`
- `HotChocolate.Fusion.AspNetCore`
- `HotChocolate.Fusion.Aspire`
- `HotChocolate.Diagnostics`
- `HotChocolate.Language`
- `HotChocolate.Transport.Http`
- `HotChocolate.Execution`
- `HotChocolate.Types.Analyzers` (analyzer)

**Nitro packages (all 16.0.0-preview.23)**:
- `ChilliCream.Nitro`
- `ChilliCream.Nitro.Fusion`
- `ChilliCream.Nitro.Telemetry`

**Aspire packages (13.0.2)**:
- `Aspire.Hosting.AppHost`
- `Aspire.Hosting.Keycloak` (13.0.2-preview)
- `Aspire.Npgsql.EntityFrameworkCore.PostgreSQL`
- `Aspire.Hosting.PostgreSQL`
- `Aspire.Hosting.Redis`

**Other**:
- `Microsoft.EntityFrameworkCore.Design` 10.0.5
- `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.5
- `Microsoft.Extensions.Http.Resilience` 10.4.0
- `Microsoft.Extensions.ServiceDiscovery` 10.4.0
- `ModelContextProtocol.Core` 1.2.0
- OpenTelemetry packages (1.14.0)

### global.json
```json
{
  "sdk": {
    "version": "10.0.100",
    "rollForward": "latestFeature"
  }
}
```

### .config/dotnet-tools.json
```json
{
  "tools": {
    "aspire.cli": { "version": "9.4.2" },
    "chillicream.nitro.commandline": { "version": "16.0.0-rc.1.23" },
    "dotnet-ef": { "version": "10.0.5" }
  }
}
```

## 3. AppHost (Aspire Orchestrator)

### Demo.AppHost.csproj
```xml
<Project Sdk="Microsoft.NET.Sdk">
    <Sdk Name="Aspire.AppHost.Sdk" Version="13.0.2"/>
    <PropertyGroup>
        <OutputType>Exe</OutputType>
        <IsAspireHost>true</IsAspireHost>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="Aspire.Hosting.AppHost"/>
        <PackageReference Include="Aspire.Hosting.Keycloak"/>
        <PackageReference Include="Aspire.Hosting.PostgreSQL"/>
        <PackageReference Include="Aspire.Hosting.Redis"/>
        <PackageReference Include="HotChocolate.Fusion.Aspire" />
    </ItemGroup>
    <ItemGroup>
        <!-- ProjectReference to ALL subgraph projects + Gateway -->
    </ItemGroup>
</Project>
```

### AppHost/Program.cs
```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.AddGraphQLOrchestrator();

var postgres = builder.AddPostgres("postgres");

var keycloak = builder
    .AddKeycloak("keycloak", port: 8080)
    .WithRealmImport("./fusion-demo-realm.json");

// One database per subgraph
var accountsDb = postgres.AddDatabase("accounts-db");
var inventoryDb = postgres.AddDatabase("inventory-db");
var orderDb = postgres.AddDatabase("order-db");
var paymentsDb = postgres.AddDatabase("payments-db");
var productsDb = postgres.AddDatabase("products-db");
var reviewsDb = postgres.AddDatabase("reviews-db");
var cartDb = postgres.AddDatabase("cart-db");

// Each subgraph: AddProject -> WithReference(db) -> WithGraphQLSchemaEndpoint() -> WaitFor(postgres)
var accountsApi = builder
    .AddProject<Projects.Demo_Accounts>("accounts-api")
    .WithReference(accountsDb)
    .WithEnvironment("ConnectionStrings__accounts_db", accountsDb.Resource.ConnectionStringExpression)
    .WithGraphQLSchemaEndpoint()
    .WaitFor(postgres);

// ... same pattern for inventory, order, payments, products, reviews, cart ...

// Shipping has NO database
var shippingApi = builder
    .AddProject<Projects.Demo_Shipping>("shipping-api")
    .WithGraphQLSchemaEndpoint();

// Gateway composes all subgraphs
builder
    .AddProject<Projects.Demo_Gateway>("gateway-api")
    .WithGraphQLSchemaComposition(
        settings: new GraphQLCompositionSettings
        {
            EnableGlobalObjectIdentification = true,
            EnvironmentName = "aspire"
        })
    .WithReference(keycloak)
    .WithEnvironment("Keycloak__Authority", keycloak.GetEndpoint("http"))
    .WithReference(accountsApi)
    .WithReference(inventoryApi)
    .WithReference(orderApi)
    .WithReference(paymentsApi)
    .WithReference(productsApi)
    .WithReference(reviewsApi)
    .WithReference(shippingApi)
    .WithReference(cartApi);

builder.Build().Run();
```

**Key patterns in AppHost**:
- `AddGraphQLOrchestrator()` - enables Fusion orchestration in Aspire
- `.WithGraphQLSchemaEndpoint()` - marks a project as a Fusion subgraph (source schema)
- `.WithGraphQLSchemaComposition(...)` - marks the gateway, composes subgraphs
- `EnableGlobalObjectIdentification = true` - enables Relay node interface
- `EnvironmentName = "aspire"` - selects the environment from schema-settings.json

## 4. Gateway

### Demo.Gateway.csproj
```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
    <PropertyGroup>
        <IsAotCompatible>true</IsAotCompatible>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="HotChocolate.AspNetCore.CommandLine" />
        <PackageReference Include="HotChocolate.Fusion.Adapters.Mcp" />
        <PackageReference Include="HotChocolate.Fusion.Adapters.OpenApi" />
        <PackageReference Include="HotChocolate.Fusion.AspNetCore" />
        <PackageReference Include="HotChocolate.AspNetCore.Authorization" />
        <PackageReference Include="Microsoft.AspNetCore.Authentication.JwtBearer" />
        <PackageReference Include="Microsoft.AspNetCore.HeaderPropagation" />
        <PackageReference Include="ChilliCream.Nitro.Fusion" />
        <PackageReference Include="Swashbuckle.AspNetCore.SwaggerUI" />
    </ItemGroup>
    <ItemGroup>
        <ProjectReference Include="..\Defaults\ServiceDefaults\Demo.ServiceDefaults.csproj" />
    </ItemGroup>
</Project>
```

### Gateway/Program.cs
```csharp
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults(Env.GatewayApi, Env.Version);

builder.Services
    .AddCors()
    .AddHeaderPropagation(c =>
    {
        c.Headers.Add("GraphQL-Preflight");
        c.Headers.Add("Authorization");
    });

builder.Services
    .AddHttpClient("fusion")
    .AddHeaderPropagation();

builder.Services.AddOpenApi(o => o.AddGraphQLTransformer());

// JWT auth via Keycloak
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options => { /* keycloak config */ });

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = null; // Allow anonymous by default
});

builder
    .AddGraphQLGateway()
    .AddNitro(options =>
    {
        options.Metrics.Enabled = false;
        options.Mcp.Enabled = true;
        options.OpenApi.Enabled = true;
    })
    .ModifyRequestOptions(o => o.CollectOperationPlanTelemetry = true)
    .ModifyServerOptions(o => o.Tool.ServeMode = ServeMode.Insider)
    .AddInstrumentation()
    .AddMcp()
    .UsePersistedOperationPipeline();

var app = builder.Build();

app.UseCors(c => c.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin());
app.UseHeaderPropagation();
app.UseAuthentication();
app.UseAuthorization();
app.MapGraphQL().WithOptions(o => o.Tool.ServeMode = ServeMode.Insider);
app.MapGraphQLMcp();
app.MapOpenApiEndpoints();
app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "eShop"));

app.RunWithGraphQLCommands(args);
```

**Key gateway patterns**:
- `AddGraphQLGateway()` - registers the Fusion gateway
- `.AddNitro(...)` - adds Nitro (monitoring/telemetry platform)
- `.AddMcp()` - enables MCP (Model Context Protocol) adapter
- `MapGraphQLMcp()` - maps MCP endpoint
- `MapOpenApiEndpoints()` - maps OpenAPI adapter endpoints
- `UsePersistedOperationPipeline()` - enables persisted operations
- Named HttpClient "fusion" with header propagation for Authorization
- Gateway does NOT reference subgraph projects directly - composition happens via Aspire

### Gateway/Properties/Env.cs
```csharp
namespace Demo.Gateway.Properties;

public static class Env
{
    public const string GatewayApi = "gateway-api";
    public static string Version => typeof(Env).Assembly.GetName().Version?.ToString() ?? "0.0.0";
}
```

## 5. Shared Defaults

### SourceSchemaDefaults/Extensions.cs
```csharp
public static class Extensions
{
    public static IRequestExecutorBuilder AddDefaultSettings(
        this IRequestExecutorBuilder builder,
        bool registerNodeInterface = true)
    {
        builder.AddGlobalObjectIdentification(o =>
        {
            o.RegisterNodeInterface = registerNodeInterface;
            o.MarkNodeFieldAsLookup = true;
        });
        builder.AddInstrumentation();
        builder.AddMutationConventions();
        builder.AddPagingArguments();
        builder.AddQueryContext();
        builder.ModifyCostOptions(x => x.EnforceCostLimits = false);

        if (!Production.Equals(environmentName, StringComparison.OrdinalIgnoreCase))
        {
            builder.ExportSchemaOnStartup();
        }

        return builder;
    }
}
```

**Key**: `ExportSchemaOnStartup()` is critical - it exports the subgraph schema for composition by the gateway.

### SourceSchemaDefaults/Demo.SourceSchemaDefaults.csproj
```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <IsAspireSharedProject>true</IsAspireSharedProject>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="HotChocolate.Diagnostics"/>
        <PackageReference Include="HotChocolate.Data.EntityFramework"/>
        <PackageReference Include="HotChocolate.AspNetCore.Authorization"/>
        <PackageReference Include="Microsoft.AspNetCore.Authentication.JwtBearer"/>
    </ItemGroup>
</Project>
```

### ServiceDefaults/Extensions.cs
Provides `AddServiceDefaults(name, version)` extension that configures:
- HttpContextAccessor
- OpenTelemetry (tracing, metrics, logging) with Nitro exporter
- Health checks (/health, /alive)
- Service discovery
- HTTP client resilience handlers

## 6. Subgraph Pattern (Source Schemas)

### Standard Subgraph Program.cs Template
Every subgraph follows this pattern:
```csharp
var builder = WebApplication.CreateBuilder(args);

// 1. Add service defaults + database context
builder
    .AddServiceDefaults(Env.XxxApi, Env.Version)
    .AddNpgsqlDbContext<XxxContext>(Env.XxxDb);

// 2. CORS
builder.Services.AddCors();

// 3. JWT Authentication via Keycloak
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        var keycloakUrl = builder.Configuration["Keycloak:Authority"] ?? "http://localhost:8080";
        options.Authority = $"{keycloakUrl}/realms/fusion-demo";
        options.Audience = "graphql-api";
        options.RequireHttpsMetadata = false;
        options.TokenValidationParameters = new()
        {
            ValidateAudience = false,
            ValidateIssuer = true,
            ValidateLifetime = true
        };
    });

builder.Services.AddAuthorization();

// 4. Add GraphQL with named schema matching the Aspire resource name
builder
    .AddGraphQL(Env.XxxApi)        // <-- Named schema!
    .AddNitro()
    .AddAuthorization()
    .AddDefaultSettings()           // From SourceSchemaDefaults
    .AddXxxTypes();                 // Source-generated type registration

var app = builder.Build();

// 5. Seed data (skip if running schema export commands)
if (!args.IsGraphQLCommand())
{
    await XxxContext.SeedDataAsync(app.Services);
}

// 6. Middleware + endpoints
app.UseCors(c => c.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin());
app.UseAuthentication();
app.UseAuthorization();
app.MapGraphQL();

// 7. Support CLI commands (schema export, etc.)
app.RunWithGraphQLCommands(args);
```

### Standard Subgraph .csproj Template
```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
    <ItemGroup>
        <PackageReference Include="HotChocolate.AspNetCore" />
        <PackageReference Include="HotChocolate.AspNetCore.CommandLine" />
        <PackageReference Include="HotChocolate.Data.EntityFramework" />
        <PackageReference Include="Aspire.Npgsql.EntityFrameworkCore.PostgreSQL" />
        <PackageReference Include="HotChocolate.Types.Analyzers" />
        <PackageReference Include="ChilliCream.Nitro" />
    </ItemGroup>
    <ItemGroup>
        <ProjectReference Include="..\..\Defaults\ServiceDefaults\Demo.ServiceDefaults.csproj" />
        <ProjectReference Include="..\..\Defaults\SourceSchemaDefaults\Demo.SourceSchemaDefaults.csproj" />
    </ItemGroup>
</Project>
```

### Properties/Env.cs Pattern
```csharp
namespace Demo.Xxx.Properties;

public static class Env
{
    public const string XxxApi = "xxx-api";       // Matches Aspire resource name
    public const string XxxDb = "xxx_db";         // Database connection string key
    public static string Version => typeof(Env).Assembly.GetName().Version?.ToString() ?? "0.0.0";
}
```

### Properties/ModuleInfo.cs Pattern
```csharp
[assembly: Module("XxxTypes")]
```
This triggers the HotChocolate.Types.Analyzers source generator to produce the `AddXxxTypes()` extension method.

### schema-settings.json Pattern
```json
{
  "name": "products-api",
  "transports": {
    "http": {
      "clientName": "fusion",
      "url": "{{API_URL}}"
    }
  },
  "extensions": {
    "nitro": {
      "apiId": "..."
    }
  },
  "environments": {
    "aspire": {
      "API_URL": "http://localhost:5110/graphql"
    },
    "dev": {
      "API_URL": "https://ccc-eu1-demo-ca-products.azurewebsites.net/graphql"
    }
  }
}
```
**Key**: `clientName: "fusion"` matches the named HttpClient in the gateway.

## 7. Entity Patterns and Federation

### Pattern A: Entity Owner (defines the entity with all fields)

**Products subgraph** owns the `Product` entity:

```csharp
// Data/Product.cs - EF Core entity
public class Product
{
    [Key] public int Id { get; set; }
    [Required] [MaxLength(128)] public string? Name { get; set; }
    [Required] public double Price { get; set; }
    [Required] public int Weight { get; set; }
    [Required] public double Length { get; set; }
    [Required] public double Width { get; set; }
    [Required] public double Height { get; set; }
    public string? PictureFileName { get; set; }
}

// Types/ProductNode.cs - GraphQL type
[ObjectType<Product>]
public static partial class ProductNode
{
    static partial void Configure(IObjectTypeDescriptor<Product> descriptor)
        => descriptor
            .Ignore(t => t.Length)
            .Ignore(t => t.Height)
            .Ignore(t => t.Width);

    public static ProductDimension GetDimension(
        [Parent(requires: "{ Length Width Height }")]
        Product product)
        => new(product.Length, product.Width, product.Height);

    public static Uri? GetPictureUrl(
        [Parent] Product product,
        IHttpContextAccessor httpContextAccessor) { /* ... */ }
}

// Types/ProductQueries.cs - Lookup resolver (THE KEY PATTERN)
[QueryType]
public static partial class ProductQueries
{
    [NodeResolver, Lookup]          // <-- Both attributes!
    public static async Task<Product?> GetProductByIdAsync(
        int id,
        IProductByIdDataLoader productById,
        CancellationToken cancellationToken)
        => await productById.LoadAsync(id, cancellationToken);

    [UsePaging]
    public static async Task<Connection<Product>> GetProducts(...) { /* ... */ }
}
```

**Accounts subgraph** owns the `User` entity:
```csharp
// Data/User.cs
public class User
{
    [Key] public int Id { get; set; }
    [Required] [MaxLength(128)] public string? Name { get; set; }
    [Required] public DateTime? Birthdate { get; set; }
    [Required] [MaxLength(32)] public string? Username { get; set; }
}

// Types/UserNode.cs
[ObjectType<User>]
public static partial class UserNode
{
    [Shareable]
    public static string GetName([Parent] User user) => user.Name!;
}

// Types/UserQueries.cs
[QueryType]
public static partial class UserQueries
{
    [Lookup, NodeResolver]
    public static async Task<User?> GetUserById(int id, ...) => ...;

    [Lookup]
    public static async Task<User?> GetUserByUsername(string username, ...) => ...;

    [UsePaging]
    public static async Task<Connection<User>> GetUsers(...) => ...;
}
```

### Pattern B: Entity Reference with Extensions (extends entity from another subgraph)

**Reviews subgraph** references Product and extends it with reviews:
```csharp
// Types/Product.cs - Entity REFERENCE (record, not class)
public sealed record Product([property: ID<Product>] int Id)
{
    [UsePaging(ConnectionName = "ProductReviews")]
    public async Task<Connection<Review>> GetReviewsAsync(
        PagingArguments pagingArgs,
        QueryContext<Review> context,
        IReviewsByProductIdDataLoader reviewByProductId,
        CancellationToken cancellationToken = default)
        => await reviewByProductId
            .With(pagingArgs, context)
            .LoadAsync(Id, cancellationToken)
            .ToConnectionAsync();
}

// Types/ProductQueries.cs - Internal lookup (for entity resolution)
[QueryType]
public static partial class ProductQueries
{
    [Lookup, Internal]              // <-- Internal! Not exposed in public API
    public static Product GetProductById([ID<Product>] int id)
        => new(id);
}
```

**Inventory subgraph** references Product and extends it:
```csharp
// Types/Product.cs
public sealed class Product(int id, InventoryItem? item = null)
{
    [ID<Product>] public int Id { get; } = id;

    public async Task<InventoryItem?> GetItemAsync(...) { /* ... */ }
    public async Task<int> GetQuantityAsync(...) { /* ... */ }
}

// Types/Query.cs
[QueryType]
public static partial class Query
{
    [Lookup, Internal]
    public static Product? GetProductById([ID<Product>] int id)
        => new(id);
}
```

**Shipping subgraph** references Product with `[EntityKey]` and `[Require]`:
```csharp
// Types/Product.cs
[EntityKey("id")]
public sealed record Product([property: ID<Product>] int Id)
{
    public int GetDeliveryEstimate(
        string zip,
        [Require("""
            {
              weight,
              length: dimension.length
              width: dimension.width
              height: dimension.height
            }
            """)]
        ProductDimensionInput dimension)
    {
        // Business logic using required fields from other subgraphs
    }
}

// Types/Query.cs
[QueryType]
public static partial class Query
{
    [Lookup, Internal]
    public static Product? GetProductById([ID<Product>] int id)
        => new(id);
}
```

**Cart subgraph** references Product (minimal):
```csharp
public record Product([property: ID<Product>] int Id);
```

**Order subgraph** references Product (minimal, with EntityKey):
```csharp
[EntityKey("id")]
public record Product([property: ID<Product>] int Id);
```

### Pattern C: Cross-subgraph Navigation via ObjectType

**ReviewNode** navigates to Product and User:
```csharp
[ObjectType<Review>]
internal static partial class ReviewNode
{
    [BindMember(nameof(Review.ProductId))]
    public static Product GetProduct(
        [Parent(requires: nameof(Review.ProductId))] Review review)
        => new(review.ProductId);

    [BindMember(nameof(Review.AuthorId))]
    public static async Task<User?> GetAuthorAsync(
        [Parent(requires: nameof(Review.AuthorId))] Review review,
        IUserByIdDataLoader userById,
        CancellationToken cancellationToken)
        => await userById.LoadAsync(review.AuthorId, cancellationToken);
}
```

**InventoryItemNode** navigates to Product:
```csharp
[ObjectType<InventoryItem>]
public static partial class InventoryItemNode
{
    [BindMember(nameof(InventoryItem.ProductId))]
    public static Product GetProduct([Parent] InventoryItem item)
        => new(item.ProductId, item);
}
```

**OrderNode** navigates to User:
```csharp
[ObjectType<Data.Order>]
public static partial class OrderNode
{
    [BindMember(nameof(Data.Order.UserId))]
    public static User GetUser([Parent] Data.Order order)
        => new(order.UserId);
}
```

**CartItemNode** navigates to Product:
```csharp
[ObjectType<Data.CartItem>]
public static partial class CartItemNode
{
    [BindMember(nameof(Data.CartItem.ProductId))]
    public static Product GetProduct([Parent] Data.CartItem cartItem)
        => new Product(cartItem.ProductId);
}
```

### Pattern D: Shared/Shareable fields

**User.Name** is `[Shareable]` in both Accounts and Reviews:
```csharp
// Accounts/UserNode.cs
[Shareable]
public static string GetName([Parent] User user) => user.Name!;

// Reviews/UserNode.cs
[Shareable]
public static string GetName([Parent] User user) => user.Name!;
```

## 8. Key Fusion Attributes Reference

| Attribute | Purpose | Usage |
|-----------|---------|-------|
| `[Lookup]` | Marks a resolver as an entity lookup (federation resolver) | On query methods that resolve entities by key |
| `[NodeResolver]` | Marks as Relay node resolver | On primary entity lookup in owning subgraph |
| `[Internal]` | Hides the resolver from public schema | On lookup resolvers in non-owning subgraphs |
| `[EntityKey("id")]` | Declares entity key field(s) | On entity reference records |
| `[ID<T>]` | Marks a field as a global ID for type T | On ID properties/parameters |
| `[Shareable]` | Allows field to be resolved by multiple subgraphs | On shared fields like User.Name |
| `[Require(...)]` | Declares required fields from other subgraphs | On parameters needing cross-subgraph data |
| `[Parent(requires: "...")]` | Specifies required parent fields | On parent parameters needing specific fields |
| `[BindMember(nameof(...))]` | Replaces a foreign key field with a navigation type | On resolver methods in ObjectType |
| `[ObjectType<T>]` | Declares a GraphQL object type for entity T | On static partial node classes |
| `[QueryType]` | Declares a query type extension | On static partial query classes |
| `[MutationType]` | Declares a mutation type extension | On static partial mutation classes |
| `[SubscriptionType]` | Declares a subscription type extension | On static partial subscription classes |
| `[DataLoader]` | Source-generates a DataLoader | On static data loader methods |
| `[UsePaging]` | Adds cursor-based pagination | On collection resolvers |
| `[Tag("...")]` | Adds metadata tag for filtering/organization | On fields/types |
| `[assembly: Module("...")]` | Registers a source-generated module | In ModuleInfo.cs |

## 9. DataLoader Pattern

```csharp
// Data/ProductDataLoader.cs
internal static class ProductDataLoader
{
    [DataLoader]
    internal static async Task<Dictionary<int, Product>> GetProductByIdAsync(
        IReadOnlyList<int> ids,
        ProductContext context,
        CancellationToken cancellationToken)
        => await context.Products
            .Where(t => ids.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, cancellationToken);
}
```

The `[DataLoader]` attribute triggers source generation of `IProductByIdDataLoader` interface.

## 10. Entity Resolution Flow

1. **Owning subgraph** defines the entity (e.g., Product in Products subgraph) with `[Lookup, NodeResolver]`
2. **Referencing subgraphs** create lightweight records/classes with `[ID<Product>] int Id` and optional extensions
3. **Referencing subgraphs** provide `[Lookup, Internal]` resolvers to construct entity references
4. **ObjectType nodes** use `[BindMember]` to replace FK fields with entity references
5. **Gateway** uses composition to route entity lookups to the correct subgraph

## 11. Subgraph Summary Table

| Subgraph | Owns | References | Database | Node Interface |
|----------|------|------------|----------|----------------|
| Accounts | User | - | PostgreSQL | Yes |
| Products | Product | - | PostgreSQL | Yes |
| Reviews | Review | Product, User | PostgreSQL | Yes |
| Inventory | InventoryItem | Product | PostgreSQL | Yes |
| Shipping | - | Product | None | No |
| Cart | Cart, CartItem | Product | PostgreSQL | No |
| Order | Order, OrderItem | Product, User | PostgreSQL | Yes |
| Payments | Payment | Order | PostgreSQL | Yes |

## 12. Key Differences Between Entity Owner vs Reference

**Owner (e.g., Products/Product)**:
- Full EF Core entity class with all properties
- DataLoader for batch loading
- `[NodeResolver, Lookup]` on query resolver
- Full `[ObjectType<T>]` node with field resolvers

**Reference (e.g., Reviews/Product)**:
- Lightweight `record` with just the ID
- May add extension fields (e.g., `GetReviewsAsync`)
- `[Lookup, Internal]` on query resolver
- Uses `[ID<Product>]` attribute on ID property

## 13. MCP and OpenAPI Adapters (Gateway)

The gateway exposes GraphQL operations as:
- **MCP tools** via `HotChocolate.Fusion.Adapters.Mcp` (`.graphql` files in `Mcp/Tools/`)
- **OpenAPI endpoints** via `HotChocolate.Fusion.Adapters.OpenApi` (`.graphql` files in `OpenApi/`)

Each tool/endpoint has a `.graphql` file containing the operation, plus optional `.json` settings and `.html` templates.

## 14. Authentication Pattern

All services use Keycloak with JWT Bearer authentication:
- Authority: `{keycloakUrl}/realms/fusion-demo`
- Audience: `graphql-api`
- ValidateAudience: false (Keycloak quirk)
- ValidateIssuer: true
- ValidateLifetime: true
- RequireHttpsMetadata: false (dev only)
- Authorization header propagated from gateway to subgraphs via HeaderPropagation

## 15. Build & Run

```bash
# Restore tools
dotnet tool restore

# Run with Aspire (starts everything)
dotnet run --project src/AppHost

# Or run individual subgraph
dotnet run --project src/SourceSchemas/Products

# Export schema (for manual composition)
dotnet run --project src/SourceSchemas/Products -- schema export
```
