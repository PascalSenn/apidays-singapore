# HotChocolate Codebase Context for `/graphql/schema` Endpoint Design

**Date:** May 2026  
**Scope:** Fast survey of schema-walking, SDL printing, and indexing infrastructure in HotChocolate suitable for the semantic schema-slice endpoint algorithm.

---

## 1. Schema-Walking Primitives

### 1.1 Iterating Types, Fields, Arguments

**The entry points:**
- `ISchemaDefinition` (abstraction: `/graphql-platform/src/HotChocolate/Core/src/Types.Abstractions/ISchemaDefinition.cs`)
  - `IReadOnlyTypeDefinitionCollection Types { get; }` — enumerate all schema types
  - `IObjectTypeDefinition QueryType { get; }`
  - `IObjectTypeDefinition? MutationType { get; }`
  - `IObjectTypeDefinition? SubscriptionType { get; }`

- **For each type**, cast to concrete interface:
  - `IComplexTypeDefinition` (covers Object, Interface) — `IReadOnlyFieldDefinitionCollection<IOutputFieldDefinition> Fields { get; }`
  - `IEnumTypeDefinition` — `IReadOnlyEnumValueCollection Values { get; }`
  - `IInputObjectTypeDefinition` — `IReadOnlyFieldDefinitionCollection<IInputValueDefinition> Fields { get; }`
  - Scalars and Directives exist but have no nested fields/values.

- **For each field** (on complex types):
  - `string Name { get; }`, `string? Description { get; }`
  - `IOutputType Type { get; }` — **not yet unwrapped**
  - `IReadOnlyFieldDefinitionCollection<IInputValueDefinition> Arguments { get; }`

- **For each argument** (on a field):
  - `string Name { get; }`, `string? Description { get; }`
  - `IInputType Type { get; }` — **not yet unwrapped**

**Code example from existing codebase** (`SchemaIndexer.cs:24-51`):
```csharp
foreach (var type in schema.Types)
{
    if (type.IsIntrospectionType) continue;  // Skip "__" types
    
    switch (type)
    {
        case IComplexTypeDefinition complexType:
            foreach (var field in complexType.Fields)
            {
                if (field.IsIntrospectionField) continue;  // Skip "__" fields
                var returnType = field.Type.NamedType();  // Unwrap NonNull/List
                // ... use returnType.Name ...
            }
            break;
        case IEnumTypeDefinition enumType:
            foreach (var value in enumType.Values) { /* ... */ }
            break;
        case IInputObjectTypeDefinition inputObjectType:
            foreach (var field in inputObjectType.Fields) { /* ... */ }
            break;
    }
}
```

### 1.2 Stripping NonNull/List Wrappers

The return type is wrapped in `IOutputType`, which may be a `NonNullType<T>`, `ListType<T>`, or the base type directly.

**Unwrapping method:**
```csharp
field.Type.NamedType()  // Extension on IType; returns INamedType (the underlying scalar/object/enum)
```

From the codebase (`SchemaIndexer.cs:77`):
```csharp
var returnType = field.Type.NamedType();  // Strips NonNull/List
// returnType is now INamedType, can access .Name
```

Also available:
- `field.Type.OfType()` — step one level of wrapping
- `field.Type.IsNonNull`, `field.Type.IsListType` — check wrapper type

### 1.3 Checking Built-in vs User-Defined Types

**Introspection types:** `type.IsIntrospectionType` — true iff `Name.StartsWith("__")`

**Built-in scalars:** Hard-code list or check against known names (`String`, `Int`, `Float`, `Boolean`, `ID`).

**Decision pattern** (from plan.md):
```csharp
// Keep built-in scalars, drop them from closure
var builtInScalars = new[] { "String", "Int", "Float", "Boolean", "ID" };
if (scalar.Name is in builtInScalars) { /* skip */ }
```

### 1.4 Reachable Types from a Root Field

