# Hot Chocolate Fusion v16 - Complete Documentation Research

> Source: https://next.chillicream.com/docs/fusion/v16/
> Fetched: 2026-04-05

---

## Table of Contents

1. [Overview](#overview)
2. [Getting Started](#getting-started)
3. [Adding a Subgraph](#adding-a-subgraph)
4. [Entities and Lookups](#entities-and-lookups)
5. [Data Requirements and Mapping](#data-requirements-and-mapping)
6. [Field Ownership and Sharing](#field-ownership-and-sharing)
7. [Schema Exposure and Evolution](#schema-exposure-and-evolution)
8. [Composition](#composition)
9. [Authentication and Authorization](#authentication-and-authorization)
10. [Cache Control](#cache-control)
11. [Performance Tuning](#performance-tuning)
12. [.NET Aspire Integration](#net-aspire-integration)
13. [CLI Reference](#cli-reference)
14. [Directives Reference](#directives-reference)
15. [Migration from Apollo Federation](#migration-from-apollo-federation)

---

## Overview

**Fusion** is ChilliCream's API gateway implementing the GraphQL Composite Schemas specification. It enables splitting one GraphQL API across multiple upstream services (subgraphs) while maintaining a unified client interface.

### Architecture Components

1. **Subgraphs**: Upstream services exposing GraphQL, OpenAPI-based REST, or gRPC interfaces
2. **Source Schema**: Contract documents (GraphQL schema, OpenAPI, or protobuf definitions)
3. **Composition**: Offline validation producing a Fusion archive (.far) file
4. **Gateway**: Public endpoint receiving client queries and orchestrating cross-service execution

### Key Terminology

| Term | Definition |
|------|-----------|
| Subgraph | Upstream service behind the gateway |
| Entity | Type with stable key referenceable across subgraphs |
| Lookup | Query field with @lookup directive resolving entities |
| Composite Schema | Unified client-facing GraphQL schema |

### When to Use Fusion

**Recommended scenarios:**
- Multiple teams shipping independently
- Services requiring different scaling profiles
- Clear domain boundaries in your data
- Build-time validation of distributed contracts needed

**Not recommended for:**
- Single team, single service deployments
- Early-stage APIs with modest traffic
- Deeply intertwined types without clear boundaries
- Teams new to GraphQL fundamentals

### Incremental Migration Path

Start with one upstream service pointing to existing Hot Chocolate servers. Add services incrementally without rewriting the original monolith. Clients maintain single endpoint access throughout transition.

---

## Getting Started

This tutorial builds a distributed GraphQL API using Hot Chocolate Fusion, composing independent subgraphs (Products and Reviews) into one unified gateway API.

### Key Mental Models

- **Subgraphs Don't Call Each Other**: Subgraphs declare entity references and trust the gateway to coordinate resolution through lookups, avoiding direct service-to-service coupling.
- **One Schema, Many Contributors**: All subgraphs contribute to a single composite schema. The `Product` type receives `name` and `price` from Products and `reviews` from Reviews, appearing unified to clients.

### Prerequisites

- **.NET 10 SDK** or later
- **Nitro CLI**: `dotnet tool install -g ChilliCream.Nitro.CommandLine --version "16.0.0-p.11.36"`
- **Hot Chocolate Templates**: `dotnet new install ChilliCream.HotChocolate.Templates@"16.0.0-p.11.36"`

### Products Subgraph Setup

#### Project Creation
```bash
mkdir fusion-getting-started
cd fusion-getting-started
dotnet new graphql -n Products
```

#### Port Configuration
Edit `Products/Properties/launchSettings.json`:
```json
"launchUrl": "http://localhost:5001/graphql",
"applicationUrl": "http://localhost:5001"
```

#### Product.cs
```csharp
namespace Products;

public class Product
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public double Price { get; set; }
}
```

#### ProductRepository.cs
```csharp
namespace Products;

public static class ProductRepository
{
    private static readonly List<Product> Products =
    [
        new Product { Id = 1, Name = "Table", Price = 899.99 },
        new Product { Id = 2, Name = "Couch", Price = 1299.50 },
        new Product { Id = 3, Name = "Chair", Price = 54.00 },
    ];

    public static Product? GetById(int id)
        => Products.FirstOrDefault(p => p.Id == id);

    public static List<Product> GetAll()
        => Products;
}
```

#### ProductQueries.cs
```csharp
namespace Products;

[QueryType]
public static partial class ProductQueries
{
    [Lookup]
    public static Product? GetProductById(int id)
        => ProductRepository.GetById(id);

    public static List<Product> GetProducts()
        => ProductRepository.GetAll();
}
```

**Key Attributes**:
- `[QueryType]`: Registers class as Query contributor
- `[Lookup]`: Marks resolver for cross-subgraph entity resolution; must return nullable type

#### Program.cs
```csharp
var builder = WebApplication.CreateBuilder(args);

builder
    .AddGraphQL("Products")
    .AddTypes();

var app = builder.Build();

app.MapGraphQL();
app.RunWithGraphQLCommands(args);
```

#### Export Products Schema
```bash
dotnet run --project ./Products -- schema export
```

Creates `Products/schema.graphqls` and `Products/schema-settings.json`.

#### Update Products/schema-settings.json
```json
{
  "name": "Products",
  "transports": {
    "http": {
      "url": "http://localhost:5001/graphql"
    }
  }
}
```

### Reviews Subgraph Setup

#### Project Creation
```bash
dotnet new graphql -n Reviews
```

#### Port Configuration
Edit `Reviews/Properties/launchSettings.json`:
```json
"launchUrl": "http://localhost:5002/graphql",
"applicationUrl": "http://localhost:5002"
```

#### Review.cs
```csharp
namespace Reviews;

public class Review
{
    public int Id { get; set; }
    public required string Body { get; set; }
    public int Stars { get; set; }
    public int ProductId { get; set; }
}
```

#### ReviewRepository.cs
```csharp
namespace Reviews;

public static class ReviewRepository
{
    private static readonly List<Review> Reviews =
    [
        new Review { Id = 1, Body = "Sturdy and well-built.", Stars = 5, ProductId = 1 },
        new Review { Id = 2, Body = "A bit wobbly.", Stars = 3, ProductId = 1 },
        new Review { Id = 3, Body = "Very comfortable!", Stars = 5, ProductId = 2 },
        new Review { Id = 4, Body = "Good value for the price.", Stars = 4, ProductId = 3 },
    ];

    public static Review? GetById(int id)
        => Reviews.FirstOrDefault(r => r.Id == id);

    public static List<Review> GetByProductId(int productId)
        => Reviews.Where(r => r.ProductId == productId).ToList();

    public static List<Review> GetAll()
        => Reviews;
}
```

#### Product.cs (Entity Stub in Reviews subgraph)
```csharp
namespace Reviews;

public sealed record Product(int Id)
{
    public List<Review> GetReviews()
        => ReviewRepository.GetByProductId(Id);
}
```

This declares Product knowledge without duplicating other fields. The Reviews subgraph only contributes the `reviews` field.

#### ReviewQueries.cs
```csharp
namespace Reviews;

[QueryType]
public static partial class ReviewQueries
{
    [Lookup]
    public static Review? GetReviewById(int id)
        => ReviewRepository.GetById(id);

    public static List<Review> GetReviews()
        => ReviewRepository.GetAll();
}
```

#### ProductQueries.cs (Internal Lookup)
```csharp
namespace Reviews;

[QueryType]
public static partial class ProductQueries
{
    [Lookup, Internal]
    public static Product? GetProductById(int id)
        => new(id);
}
```

**Key Attributes**:
- `[Internal]`: Hides from composite schema; gateway-only access for entity resolution

#### ReviewNode.cs (Type Extension)
```csharp
using HotChocolate.Types;

namespace Reviews;

[ObjectType<Review>]
public static partial class ReviewNode
{
    [BindMember(nameof(Review.ProductId))]
    public static Product GetProduct([Parent] Review review)
        => new(review.ProductId);
}
```

Replaces raw `ProductId` integer with resolved `Product` object in the schema.

#### Program.cs
```csharp
var builder = WebApplication.CreateBuilder(args);

builder
    .AddGraphQL("Reviews")
    .AddTypes();

var app = builder.Build();

app.MapGraphQL();
app.RunWithGraphQLCommands(args);
```

#### Export Reviews Schema
```bash
dotnet run --project ./Reviews -- schema export
```

#### Update Reviews/schema-settings.json
```json
{
  "name": "Reviews",
  "transports": {
    "http": {
      "url": "http://localhost:5002/graphql"
    }
  }
}
```

### Schema Composition

```bash
mkdir Gateway
nitro fusion compose -f Products/schema.graphqls -f Reviews/schema.graphqls -a Gateway/gateway.far
```

Merges source schemas and produces `gateway.far` containing composite schema and routing metadata.

### Gateway Setup

#### Project Creation
```bash
cd Gateway
dotnet new graphql-gateway
cd ..
```

#### Gateway.csproj
```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="HotChocolate.Fusion.AspNetCore" Version="16.0.0-p.11.36" />
  </ItemGroup>
</Project>
```

#### Port Configuration
Edit `Gateway/Properties/launchSettings.json`:
```json
"launchUrl": "http://localhost:5000/graphql",
"applicationUrl": "http://localhost:5000"
```

#### Gateway/Program.cs
```csharp
var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddHttpClient("fusion");

builder
    .AddGraphQLGateway()
    .AddFileSystemConfiguration("./gateway.far")
    .ModifyRequestOptions(o => o.CollectOperationPlanTelemetry = true);

var app = builder.Build();

app.MapGraphQL();

app.Run();
```

**Configuration**:
- `AddHttpClient("fusion")`: Named HTTP client for subgraph requests
- `AddGraphQLGateway()`: Registers gateway services
- `AddFileSystemConfiguration()`: Loads `.far` configuration
- `CollectOperationPlanTelemetry`: Enables plan visibility in Nitro

### Running the Complete Stack

**Terminal 1 - Products (port 5001)**:
```bash
cd fusion-getting-started/Products
dotnet run
```

**Terminal 2 - Reviews (port 5002)**:
```bash
cd fusion-getting-started/Reviews
dotnet run
```

**Terminal 3 - Gateway (port 5000)**:
```bash
cd fusion-getting-started/Gateway
dotnet run
```

### Query Examples

#### Cross-Subgraph Query
```graphql
query {
  products {
    id
    name
    price
    reviews {
      body
      stars
    }
  }
}
```

#### Reverse Direction
```graphql
query {
  reviews {
    body
    stars
    product {
      name
      price
    }
  }
}
```

#### Single Entity Lookup
```graphql
query {
  productById(id: 1) {
    name
    price
    reviews {
      body
      stars
    }
  }
}
```

### Project Structure
```
fusion-getting-started/
├── Products/
│   ├── Product.cs
│   ├── ProductQueries.cs
│   ├── ProductRepository.cs
│   ├── Program.cs
│   ├── Products.csproj
│   ├── schema.graphqls
│   └── schema-settings.json
├── Reviews/
│   ├── Review.cs
│   ├── ReviewRepository.cs
│   ├── ReviewQueries.cs
│   ├── ProductQueries.cs
│   ├── Product.cs
│   ├── ReviewNode.cs
│   ├── Program.cs
│   ├── Reviews.csproj
│   ├── schema.graphqls
│   └── schema-settings.json
└── Gateway/
    ├── Program.cs
    ├── Gateway.csproj
    ├── Properties/
    │   └── launchSettings.json
    └── gateway.far
```

---

## Adding a Subgraph

This guide walks through adding a new Shipping subgraph to an existing Fusion project.

### Project Structure Per Subgraph
```
src/
  Shipping/
    Types/
      Product.cs          # Entity stub
      ShipmentNode.cs     # Type extension
      ShippingQueries.cs  # Query resolvers
    Shipment.cs           # Domain type
    ShipmentRepository.cs # In-memory data
    Program.cs            # Server configuration
    Shipping.csproj       # Project file
    schema-settings.json  # Fusion settings (auto-generated)
    schema.graphqls       # Exported schema (generated)
```

### Creating the Subgraph

#### Generate Project
```bash
dotnet new graphql -n Shipping
```
Delete template files (`Author.cs`, `Book.cs`, `Query.cs`) from the `Types` folder.

#### Project File
```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>

  <ItemGroup Condition="'$(ImplicitUsings)' == 'enable'">
    <Using Include="Shipping" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="HotChocolate.AspNetCore"
      Version="16.0.0-p.11.36" />
    <PackageReference Include="HotChocolate.AspNetCore.CommandLine"
      Version="16.0.0-p.11.36" />
    <PackageReference Include="HotChocolate.Types.Analyzers"
      Version="16.0.0-p.11.36">
      <IncludeAssets>runtime; build; native; contentfiles;
        analyzers; buildtransitive</IncludeAssets>
      <PrivateAssets>all</PrivateAssets>
    </PackageReference>
  </ItemGroup>
</Project>
```

#### Domain Type (Shipment.cs)
```csharp
namespace Shipping;

public class Shipment
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public required string TrackingNumber { get; set; }
    public required string Status { get; set; }
}
```

#### Entity Stub (Types/Product.cs)
```csharp
namespace Shipping;

public sealed record Product(int Id)
{
    public List<Shipment> GetShipments()
        => ShipmentRepository.GetByProductId(Id);
}
```

#### Repository (ShipmentRepository.cs)
```csharp
namespace Shipping;

public static class ShipmentRepository
{
    private static readonly List<Shipment> Shipments =
    [
        new Shipment { Id = 1, ProductId = 1,
          TrackingNumber = "SH-001", Status = "Delivered" },
        new Shipment { Id = 2, ProductId = 1,
          TrackingNumber = "SH-002", Status = "In Transit" },
        new Shipment { Id = 3, ProductId = 2,
          TrackingNumber = "SH-003", Status = "Shipped" },
    ];

    public static Shipment? GetById(int id)
        => Shipments.FirstOrDefault(s => s.Id == id);

    public static List<Shipment> GetByProductId(int productId)
        => Shipments.Where(s => s.ProductId == productId).ToList();
}
```

#### Query Resolvers (Types/ShippingQueries.cs)
```csharp
namespace Shipping;

[QueryType]
public static partial class ShippingQueries
{
    [Lookup]
    public static Shipment? GetShipmentById(int id)
        => ShipmentRepository.GetById(id);

    [Internal, Lookup]
    public static Product? GetProductById(int id)
        => new(id);
}
```

#### Type Extension (Types/ShipmentNode.cs)
```csharp
using HotChocolate.Types;

namespace Shipping;

[ObjectType<Shipment>]
public static partial class ShipmentNode
{
    [BindMember(nameof(Shipment.ProductId))]
    public static Product GetProduct([Parent] Shipment shipment)
        => new(shipment.ProductId);
}
```

#### Server Configuration (Program.cs)
```csharp
var builder = WebApplication.CreateBuilder(args);

builder
    .AddGraphQL("Shipping")
    .AddTypes();

var app = builder.Build();

app.MapGraphQL();
app.RunWithGraphQLCommands(args);
```

#### Schema Export and Settings
```bash
dotnet run --project ./Shipping -- schema export
```

Update `schema-settings.json`:
```json
{
  "name": "Shipping",
  "transports": {
    "http": {
      "url": "http://localhost:5003/graphql"
    }
  }
}
```

### Composition with New Subgraph

#### Full Composition
```bash
nitro fusion compose \
  -s Products/schema.graphqls \
  -s Reviews/schema.graphqls \
  -s Shipping/schema.graphqls \
  -a gateway.far
```

#### Incremental Composition
```bash
nitro fusion compose \
  -s Shipping/schema.graphqls \
  -a gateway.far
```

### Common Composition Errors

| Error | Cause | Solution |
|-------|-------|----------|
| "Field X is defined in multiple subgraphs" | Duplicate field without sharing | Add `@shareable` to all definitions |
| "No lookup found for entity X" | Missing entity resolver | Add public or internal lookup |
| "Incompatible field types for X" | Type mismatch across subgraphs | Ensure type compatibility |

---

## Entities and Lookups

### Core Concepts

**Entities** are types with stable, key-based identities that enable distributed GraphQL by allowing references and field resolution across subgraphs.

Two requirements define an entity:
1. **Entity identity**: One or more key fields uniquely identify each instance
2. **Entity resolution**: At least one lookup makes the gateway able to resolve references by key

### The @lookup Directive

#### Public Lookups
Public lookups serve dual purposes: clients can call them directly, and the gateway uses them for entity resolution.

```graphql
type Query {
  productById(id: ID!): Product @lookup
}
```

C#:
```csharp
[QueryType]
public static partial class ProductQueries
{
    [Lookup]
    public static async Task<Product?> GetProductByIdAsync(
        int id,
        IProductByIdDataLoader productById,
        CancellationToken cancellationToken)
        => await productById.LoadAsync(id, cancellationToken);
}
```

When argument names don't match field names, use `@is`:
```graphql
type Query {
  product(productId: ID! @is(field: "id")): Product @lookup
}
```

#### Internal Lookups
Hidden from composite schema -- gateway-only entity resolution.

```graphql
type Query {
  productById(id: ID!): Product @internal @lookup
}
```

C#:
```csharp
[QueryType]
public static partial class ProductQueries
{
    [Lookup, Internal]
    public static Product? GetProductById([ID<Product>] int id)
        => new(id);
}
```

#### Grouped Internal Lookups
```csharp
[QueryType]
public static partial class Query
{
    [Internal]
    public static InternalLookups GetInternalLookups { get; } = new();
}

[Internal, ObjectType]
public partial class InternalLookups
{
    [Lookup]
    public Product? GetProductByTenantAndSku(int tenantId, string sku)
        => ProductRepository.GetByTenantAndSku(tenantId, sku);
}
```

### The @key Directive

Explicitly declares which fields form an entity's identity:

```graphql
type Product @key(fields: "id") {
  id: ID!
}
```

C#:
```csharp
[EntityKey("id")]
public sealed record Product([property: ID<Product>] int Id);
```

Multiple keys:
```graphql
type Product @key(fields: "id") @key(fields: "sku category") {
  id: ID!
  sku: String
  category: String
}
```

Nested composite keys:
```graphql
type Product @key(fields: "id") @key(fields: "sku tenant { id }") {
  id: ID!
  sku: String
  tenant: Tenant
}
```

### Multiple Lookups Per Entity

```csharp
[QueryType]
public static partial class UserQueries
{
    [Lookup]
    public static async Task<User?> GetUserById(
        int id,
        IUserByIdDataLoader userById,
        CancellationToken cancellationToken)
        => await userById.LoadAsync(id, cancellationToken);

    [Lookup]
    public static async Task<User?> GetUserByUsername(
        string username,
        IUserByNameDataLoader userByName,
        CancellationToken cancellationToken)
        => await userByName.LoadAsync(username, cancellationToken);
}
```

`@oneOf` pattern:
```graphql
type Query {
  user(by: UserByInput! @is(field: "{ id } | { username }")): User @lookup
}

input UserByInput @oneOf {
  id: ID
  username: String
}
```

### Composite Keys

```graphql
type Product {
  tenantId: ID!
  sku: String!
  inStock: Boolean!
}

type Query {
  productByTenantAndSku(tenantId: ID!, sku: String!): Product @lookup
}
```

Advanced mapping with nested fields:
```graphql
type Query {
  product(
    tenantId: ID! @is(field: "tenant.id")
    sku: String! @is(field: "sku")
  ): Product @lookup
}
```

### Global Object Identification

```csharp
builder
    .AddGraphQL()
    .AddGlobalObjectIdentification(o => o.MarkNodeFieldAsLookup = true);
```

---

## Data Requirements and Mapping

### @require Directive

Declares data dependencies between subgraphs at build time.

#### Basic Usage

GraphQL:
```graphql
type Product {
  id: ID!
  shippingEstimate(zip: String!, weight: Float! @require(field: "weight")): Int!
}
```

C#:
```csharp
public static int GetShippingEstimate(
    [Parent] Product product,
    string zip,
    [Require] float weight)
    => ShippingCalculator.Estimate(zip, weight);
```

When argument names differ:
```csharp
[Require("weight")] float packageWeight
```

#### How It Works
1. **Composition** removes annotated arguments from the composite schema
2. **Query planning** detects dependencies and plans additional fetches
3. **Execution** retrieves required data first, then passes it to resolvers

#### Complex Requirements with Input Objects

```graphql
type Product {
  deliveryEstimate(
    zip: String!
    dimension: ProductDimensionInput!
      @require(
        field: """
        {
          weight,
          length: dimensions.length,
          width: dimensions.width,
          height: dimensions.height
        }
        """
      )
  ): Int!
}
```

C#:
```csharp
public static int GetDeliveryEstimate(
    [Parent] Product product,
    string zip,
    [Require(
        """
        {
          weight,
          length: dimensions.length,
          width: dimensions.width,
          height: dimensions.height
        }
        """)]
    ProductDimensionInput dimension)
    => ShippingCalculator.Estimate(zip, dimension);
```

#### Multiple Scalar Requirements
```csharp
public static int GetShippingEstimate(
    [Parent] Product product,
    string zip,
    [Require] float weight,
    [Require] float price)
    => weight > 500 || price > 1000
        ? ExpressShipping.Calculate(weight)
        : StandardShipping.Calculate(weight);
```

#### Nested Field Paths
```graphql
type Product {
  taxEstimate(
    countryCode: String! @require(field: "seller.address.countryCode")
    price: Float! @require(field: "price")
  ): Float!
}
```

#### List Aggregation Paths
```graphql
type Product {
  taxEstimate(
    countryCodes: [String!]! @require(field: "seller.addresses[countryCode]")
    price: Float! @require(field: "price")
  ): Float!
}
```

### @provides Directive

Declares fields that a subgraph can resolve locally alongside an entity reference:

```graphql
type Review {
  id: ID!
  body: String!
  author: User @provides(fields: "username")
}

type User {
  id: ID!
  username: String! @external
}
```

C#:
```csharp
[ObjectType<Review>]
public static partial class ReviewNode
{
    [Provides("username")]
    public static User GetAuthor(
        [Parent(requires: nameof(Review.AuthorId))] Review review)
        => new User(review.AuthorId, review.AuthorUsername);
}
```

### FieldSelectionMap Syntax Reference

| Syntax | Example | Meaning |
|--------|---------|---------|
| Simple path | `"weight"` | Maps field directly |
| Nested path | `"dimensions.weight"` | Traverses and selects |
| Object selection | `"{ weight, height }"` | Selects multiple fields |
| Mapped selection | `"{ w: dimensions.weight }"` | Renames mappings |
| Mixed selection | `"{ weight, len: dimensions.length }"` | Combines approaches |
| List aggregation | `"addresses[countryCode]"` | Selects from each element |
| List projection | `"dimensions[{ weight, height }]"` | Multiple fields per element |

---

## Field Ownership and Sharing

### Default Ownership Rules

Non-key fields require a single owner per subgraph. If multiple subgraphs define the same non-key field without explicit sharing contracts, composition fails. Key fields are special -- they can appear across multiple subgraphs as part of entity resolution.

### Shared Fields with @shareable

```graphql
# Accounts subgraph
type User {
  id: ID!
  name: String! @shareable
}

# Reviews subgraph
type User {
  id: ID!
  name: String! @shareable
  reviews: [Review!]!
}
```

C#:
```csharp
[ObjectType<User>]
public static partial class UserNode {
    [Shareable]
    public static string GetName([Parent] User user)
        => user.Name!;
}
```

### When NOT to Share

Do not use `@shareable` when fields only appear superficially similar but have:
- Different underlying semantics
- Different staleness guarantees
- Different normalization rules

### Pre-Composition Checklist

1. Every non-key field has one clear owner
2. All shared fields are explicitly marked `@shareable` in defining subgraphs
3. Shared fields maintain aligned semantics across teams
4. `@external` marks only fields owned elsewhere
5. `@provides` handles contextual availability, not ownership ambiguity

---

## Schema Exposure and Evolution

### Visibility Control Directives

**@inaccessible** - Hides fields/types from the public composite schema while keeping them available for internal cross-subgraph dependencies and `@require` references.

```csharp
[EntityKey("id")]
public class Product {
    public int Id { get; set; }
    public required string Name { get; set; }
    public double Price { get; set; }
    [Inaccessible]
    public int InternalSkuCode { get; set; }
}
```

**@internal** - Designed specifically for lookup query fields. Gateway uses them for entity resolution, but clients cannot call them. Internal lookups bypass merge rules, avoiding collisions.

```csharp
[QueryType]
public static partial class ProductQueries {
    [Internal, Lookup]
    public static Product? GetProductById(int id) => new(id);
}
```

### Lifecycle Management Directives

**@deprecated** - Signals phased-out fields:
```csharp
[QueryType]
public static partial class ProductQueries {
    [GraphQLDeprecated("Use `productBySku` instead.")]
    [Lookup]
    public static async Task<Product?> GetProductAsync(int id, ...)
        => await productById.LoadAsync(id, cancellationToken);
}
```

**@requiresOptIn** - Marks fields as experimental:
```csharp
public class Product {
    [RequiresOptIn("experimentalPricing")]
    [RequiresOptIn("betaApi")]
    public decimal? DynamicPrice { get; set; }
}
```

Enable:
```csharp
builder.AddGraphQL("Products")
    .AddTypes()
    .ModifyOptions(o => o.EnableOptInFeatures = true)
    .OptInFeatureStability("experimentalPricing", "experimental");
```

**@override** - Migrates field ownership between subgraphs:
```csharp
[ObjectType<Product>]
public static partial class ProductNode {
    [Override(from: "products-api")]
    public static async Task<Connection<Review>> GetReviewsAsync(
        [Parent] Product product,
        PagingArguments args,
        IReviewsByProductIdDataLoader loader,
        CancellationToken ct)
        => await loader.With(args).LoadAsync(product.Id, ct)
            .ToConnectionAsync();
}
```

### Grouped Internal Lookups Pattern
```csharp
[QueryType]
public static partial class Query {
    [Internal]
    public static InternalLookups GetInternalLookups { get; } = new();
}

[Internal, ObjectType]
public partial class InternalLookups {
    [Lookup]
    public Product? GetProductByTenantAndSku(int tenantId, string sku)
        => ProductRepository.GetByTenantAndSku(tenantId, sku);
}
```

---

## Composition

Composition is performed via the Nitro CLI, merging source schemas into a Fusion archive (.far) file.

### Basic Composition Command
```bash
nitro fusion compose \
  -f Products/schema.graphqls \
  -f Reviews/schema.graphqls \
  -a Gateway/gateway.far
```

### Watch Mode
```bash
nitro fusion compose --watch
```

### With Environment
```bash
nitro fusion compose \
  --archive gateway.far \
  --environment Development \
  --enable-global-object-identification
```

### Exclude by Tag
```bash
nitro fusion compose \
  --exclude-by-tag experimental \
  --exclude-by-tag internal-only \
  --archive gateway.far
```

---

## Authentication and Authorization

### Core Mental Model

**Authentication terminates at the gateway, authorization is a subgraph concern.** The gateway validates tokens and forwards identity information via HTTP headers to subgraphs.

### Gateway-Level Authentication (Full Example)

```csharp
var builder = WebApplication.CreateBuilder(args);

// 1. Header Propagation
builder.Services.AddHeaderPropagation(c =>
{
    c.Headers.Add("GraphQL-Preflight");
    c.Headers.Add("Authorization");
});

// 2. Named HTTP Client
builder.Services
    .AddHttpClient("fusion")
    .AddHeaderPropagation();

// 3. JWT Authentication
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = "https://your-identity-provider.com/realms/your-realm";
        options.Audience = "graphql-api";
        options.TokenValidationParameters = new()
        {
            ValidateAudience = true,
            ValidateIssuer = true,
            ValidateLifetime = true
        };
    });

// 4. Authorization
builder.Services.AddAuthorization();

// 5. Gateway
builder
    .AddGraphQLGateway()
    .AddFileSystemConfiguration("./gateway.far");

var app = builder.Build();

// 6. Middleware Pipeline (ORDER CRITICAL)
app.UseHeaderPropagation();   // Before authentication
app.UseAuthentication();       // Before authorization
app.UseAuthorization();
app.MapGraphQL();

app.Run();
```

### Custom Header Injection
```csharp
c.Headers.Add("X-User-Id", context =>
{
    var userId = context.HttpContext.User.FindFirst("sub")?.Value;
    return new StringValues(userId);
});

c.Headers.Add("X-Tenant-Id", context =>
{
    var tenantId = context.HttpContext.User.FindFirst("tenant_id")?.Value;
    return new StringValues(tenantId);
});
```

### Schema Settings with Client Name
```json
{
  "name": "products-api",
  "transports": {
    "http": {
      "clientName": "fusion",
      "url": "http://localhost:5001/graphql"
    }
  }
}
```

### Partial Results on Auth Failure
```json
{
  "data": {
    "productById": {
      "name": "Table",
      "price": 899.99,
      "costBreakdown": null
    }
  },
  "errors": [
    {
      "message": "The current user is not authorized to access this resource.",
      "path": ["productById", "costBreakdown"],
      "extensions": {
        "code": "AUTH_NOT_AUTHORIZED"
      }
    }
  ]
}
```

---

## Cache Control

### @cacheControl Directive
```graphql
type Query {
  productById(id: ID!): Product
    @cacheControl(maxAge: 300, sharedMaxAge: 900)

  me: UserProfile
    @cacheControl(maxAge: 60, scope: PRIVATE, vary: ["Authorization"])
}
```

C# attribute:
```csharp
using HotChocolate.Caching;

[QueryType]
public static class Query
{
    [CacheControl(300, SharedMaxAge = 900)]
    public static Product? GetProductById(int id)
        => ProductRepository.GetById(id);

    [CacheControl(60, Scope = CacheControlScope.Private, Vary = ["Authorization"])]
    public static UserProfile GetMe()
        => UserProfileRepository.GetCurrent();
}
```

Enable in subgraph:
```csharp
builder
    .AddGraphQL()
    .AddCacheControl();
```

### Gateway Configuration
```csharp
builder
    .AddGraphQLGateway()
    .AddCacheControl()
    .UseQueryCache();
```

### Merge Strategy
- Lowest `max-age` and `s-maxage` wins
- Strictest scope (`private` over `public`) applies
- `vary` values merge with deduplication

---

## Performance Tuning

### HTTP/2 with TLS
```csharp
builder.Services
    .AddHttpClient("fusion")
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        EnableMultipleHttp2Connections = true,
    });
```

### HTTP/2 Without TLS (h2c) for Kubernetes
```csharp
builder.Services
    .AddHttpClient("fusion", httpClient =>
    {
        httpClient.DefaultRequestVersion = HttpVersion.Version20;
        httpClient.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        EnableMultipleHttp2Connections = true,
    });
```

### Request Deduplication
```csharp
builder.Services
    .AddHttpClient("fusion")
    .AddRequestDeduplication();
```

With custom hash headers:
```csharp
.AddRequestDeduplication(options =>
{
    options.HashHeaders = ["Authorization", "Cookie", "X-Tenant-Id"];
});
```

### Concurrent Request Limiting (default: 64)
```csharp
builder
    .AddGraphQLGateway()
    .AddFileSystemConfiguration("./gateway.far")
    .ModifyServerOptions(options =>
    {
        options.MaxConcurrentRequests = 128;
    });
```

---

## .NET Aspire Integration

Package: `HotChocolate.Fusion.Aspire`

### AppHost Configuration
```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.AddGraphQLOrchestrator();

var productsApi = builder
    .AddProject<Projects.Products>("products-api")
    .WithGraphQLSchemaEndpoint();

var reviewsApi = builder
    .AddProject<Projects.Reviews>("reviews-api")
    .WithGraphQLSchemaEndpoint();

builder
    .AddProject<Projects.Gateway>("gateway-api")
    .WithGraphQLSchemaComposition()
    .WithReference(productsApi)
    .WithReference(reviewsApi);

builder.Build().Run();
```

### Three Key Extension Methods
1. `AddGraphQLOrchestrator()` - Registers composition orchestrator with Aspire eventing
2. `WithGraphQLSchemaEndpoint()` - Marks subgraph as having a live schema endpoint
3. `WithGraphQLSchemaComposition()` - Marks gateway as needing composition

### Partial Graph Support (Mix Live + File-Based)
```csharp
// Live extraction
var productsApi = builder
    .AddProject<Projects.Products>("products-api")
    .WithGraphQLSchemaEndpoint();

// Pre-exported schema files
var shippingApi = builder
    .AddProject<Projects.Shipping>("shipping-api")
    .WithGraphQLSchemaFile();

builder
    .AddProject<Projects.Gateway>("gateway-api")
    .WithGraphQLSchemaComposition()
    .WithReference(productsApi)
    .WithReference(shippingApi);
```

### Composition Settings
```csharp
builder
    .AddProject<Projects.Gateway>("gateway-api")
    .WithGraphQLSchemaComposition(
        settings: new GraphQLCompositionSettings
        {
            EnableGlobalObjectIdentification = true,
            EnvironmentName = "aspire"
        })
    .WithReference(productsApi)
    .WithReference(reviewsApi);
```

---

## CLI Reference

### Installation

```bash
# npm (recommended)
npm install -g @chillicream/nitro

# Homebrew (macOS)
brew install ChilliCream/tools/nitro-cli

# .NET tool (global)
dotnet tool install --global ChilliCream.Nitro.CommandLine

# .NET tool (per-project)
dotnet new tool-manifest
dotnet tool install ChilliCream.Nitro.CommandLine
```

### Key Commands

#### nitro fusion compose
```bash
nitro fusion compose [options]
```

Options:
- `-f, --source-schema-file <path>` - Path to schema file (repeatable)
- `-a, --archive <path>` - Output archive path (default: `./gateway.far`)
- `-e, --env, --environment <name>` - Environment name (default: `Development`)
- `--enable-global-object-identification` - Enable Relay-style identification
- `--watch` - Recompose on file changes
- `--exclude-by-tag <tag>` - Exclude by tag (repeatable)

Example:
```bash
nitro fusion compose \
  --source-schema-file ./Products/schema.graphqls \
  --source-schema-file ./Reviews/schema.graphqls \
  --archive gateway.far \
  --environment Development \
  --enable-global-object-identification
```

#### nitro fusion run
```bash
nitro fusion run gateway.far --port 5000
```

#### nitro fusion upload
```bash
nitro fusion upload \
  --source-schema-file ./src/Products/schema.graphqls \
  --tag v1.2.3 \
  --api-id <api-id>
```

#### nitro fusion validate
```bash
nitro fusion validate \
  --source-schema-file ./Products/schema.graphqls \
  --stage production \
  --api-id <api-id>
```

#### nitro fusion publish
```bash
# Pre-composed archive
nitro fusion publish \
  --archive gateway.far \
  --tag v1.0.0 \
  --stage production \
  --api-id <api-id>

# Source schema files
nitro fusion publish \
  --source-schema-file ./Products/schema.graphqls \
  --source-schema-file ./Reviews/schema.graphqls \
  --tag v1.0.0 \
  --stage production \
  --api-id <api-id>
```

#### nitro fusion settings set
```bash
nitro fusion settings set global-object-identification true --archive gateway.far
nitro fusion settings set cache-control-merge-behavior include --archive gateway.far
nitro fusion settings set exclude-by-tag experimental,internal-only --archive gateway.far
```

### Schema Settings File Reference

```json
{
  "name": "products-api",
  "transports": {
    "http": {
      "url": "{{API_URL}}"
    }
  },
  "environments": {
    "development": {
      "API_URL": "http://localhost:5110/graphql"
    },
    "production": {
      "API_URL": "https://api.example.com/graphql"
    }
  }
}
```

| Field | Type | Required | Default | Description |
|-------|------|----------|---------|-------------|
| `name` | string | Yes | -- | Unique source schema name |
| `transports.http.url` | string | Yes | -- | GraphQL endpoint URL template |
| `transports.http.clientName` | string | No | `"fusion"` | Named HTTP client |
| `transports.subscriptions.transport` | `"sse"` or `"ws"` | No | `"sse"` | Subscription protocol |
| `extensions.nitro.apiId` | string | No | -- | Nitro Cloud API identifier |
| `environments` | object | No | -- | Per-environment variable substitutions |

### Environment Variables
```
NITRO_API_ID                  Corresponds to --api-id
NITRO_API_KEY                 Corresponds to --api-key
NITRO_STAGE                   Corresponds to --stage
NITRO_TAG                     Corresponds to --tag
NITRO_FUSION_CONFIG_FILE      Corresponds to --archive
NITRO_OUTPUT_FILE             Corresponds to --output-file
ASPNETCORE_ENVIRONMENT        Corresponds to --environment
```

---

## Directives Reference

### Quick Reference Table

| Directive | C# Attribute | Locations | Repeatable | Purpose |
|-----------|-------------|-----------|-----------|---------|
| `@key` | `[EntityKey("fields")]` | OBJECT, INTERFACE | Yes | Entity identity definition |
| `@lookup` | `[Lookup]` | FIELD_DEFINITION | No | Entity lookup resolvers |
| `@is` | (auto-inferred) | ARGUMENT_DEFINITION | No | Argument-to-field mapping |
| `@require` | `[Require]` | ARGUMENT_DEFINITION | No | Cross-subgraph dependencies |
| `@shareable` | `[Shareable]` | OBJECT, FIELD_DEFINITION | Yes | Multi-subgraph field sharing |
| `@provides` | `[Provides("fields")]` | FIELD_DEFINITION | No | Local subfield resolution |
| `@external` | `[External]` | FIELD_DEFINITION | No | External field ownership |
| `@override` | `[Override("FromSchema")]` | FIELD_DEFINITION | No | Field ownership migration |
| `@internal` | `[Internal]` | OBJECT, FIELD_DEFINITION | No | Hide from composition |
| `@inaccessible` | `[Inaccessible]` | 10 locations | No | Hide from client schema |

### @internal vs @inaccessible Comparison

| Aspect | @internal | @inaccessible |
|--------|-----------|---------------|
| Scope | Local to source schema | Global across subgraphs |
| Merge behavior | Bypasses merge rules | Participates then hidden |
| Collisions | No collisions | Hides if any schema marks it |
| Use case | Internal lookup entry points | Restrict client field access |

---

## Migration from Apollo Federation

### Key Concept Mappings

| Apollo | Fusion | Difference |
|--------|--------|-----------|
| `@key(fields: "id")` | `[Lookup]` on Query field | Lookups are explicit, typed, and directly callable |
| `__resolveReference` / `_entities` | Regular Query fields with `[Lookup]` | No hidden protocol; entity resolution is transparent |
| `@requires(fields: "...")` | `[Require("...")]` on arguments | Requirements operate at argument level, not field level |
| `@external` | `[External]` | Rarely needed in Fusion's model |
| Router binary (config via YAML) | ASP.NET Core application | Gateway is code you control, not a separate service |
| `rover` CLI | `nitro` CLI | Schema composition happens locally as a build step |

### What Fusion Eliminates from Apollo

- **No `_entities` query** -- Entity resolution uses standard Query fields
- **No `__resolveReference`** -- Write normal Query methods instead
- **No federation library** -- Subgraphs are standard HotChocolate servers
- **No `_service` introspection** -- Use `dotnet run -- schema export` command
- **No `@key` directive required** -- Gateway infers keys from Lookup argument signatures

### CI/CD Mapping

| Apollo | Fusion |
|--------|--------|
| `rover subgraph check` | `nitro fusion validate` |
| `rover subgraph publish` | `nitro fusion upload` + `nitro fusion publish` |
| `rover supergraph compose` | `nitro fusion compose` |

---

## NuGet Packages Summary

| Package | Purpose | Used In |
|---------|---------|---------|
| `HotChocolate.AspNetCore` | Core GraphQL server | Subgraphs |
| `HotChocolate.AspNetCore.CommandLine` | CLI commands (schema export) | Subgraphs |
| `HotChocolate.Types.Analyzers` | Source generators | Subgraphs |
| `HotChocolate.Fusion.AspNetCore` | Gateway runtime | Gateway |
| `HotChocolate.Fusion.Aspire` | Aspire integration | AppHost |
| `ChilliCream.Nitro.CommandLine` | CLI tool for composition | Dev tooling |
| `ChilliCream.HotChocolate.Templates` | Project templates | Dev tooling |

All packages at version `16.0.0-p.11.36` (preview).

---

## Documentation Pages Index

All discovered documentation pages under `/docs/fusion/v16/`:

| Page | URL Path | Status |
|------|----------|--------|
| Overview | `/docs/fusion/v16/` | Complete |
| Getting Started | `/docs/fusion/v16/getting-started/` | Complete |
| Adding a Subgraph | `/docs/fusion/v16/adding-a-subgraph/` | Complete |
| Entities and Lookups | `/docs/fusion/v16/entities-and-lookups/` | Complete |
| Data Requirements | `/docs/fusion/v16/data-requirements-and-mapping/` | Complete |
| Field Ownership | `/docs/fusion/v16/field-ownership-and-sharing/` | Complete |
| Schema Exposure | `/docs/fusion/v16/schema-exposure-and-evolution/` | Complete |
| Composition | `/docs/fusion/v16/composition/` | Stub (CSS only) |
| Auth & Authz | `/docs/fusion/v16/authentication-and-authorization/` | Complete |
| Cache Control | `/docs/fusion/v16/cache-control/` | Complete |
| Performance Tuning | `/docs/fusion/v16/performance-tuning/` | Complete |
| Aspire Integration | `/docs/fusion/v16/aspire-integration/` | Complete |
| Deployment & CI/CD | `/docs/fusion/v16/deployment-and-ci-cd/` | Stub |
| CLI Reference | `/docs/fusion/v16/cli/` | Complete |
| Directives Reference | `/docs/fusion/v16/directives-reference/` | Complete |
| Third-Party API Guide | `/docs/fusion/v16/guides/third-party-api/` | Draft |
| First-Party API Guide | `/docs/fusion/v16/guides/first-party-api/` | Draft |
| From Apollo Federation | `/docs/fusion/v16/migration/coming-from-apollo-federation/` | Complete |
| From Schema Stitching | `/docs/fusion/v16/migration/migrating-from-schema-stitching/` | Not fetched |
