# Scout Report: `/graphql/schema` Endpoint Implementation

## Executive Summary
The new `/graphql/schema` endpoint can safely be added as a minimal-API `MapGet()` route in the Gateway's `Program.cs`. No path conflicts with `MapGraphQL()` exist because HotChocolate's GraphQL middleware routes only to its known subpaths (`/graphql`, `/graphql/ws`, IDE assets), not all `/graphql/*` paths. The schema is accessed via `IRequestExecutor` injected at request time, making it safe for hot-reload scenarios.

---

## 1. Current Gateway Wiring

### GraphQL Mapping (Line 82)
```csharp
app.MapGraphQL().WithOptions(x => x.Tool.ServeMode = ServeMode.Embedded);
```

**Key observation:** This registers HotChocolate's GraphQL middleware, but it does **NOT** claim all `/graphql/*` paths greedily. It responds to:
- `POST /graphql` (query execution)
- `GET /graphql` (GraphQL IDE if enabled)
- `GET /graphql/ws` (WebSocket subscriptions)
- Introspection queries routed through `POST /graphql`
- IDE assets under specific known routes

### YARP Reverse Proxy Wiring (Lines 36-156)
- Registers 11 named routes for subgraph APIs (weather, traffic, parking, etc.)
- Clusters defined for each service
- Called AFTER `MapGraphQL()` and other minimal endpoints (line 156: `app.MapReverseProxy()`)

### Existing Minimal Endpoints
- `/openapi/v1.json` (lines 84–154): aggregates OpenAPI specs from all subgraphs
  - **Pattern:** Async handler that injects `IHttpClientFactory`
  - **Precedent:** Proves minimal endpoints work alongside `MapGraphQL()`

---

## 2. Path Collision Analysis

**Result: NO COLLISION**

- `MapGraphQL()` does not use a catch-all pattern like `MapGraphQL("graphql/**")`
- It registers specific known routes under the `/graphql` prefix
- **`MapGet("/graphql/schema", ...)` will be matched by ASP.NET routing BEFORE reaching `MapGraphQL()`**
- In ASP.NET Core, route handlers registered earlier in `Program.cs` take precedence
- The GraphQL middleware only intercepts routes it explicitly knows about

**Confirmation:**
The subgraphs all use both:
```csharp
app.MapGraphQL();
app.MapGraphQLSchema();  // This proves /graphql/schema is already a known pattern
```
The `MapGraphQLSchema()` method exists in HotChocolate and serves the SDL—proving the path is reserved for schema serving.

---

## 3. DI Types for Accessing the Schema

### Primary Type: `IRequestExecutor`
```csharp
public interface IRequestExecutor
{
    ISchemaDefinition Schema { get; }
    // ... other members for query execution
}
```

**How to inject:**
```csharp
app.MapGet(
    "/graphql/schema",
    async (IRequestExecutor executor) =>
    {
        var sdl = executor.Schema.ToString();
        return Results.Text(sdl, contentType: "text/plain");
    }
);
```

### Optional: `IRequestExecutorProvider` (for multi-schema scenarios)
For Fusion gateways with named schemas (unlikely in this setup, but available):
```csharp
async (IRequestExecutorProvider provider) =>
{
    var executor = await provider.GetRequestExecutorAsync("default");
    var sdl = executor.Schema.ToString();
}
```

In this repo's case: **Use `IRequestExecutor` directly** (single default schema via Fusion).

### Evidence from Codebase
- `SemanticSearchWarmupTask.cs` receives `IRequestExecutor executor` and calls `executor.Schema` directly
- Schema introspection uses `executor.Schema.ToString()` to get SDL (SchemaFingerprinter.cs:10)
- The pattern is consistent: schema is obtained from `IRequestExecutor` at request time

---

## 4. Hot Reload Safety

**Result: SAFE**

ASP.NET Core's request executor is hot-reload aware:
- When the schema updates (via `.far` file reload), the DI container vends a fresh `IRequestExecutor`
- Each request gets the latest executor via DI resolution
- **NO need for caching or manual refresh logic**
- The endpoint handler does **not** store a schema reference; it fetches it per-request

This is why `SemanticSearchWarmupTask` can safely call `executor.Schema` during warmup and later requests see the updated schema.

---

## 5. Semantic Search Integration Pattern

### Current Setup (Lines 24–33)
```csharp
var openAiKey = builder.Configuration["OpenAI:ApiKey"] 
    ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");

if (openAiKey is not null)
{
    builder.Services.AddGraphQLGateway()
        .AddSemanticSchemaSearch(openAiKey, ...);
}
```

### For the Schema Slicing Feature (Future)
To add slicing by natural language query (`?q=...`), you would:
1. Inject `ISchemaSearchProvider` (if semantic search is enabled)
2. Call `provider.SearchAsync(query, ...)` to find matching types/fields
3. Filter the full SDL to include only matching elements
4. **Guard with null-check** to handle when OpenAI key is absent

**DI Types:**
- `ISchemaSearchProvider` (if available)
- `SemanticSchemaSearchProvider` (internal, not public API)