**Pattern:** BFS from a root field's return type, following:
- Object/Interface member types
- Union member types
- Interface implementations (via `schema.GetPossibleTypes(interfaceType)`)
- Input object field types (for argument resolution)
- Non-builtin scalar definitions

**No built-in schema walker exists**. You implement BFS manually:
```csharp
var visited = new HashSet<string>(StringComparer.Ordinal);
var queue = new Queue<string> { returnTypeName };

while (queue.Count > 0)
{
    var typeName = queue.Dequeue();
    if (!visited.Add(typeName)) continue;
    
    if (schema.Types.TryGetType(typeName, out var typeDef))
    {
        // Inspect typeDef, collect reachable types, enqueue them
        switch (typeDef)
        {
            case IObjectTypeDefinition obj:
                foreach (var field in obj.Fields)
                {
                    var nextTypeName = field.Type.NamedType().Name;
                    queue.Enqueue(nextTypeName);
                }
                break;
            // ... handle interfaces, unions, inputs ...
        }
    }
}
```

This pattern is used in the existing `SemanticSchemaSearchProvider.EnsureIndexAsync` (apidays-singapore) to compute the reverse adjacency map.

---

## 2. SDL Printing & Serialization

### 2.1 `SchemaFormatter.FormatAsString`

**File:** `/graphql-platform/src/HotChocolate/Core/src/Types.Abstractions/Serialization/SchemaFormatter.cs`

```csharp
public static string FormatAsString(
    ISchemaDefinition schema,
    SchemaFormatterOptions? options = null)
{
    var document = FormatAsDocument(schema, options);
    return document.ToString(indented: true);  // or false for compact
}

public static DocumentNode FormatAsDocument(
    ISchemaDefinition schema,
    SchemaFormatterOptions? options = null)
{
    // Walks schema → builds DocumentNode (AST)
    // Visitor pattern: SchemaFormatterVisitor : SchemaDefinitionVisitor<VisitorContext>
    var document = (DocumentNode)context.Result;
    
    // Optional: apply post-processor
    if (schema.Features.Get<ISchemaDocumentFormatter>() is { } postProcessor)
        document = postProcessor.Format(schema, document);
    
    return document;
}
```

**What it does:**
- Converts `ISchemaDefinition` → `DocumentNode` (AST) via visitor walk
- Respects `SchemaFormatterOptions`: `OrderTypesByName`, `OrderFieldsByName`, `PrintSpecScalars`, `PrintSpecDirectives`, `IncludeInternalDirectives`
- Automatically filters out built-in spec scalars and introspection types (unless options say otherwise)
- Returns indented SDL by default

**Return type:** `DocumentNode` (from `HotChocolate.Language`) — immutable AST, implements `ToString(indented: true/false)`.

### 2.2 Printing a Subset

**No built-in "slice" API** — `SchemaFormatter` always walks the entire schema. To print a subset:

1. **Get the full SDL as DocumentNode:** `SchemaFormatter.FormatAsDocument(schema)`
2. **Rewrite the AST:** subclass `SyntaxRewriter<T>` to drop unwanted definitions
3. **Serialize:** `rewrittenDocument.ToString(indented: true)`

### 2.3 The Seam: `SyntaxRewriter<TContext>`

**File:** `/graphql-platform/src/HotChocolate/Language/src/Language.Visitors/SyntaxRewriter~1.cs:1-72`

```csharp
public class SyntaxRewriter<TContext> : ISyntaxRewriter<TContext>
{
    public virtual ISyntaxNode? Rewrite(ISyntaxNode node, TContext context)
    {
        var rewrittenNode = OnRewrite(node, context);
        return rewrittenNode;
    }
    
    protected virtual ObjectTypeDefinitionNode? RewriteObjectTypeDefinition(
        ObjectTypeDefinitionNode node, TContext context) { /* ... */ }
    
    protected virtual InterfaceTypeDefinitionNode? RewriteInterfaceTypeDefinition(
        InterfaceTypeDefinitionNode node, TContext context) { /* ... */ }
    
    protected virtual UnionTypeDefinitionNode? RewriteUnionTypeDefinition(
        UnionTypeDefinitionNode node, TContext context) { /* ... */ }
    
    protected virtual EnumTypeDefinitionNode? RewriteEnumTypeDefinition(
        EnumTypeDefinitionNode node, TContext context) { /* ... */ }
    
    protected virtual ScalarTypeDefinitionNode? RewriteScalarTypeDefinition(
        ScalarTypeDefinitionNode node, TContext context) { /* ... */ }
    
    protected virtual InputObjectTypeDefinitionNode? RewriteInputObjectTypeDefinition(
        InputObjectTypeDefinitionNode node, TContext context) { /* ... */ }
    
    protected virtual DirectiveDefinitionNode? RewriteDirectiveDefinition(
        DirectiveDefinitionNode node, TContext context) { /* ... */ }
    
    protected virtual DocumentNode? RewriteDocument(
        DocumentNode node, TContext context)
    {
        var definitions = RewriteList(node.Definitions, context);
        // ...
    }
}
```

**The contract:**
- Override `Rewrite<TypeNode>(node, context)` methods
- Return the node unchanged, modify it, or **return `null` to drop it**
- `RewriteDocument` will auto-filter out null definitions
- `RewriteList` is a helper that filters nulls from child lists

**From plan.md, SchemaSliceRewriter pattern:**
```csharp
internal sealed class SchemaSliceRewriter : SyntaxRewriter<object?>
{
    private readonly HashSet<string> _queryFieldsToKeep;
    private readonly HashSet<string> _reachableTypes;
    private readonly HashSet<string> _usedDirectiveNames;
    private readonly string _queryTypeName;
    
    protected override ObjectTypeDefinitionNode? RewriteObjectTypeDefinition(
        ObjectTypeDefinitionNode node, object? context)
    {
        if (node.Name.Value == _queryTypeName)
        {
            // Filter fields, keep only those in _queryFieldsToKeep
            var filteredFields = node.Fields
                .Where(f => _queryFieldsToKeep.Contains(f.Name.Value))
                .ToList();
            return node.WithFields(filteredFields);
        }
        
        // Keep if in reachable set, else drop (return null)
        return _reachableTypes.Contains(node.Name.Value) ? node : null;
    }
    
    protected override DirectiveDefinitionNode? RewriteDirectiveDefinition(
        DirectiveDefinitionNode node, object? context)
        => _usedDirectiveNames.Contains(node.Name.Value) ? node : null;
}

// Use it:
var rewriter = new SchemaSliceRewriter(queryFields, reachableTypes, directives, "Query");
var sliced = rewriter.Rewrite(fullDocument, null);
var sdl = sliced.ToString(indented: true);
```

**Key insight:** `DocumentNode` is immutable; `Rewrite` returns a new tree by construction — safe to reuse a cached document.

---

## 3. The Existing `SchemaIndexer`

**File:** `/graphql-platform/src/HotChocolate/Core/src/Types/Types/Introspection/Search/SchemaIndexer.cs:1-130`

### 3.1 What It Produces

**Walks** the schema once, emits:
- `List<BM25Document>` — one per type, field, enum value, input field
  - Each `BM25Document` holds a `SchemaCoordinate` and searchable text (`name + " " + description`)
- `Dictionary<string, List<SchemaCoordinate>>` — **reverse adjacency map**
  - Key: type name (e.g., `"User"`)
  - Value: list of field coordinates whose return type is `User` (e.g., `["Query.userById", "Post.author"]`)

### 3.2 Reverse Map Shape & Use

The reverse map answers: *"Which fields return type `User`?"*

**Signature from `SchemaIndexer.Index`:**
```csharp
var reverseMap = new Dictionary<string, List<SchemaCoordinate>>(StringComparer.Ordinal);

// When indexing a field:
var returnType = field.Type.NamedType();
if (!reverseMap.TryGetValue(returnType.Name, out var references))
{
    references = [];
    reverseMap[returnType.Name] = references;
}
references.Add(new SchemaCoordinate(complexType.Name, field.Name));
// Now: reverseMap["User"] includes SchemaCoordinate("Query", "userById")
```