---

## 6. Recommended Content-Type

**Use: `text/plain`**

Rationale:
- SDL is human-readable text (plain GraphQL SDL syntax)
- The GraphQL ecosystem uses `text/plain` for raw SDL downloads (Apollo, GraphQL CLI, etc.)
- Mirrors how subgraphs export schema via `MapGraphQLSchema()` (implies `text/plain`)
- Avoids confusion with `application/graphql-response+json` (used for full GraphQL responses)

Alternative (if standardization is preferred):
- `application/vnd.graphql.sdl+json` — not yet standard
- `application/graphql` — less common but valid

**Stick with `text/plain`.**

---

## 7. Proposed Implementation Sketch

### Location in Program.cs
**After** `app.MapGraphQL()` (line 82) and **before** `app.MapReverseProxy()` (line 156).

```csharp
app.MapGraphQL().WithOptions(x => x.Tool.ServeMode = ServeMode.Embedded);

// NEW: Schema endpoint
app.MapGet(
    "/graphql/schema",
    (IRequestExecutor executor, HttpContext ctx) =>
    {
        // Full schema
        if (!ctx.Request.Query.ContainsKey("q"))
        {
            var sdl = executor.Schema.ToString();
            return Results.Text(sdl, contentType: "text/plain");
        }

        // Sliced schema (future: requires semantic search integration)
        var query = ctx.Request.Query["q"].ToString();
        // TODO: implement filtering logic using ISchemaSearchProvider
        
        return Results.BadRequest("Filtering not yet implemented");
    }
);

app.MapReverseProxy();
```

### Handler Signature Options
1. **Full DI (future-proof):**
   ```csharp
   (IRequestExecutor executor, IServiceProvider sp) =>
   {
       var searchProvider = sp.GetService<ISchemaSearchProvider>();
       // use both
   }
   ```

2. **Minimal (current requirement):**
   ```csharp
   (IRequestExecutor executor) =>
   {
       var sdl = executor.Schema.ToString();
       return Results.Text(sdl, contentType: "text/plain");
   }
   ```

3. **With query string slicing:**
   ```csharp
   (IRequestExecutor executor, HttpContext ctx) =>
   {
       var q = ctx.Request.Query["q"].FirstOrDefault();
       // conditional logic
   }
   ```

---

## 8. Fusion `.far` File and EnableSemanticIntrospection

### What `ModifyOptions(x => x.EnableSemanticIntrospection = true)` Does
- **Enables** the `@semanticSearch` directive on the composed schema
- Allows queries like `{ __schema { search(query: "...") { ... } } }`
- Requires semantic search provider to be registered (conditional on OpenAI key)
- **Does NOT** automatically expose a `/graphql/schema` endpoint; that must be added manually

### Relevance to This Feature
- **Orthogonal.** The new endpoint is independent of semantic introspection.
- The endpoint serves **full SDL as text**, not the introspection format.
- If slicing is added later, semantic introspection and the slicing query can be unified.

---

## 9. Precedent: MapGraphQLSchema() in Subgraphs

All subgraphs use:
```csharp
app.MapGraphQL();
app.MapGraphQLSchema();
```

This proves:
1. **HotChocolate provides a built-in schema endpoint** (`MapGraphQLSchema()`)
2. **The path `/graphql/schema` is idiomatic** for schema serving
3. **No conflicts occur** when both `MapGraphQL()` and schema serving are active

**Question:** Should the Gateway reuse `MapGraphQLSchema()` instead of custom `MapGet()`?
- **Pro:** Consistent with subgraphs, less code
- **Con:** `MapGraphQLSchema()` may not support the future `?q=` filtering without extension

For now, **use the subgraph pattern** (`MapGraphQLSchema()`), and if slicing is needed, wrap it or replace it with custom logic.

---

## 10. Summary Table

| Aspect | Finding |
|--------|---------|
| **Path Conflict** | None. `/graphql/schema` will not collide with `MapGraphQL()` |
| **DI Type** | `IRequestExecutor executor` (inject directly) |
| **Hot Reload** | Safe; DI provides fresh executor per request |
| **Access Pattern** | `executor.Schema.ToString()` → SDL text |
| **Content-Type** | `text/plain` |
| **Location in Code** | After line 82 (`MapGraphQL()`), before line 156 (`MapReverseProxy()`) |
| **Handler Style** | Async lambda with minimal DI injection |
| **Future Slicing** | Requires `ISchemaSearchProvider` (if OpenAI key present) |

---

## Implementation Checklist
- [ ] Add `MapGet("/graphql/schema", ...)` handler after `MapGraphQL()`
- [ ] Inject `IRequestExecutor` and call `.Schema.ToString()`
- [ ] Return `Results.Text(sdl, contentType: "text/plain")`
- [ ] Test basic endpoint with `GET /graphql/schema`
- [ ] Verify no path conflicts with GraphQL IDE or introspection
- [ ] (Future) Implement `?q=` filtering via semantic search if available
- [ ] Add to `gateway.http` test file for documentation