**How it's reused in `SemanticSchemaSearchProvider` (apidays-singapore):**
```csharp
// In SchemaIndexSnapshot.FindPathsToRoot:
if (!ReverseMap.TryGetValue(currentType, out var references))
    continue;  // Type has no incoming edges

foreach (var reference in references)
{
    // BFS: follow edges back to root types
    queue.Enqueue((reference.Name, newPath));
}
```

**For the slice endpoint:** the reverse map is the input to a path-to-root BFS that determines which root fields "anchor" each hit.

### 3.3 Coordinate Format

Standard HotChocolate `SchemaCoordinate` format:
- **Type:** just the name, e.g., `"User"`, `"Query"`, `"OrderStatus"`
- **Field:** `"TypeName.fieldName"`, e.g., `"Query.userByEmail"`, `"User.email"`
- **Enum value:** `"EnumName.VALUE"`, e.g., `"OrderStatus.PENDING"`

Parsed via `SchemaCoordinate.TryParse(string)` (see research.md, §2).

### 3.4 Text Per Element

**`SchemaIndexer.BuildText(name, description)`:**
```csharp
private static string BuildText(string name, string? description)
{
    if (string.IsNullOrEmpty(description))
        return name;
    return string.Concat(name, " ", description);  // "fieldName fieldDescription"
}
```

That's all — no special formatting, no edge chunks for "field + return type name" combinations. Tokenization (BM25Tokenizer) handles camelCase, acronyms, etc.

---

## 4. The Default `BM25SearchProvider`

**File:** `/graphql-platform/src/HotChocolate/Core/src/Types/Types/Introspection/Search/BM25SearchProvider.cs:1-100`

### 4.1 What Gets Indexed

Same as `SchemaIndexer`:
- Types (name + description)
- Fields on complex types (name + description)
- Arguments: **no, not indexed**
- Enum values (name + description)
- Input fields (name + description)
- Introspection types/fields: **skipped**
- Directives: **skipped** (no fetch path comment in code)

### 4.2 Scoring

Standard **BM25** with `k1 = 1.2, b = 0.75` (industry standard).

Raw scores from the inverted index are then **normalized to [0, 1]** by dividing by the max raw score for the query:
```csharp
var maxRawScore = rawResults[0].Score;  // Top result
var normalizedScore = maxRawScore > 0f ? scored.Score / maxRawScore : 0f;
```

This is why `min_score` on the `__search` query is meaningful: it's a [0, 1] threshold, portable across embedding models.

### 4.3 Path-to-Root

The reverse map is used in `FindPathsToRoot` (called by `GetPathsToRootAsync`):

**From plan.md research findings:**
```csharp
public List<SchemaCoordinatePath> FindPathsToRoot(
    SchemaCoordinate coordinate, int maxPaths, CancellationToken ct)
{
    var startTypeName = coordinate.Name;  // e.g., "User"
    var paths = new List<SchemaCoordinatePath>();
    
    if (RootTypeNames.Contains(startTypeName))
    {
        // Already at root
        if (coordinate.MemberName is not null)
            paths.Add(new SchemaCoordinatePath([coordinate]));
        return paths;
    }
    
    // BFS backwards through reverse map
    var queue = new Queue<(string TypeName, List<SchemaCoordinate> Path)>();
    queue.Enqueue((startTypeName, []));
    var visited = new HashSet<string> { startTypeName };
    
    while (queue.Count > 0 && paths.Count < maxPaths)
    {
        var (currentType, currentPath) = queue.Dequeue();
        
        if (!ReverseMap.TryGetValue(currentType, out var references))
            continue;  // Dead end
        
        foreach (var reference in references)
        {
            if (!visited.Add(reference.Name)) continue;
            
            var newPath = new List<SchemaCoordinate>(currentPath.Count + 1) { reference };
            newPath.AddRange(currentPath);
            
            if (RootTypeNames.Contains(reference.Name))
            {
                // Reached root
                if (coordinate.MemberName is not null)
                    newPath.Add(coordinate);
                paths.Add(new SchemaCoordinatePath(newPath.AsSpan()));
            }
            else
                queue.Enqueue((reference.Name, newPath));
        }
    }
    
    paths.Sort((a, b) => a.Count.CompareTo(b.Count));  // Shortest first
    return paths;
}
```

**Returns:** up to `maxPaths` shortest paths from a coordinate back to Query/Mutation/Subscription.

---

## 5. Existing `SemanticSearch*` in apidays-singapore

**Location:** `/Users/pascalsenn/kot/apidays-singapore/src/SemanticSearch/`

### 5.1 High-Level Shape

**`SemanticSchemaSearchProvider.cs`:**
- Holds a `volatile SchemaIndexSnapshot? _snapshot` (atomic swaps on hot-reload)
- `EnsureIndexAsync(schema, ct)` — warmup task
  - Computes fingerprint
  - Walks schema → `SchemaIndexer.Index(schema)` → documents + reverse map
  - Upserts records to `VectorStoreCollection<string, SchemaEmbeddingRecord>`
    - Incremental: reuses records if `TextHash` matches (no re-embed)
    - Removes orphans from prior fingerprints
  - Snapshots: fingerprint, reverse map, collection, root type names
  - Atomically swaps old snapshot out; grace-disposes after 30s
- **No custom search logic yet** — inherits `ISchemaSearchProvider` from HotChocolate, but registration will use a custom implementation (the vector store).

### 5.2 Record Shape

**`SchemaEmbeddingRecord.cs`:**
```csharp
[VectorStoreKey] public string Id { get; init; }              // "F|Query.user" or "T|User"
[VectorStoreData(IsIndexed = true)] public string Fingerprint { get; init; }
[VectorStoreData] public string Kind { get; init; }           // "Type", "Field", "InputField", "EnumValue"
[VectorStoreData] public string Coordinate { get; init; }    // "Query.user", "User"
[VectorStoreData] public string Text { get; init; }          // Embedded text
[VectorStoreData] public string TextHash { get; init; }      // xxHash64
[VectorStoreVector(1536)] public ReadOnlyMemory<float> Embedding { get; init; }
```

**Not present:** `ParentTypeName`, `IsRootChild` — these would need to be added for the slice endpoint (per plan.md constraint #2).

### 5.3 Endpoint Wiring

**Gateway/Program.cs lines 21-34:**
```csharp
var openAiKey = builder.Configuration["OpenAI:ApiKey"] 
    ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");

if (openAiKey is not null)
{
    builder.Services
        .AddSemanticSchemaSearch(
            openAiKey,
            _ => new InMemoryVectorStore(),
            model: "text-embedding-3-small",
            dimensions: 1536
        );
}
```

**Where to add the slice endpoint:** right after `app.MapGraphQL()` in Program.cs, using `MapGet("/graphql/schema", ...)` — does not collide with HC's `/graphql` path (constraint from plan.md §2.6).

### 5.4 Embedding & Storage

**Embeddings:** `IEmbeddingGenerator<string, Embedding<float>>` (OpenAI via SDK)
- Batched with `BatchSize` and `MaxConcurrency` options
- Singleton, shared with existing semantic search index

**Vector Store:** `VectorStore` singleton + namespaced `VectorStoreCollection` ("hc_embeddings__{dims}")
- For the slice endpoint: **separate collection** "hc_schema_slice__{dims}" in the same store
- Shares the store host (no duplication), separate records/snapshots (per plan.md constraint #8)

---

## 6. Architecture Decisions Locked In

From plan.md, constraints the algorithm must respect:

1. **Schemas are immutable.** Slicing requires AST rewrite (can't mutate `ISchemaDefinition`).
2. **`SyntaxRewriter` is the canonical seam** for AST mutation — override `RewriteObjectTypeDefinition`, etc.
3. **Text builders are shared.** Extract `SchemaChunkTextBuilder` from `SchemaIndexer` rather than copy-paste (constraint #3).
4. **`SchemaIndexer.BuildEdgeChunk` has a stray `Console.WriteLine` (line 229)** — don't call it; file a bug separately.
5. **`IRequestExecutor.Schema` is the live composed schema** — inject into minimal-API handler.
6. **`MapGet("/graphql/schema", ...)` doesn't collide** with HC's GraphQL middleware.
7. **`InMemoryVectorStore` has no filter pushdown** — `Fingerprint` filter is a post-scan; irrelevant for v1.
8. **Embedder + VectorStore are shared DI singletons.** Create a NEW `VectorStoreCollection` in the same store.
9. **Fusion schemas don't have `@key` or `@id` directives.** No "force-keep identity fields" heuristic available.
10. **`SchemaFormatter.FormatAsString` produces stable SDL** — reusable for fingerprinting.

---

## 7. Concrete Handles for the Endpoint

### 7.1 Registering `/graphql/schema`

In `Gateway/Program.cs`, after `app.MapGraphQL()`:
```csharp
app.MapGet(
    "/graphql/schema",
    async (
        HttpContext ctx,
        IRequestExecutor executor,
        SchemaSliceProvider? slicer,            // null if no OpenAI key
        CancellationToken ct) =>
    {
        var q = ctx.Request.Query["q"].ToString();
        
        if (string.IsNullOrWhiteSpace(q) || slicer is null)
        {
            ctx.Response.Headers["X-Schema-Slice-Mode"] = slicer is null 
                ? "disabled" 
                : "full";
            return Results.Text(executor.Schema.ToString(), "text/plain");
        }
        
        try
        {
            var result = await slicer.SliceAsync(executor.Schema, q, ct);
            ctx.Response.Headers["X-Schema-Slice-Mode"] = result.Mode;
            // ... set headers with roots, hit count ...
            return Results.Text(result.Sdl, "text/plain");
        }
        catch (SearchQueryTooLargeException)
        {
            return Results.Problem(statusCode: 400);
        }
    });
```

### 7.2 Injecting the Schema

`IRequestExecutor.Schema` property is the live schema, injectable via DI. In Fusion, hot-reload atomically swaps executors — per-request `executor.Schema` is always coherent.

### 7.3 Getting a Type Definition by Name

```csharp
if (schema.Types.TryGetType(typeName, out var typeDef))
{
    // typeDef is ITypeDefinition; cast to concrete type if needed
    if (typeDef is IComplexTypeDefinition complexType)
    {
        foreach (var field in complexType.Fields) { /* ... */ }
    }
}
```

### 7.4 Walking from a Root Field to Discover Reachable Types

BFS as shown in §1.4 — no built-in primitive:
```csharp
var visited = new HashSet<string>(StringComparer.Ordinal);
var queue = new Queue<string> { rootField.Type.NamedType().Name };

while (queue.Count > 0)
{
    var typeName = queue.Dequeue();
    if (!visited.Add(typeName)) continue;
    
    if (schema.Types.TryGetType(typeName, out var type))
    {
        // Collect reachable types; enqueue their field return types
        switch (type)
        {
            case IObjectTypeDefinition obj:
                foreach (var field in obj.Fields)
                    queue.Enqueue(field.Type.NamedType().Name);
                break;
            case IInterfaceTypeDefinition iface:
                foreach (var impl in schema.GetPossibleTypes(iface))
                    queue.Enqueue(impl.Name);
                break;
            // ... etc ...
        }
    }
}
```

### 7.5 Pretty-Print a Sliced Subset to SDL

```csharp
// 1. Get full AST
var fullDoc = SchemaFormatter.FormatAsDocument(schema);

// 2. Rewrite: drop unwanted types, directives, fields
var rewriter = new SchemaSliceRewriter(
    queryFieldsToKeep,      // HashSet<string>
    reachableTypes,         // HashSet<string>
    usedDirectives,         // HashSet<string>
    schema.QueryType.Name
);
var sliced = rewriter.Rewrite(fullDoc, context: null);

// 3. Serialize
var sdl = sliced.ToString(indented: true);
```

---

## 8. What Does NOT Exist (Yet)

- **Schema subset/projection API** — must use AST rewrite
- **Generic schema visitor or walker** — patterns are ad hoc (e.g., in `SchemaIndexer`, `SchemaFormatter`, etc.)
- **Field-level pruning** — the type closure walk is all-or-nothing (v2 feature)
- **Metadata snapshot on `DocumentNode`** — parent pointers, field-to-type edges — requires custom bookkeeping
- **Filter pushdown in `InMemoryVectorStore`** — Fingerprint filtering is a post-scan (irrelevant at v1 scale)

---

## 9. Summary: Shapes & Seams for the Algorithm

| Concern | Where | How |
|---------|-------|-----|
| **Walk types** | `schema.Types` iterator | Cast to `IComplexTypeDefinition`, `IEnumTypeDefinition`, etc. |
| **Iterate fields** | `complexType.Fields` | Loop; unwrap `field.Type.NamedType()` to get return type |
| **Unwrap NonNull/List** | `type.NamedType()` extension | Strips wrappers; returns navigable `INamedType` with `.Name` |
| **Root type detection** | `type.IsIntrospectionType`, hardcoded scalar list | Built-in check + manual list |
| **Type closure walk** | Manual BFS | No primitive; use `schema.Types.TryGetType`, `schema.GetPossibleTypes` |
| **Reverse-map building** | `SchemaIndexer` pattern | Walk once; record `field.Type.NamedType() → field coordinate` |
| **SDL printing** | `SchemaFormatter.FormatAsDocument` | Returns immutable `DocumentNode`; can cache per fingerprint |
| **SDL slicing** | `SyntaxRewriter<T>` subclass | Override `RewriteObjectTypeDefinition`, etc.; return `null` to drop |
| **Anchoring hits to roots** | `SchemaIndexSnapshot.ReverseMap` + BFS | Reuse existing reverse map or compute on-demand |
| **DI wiring** | `IRequestExecutor.Schema` + `MapGet` | Inject executor; use schema directly in handler |
| **Embeddings** | `IEmbeddingGenerator<string, Embedding<float>>` | Singleton, batched; shared with existing search |
| **Vector store** | `VectorStore` + namespaced collection | Singleton store, separate collection for slice index |

---

## 10. Files of Particular Relevance

### HotChocolate Framework
- `/graphql-platform/src/HotChocolate/Core/src/Types.Abstractions/ISchemaDefinition.cs` — root schema interface
- `/graphql-platform/src/HotChocolate/Core/src/Types.Abstractions/Serialization/SchemaFormatter.cs` — SDL printer
- `/graphql-platform/src/HotChocolate/Language/src/Language.Visitors/SyntaxRewriter~1.cs` — AST rewriter base
- `/graphql-platform/src/HotChocolate/Core/src/Types/Types/Introspection/Search/SchemaIndexer.cs` — walk pattern + reverse map
- `/graphql-platform/src/HotChocolate/Core/src/Types/Types/Introspection/Search/BM25SearchProvider.cs` — path-to-root BFS

### apidays-singapore Project
- `/src/SemanticSearch/SemanticSchemaSearchProvider.cs` — snapshot + warmup pattern
- `/src/SemanticSearch/SchemaIndexSnapshot.cs` — in-memory maps, `FindPathsToRoot`
- `/src/Gateway/Program.cs` — DI setup, endpoint registration site
- `plan.md` — detailed algorithm and architectural decisions
- `research.md` — full findings from prior deep-dive

