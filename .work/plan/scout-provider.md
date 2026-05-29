# Scout: ISchemaSearchProvider OpenAI Embeddings Implementation

## 1. Provider Contract (Interface & Models)

**File:** `src/HotChocolate/Core/src/Types.Abstractions/ISchemaSearchProvider.cs`

```csharp
public interface ISchemaSearchProvider
{
    // Returns ValueTask (not Task) — must be async but can be sync-completed
    ValueTask<IReadOnlyList<SchemaSearchResult>> SearchAsync(
        string query,
        int first,           // > 0 required (validated)
        string? after,       // opaque cursor, null for page 1
        float? minScore,     // [0.0, 1.0] range, null to skip filtering
        CancellationToken cancellationToken = default);

    // Returns ValueTask — non-blocking
    ValueTask<IReadOnlyList<SchemaCoordinatePath>> GetPathsToRootAsync(
        SchemaCoordinate coordinate,
        CancellationToken cancellationToken = default);
}
```

**File:** `src/HotChocolate/Core/src/Types.Abstractions/SchemaSearchResult.cs`

```csharp
public readonly record struct SchemaSearchResult
{
    public SchemaCoordinate Coordinate { get; }  // The matched schema element
    public float? Score { get; }                 // [0.0, 1.0] or null if unsupported
    public string Cursor { get; }                // Opaque pagination cursor
}
```

**File:** `src/HotChocolate/Core/src/Types.Abstractions/SchemaCoordinatePath.cs`

- `SchemaCoordinate[] segments` (1+ minimum)
- Ordered from element to root type
- `.ToStringArray()` caches string representations with lock

**Exceptions:** (Lines 600-700 of both implementation contexts show thrown exceptions)
- `InvalidSearchCursorException` — malformed or out-of-range cursor
- `SearchQueryTooLargeException` — query exceeds max length (BM25 uses 1024)

---

## 2. BM25 Implementation (Reference Implementation)

### 2.1 BM25SearchProvider.cs — Main Entry Point

**Location:** `src/HotChocolate/Core/src/Types/Types/Introspection/Search/BM25SearchProvider.cs`

**Constructor:**
```csharp
public BM25SearchProvider(ISchemaDefinition schema)
```
- Stores `ISchemaDefinition` for lazy indexing
- No async initialization — index built on first search/path call

**SearchAsync (Lines 33–91):**
1. Validates: query length <= 1024, first > 0, cursor empty check
2. Calls `EnsureIndex()` — double-checked locking (line 184–225)
3. Tokenizes query with `BM25Tokenizer.Tokenize(query)` → `string[]`
4. Calls `data.Index.Search(queryTokens, ct)` → `IReadOnlyList<ScoredDocument>` sorted descending by score
5. **Normalization:** divides all scores by max raw score (first result) to [0, 1]
6. **Pagination:** decodes cursor to offset, filters by minScore, encodes next cursor as base64(int32 offset)
7. Returns `List<SchemaSearchResult>` (normalized score, opaque cursor)

**GetPathsToRootAsync (Lines 94–105):**
1. Calls `EnsureIndex()`
2. BFS from target coordinate to root type using reverse map (dict: typeName → referencing fields)
3. Returns up to 5 paths, sorted by length (shortest first)

**EnsureIndex (Lines 183–225):**
- Volatile `_searchData` + object `_syncRoot` (double-checked lock pattern)
- Calls static `SchemaIndexer.Index(_schema)` → documents + reverse map
- Builds `BM25Index.Build(documents)` → inverted index
- Extracts root type names (Query, Mutation, Subscription)
- **No cancellation token** — index is built synchronously on first search

### 2.2 SchemaIndexer.cs — Schema Walking

**Location:** `src/HotChocolate/Core/src/Types/Types/Introspection/Search/SchemaIndexer.cs`

**Static method:**
```csharp
public static SchemaIndexResult Index(ISchemaDefinition schema)
  → returns (List<BM25Document> documents, Dictionary<string, List<SchemaCoordinate>> reverseMap)
```

**Walk pattern (Lines 19–56):**
1. Iterate `schema.Types` (skips introspection types: `type.IsIntrospectionType`)
2. **Types:** emit `BM25Document(new SchemaCoordinate(name), BuildText(name, description))`
3. **Complex types (Objects/Interfaces):**
   - Emit each field (skip `field.IsIntrospectionField`)
   - Build reverse adjacency: `reverseMap[returnTypeName].Add(new SchemaCoordinate(typeName, fieldName))`
4. **Enum types:** emit each value as `SchemaCoordinate(enumName, valueName)`
5. **Input object types:** emit each input field as `SchemaCoordinate(inputName, fieldName)`
6. **Directives:** NOT indexed (line 53 comment: "no fetch path")

**Text building:** `string BuildText(string name, string? description)` concatenates "name description"

**Reverse map usage:** enables GetPathsToRootAsync to walk backwards from leaf type to root

### 2.3 BM25Tokenizer.cs — Lexical Analysis

**Location:** `src/HotChocolate/Core/src/Types/Types/Introspection/Search/BM25Tokenizer.cs`

**Static method:**
```csharp
public static string[] Tokenize(string text)
```

**Rules (Lines 30–80):**
1. Split on non-alphanumeric boundaries (e.g., spaces, punctuation)
2. Split on camelCase boundaries: lowercase→uppercase (e.g., "productName" → ["product", "name"])
3. Split on PascalCase boundaries: "XMLParser" → ["xml", "parser"] (line 54–71 logic)
4. Lowercase all tokens
5. Filter out single-character tokens (length <= 1)

**Embedding-specific note:** An embeddings provider could skip or simplify this, embedding full name+description instead.

### 2.4 BM25Document.cs & BM25Index.cs

**BM25Document.cs (Lines 1–10):**
```csharp
internal readonly record struct BM25Document(
    SchemaCoordinate Coordinate,
    string Text);
```

**BM25Index.cs public surface (Lines 10–50):**
- `int DocumentCount { get; }`
- `SchemaCoordinate GetCoordinate(int documentId)`
- `static BM25Index Build(IReadOnlyList<BM25Document> documents)` — builds inverted index
- `IReadOnlyList<ScoredDocument> Search(string[] queryTokens, CancellationToken ct)`
  - Returns documents by raw BM25 score, sorted descending
  - Uses ArrayPool<float> for score accumulation
  - K1=1.2, B=0.75 (standard BM25 constants)

---

## 3. Dependency Injection Patterns

### 3.1 Core Framework Registration

**File:** `src/HotChocolate/Core/src/Types/SchemaBuilder.Setup.cs` (Lines 608–613)

```csharp
services.TryAddSingleton<ISchemaSearchProvider>(
    static sp =>
    {
        var schema = sp.GetRequiredService<ISchemaDefinition>();
        return new BM25SearchProvider(schema);
    });
```

- Uses `TryAddSingleton` (allows override)
- Injects `ISchemaDefinition` (always available in schema build)
- **No async initialization:** index built on first call

### 3.2 Fusion Registration (Optional)

**File:** `src/HotChocolate/Fusion/src/Fusion.Execution/Execution/FusionRequestExecutorManager.cs` (Lines 411–416)

```csharp
if (options.EnableSemanticIntrospection)
{
    services.TryAddSingleton<ISchemaSearchProvider>(
        static sp => new HotChocolate.Types.Introspection.BM25SearchProvider(
            sp.GetRequiredService<ISchemaDefinition>()));
}
```

- Conditional: only registers if `EnableSemanticIntrospection` option is true
- Same pattern: inject `ISchemaDefinition`, instantiate provider
- **Schema context note:** `FusionSchemaDefinition` is registered before this (line 405)

**Key insight:** No framework-provided async initialization or caching beyond double-checked lock in SearchAsync/GetPathsToRootAsync.

---

## 4. Schema Access & Type Hierarchy

**ISchemaDefinition (src/HotChocolate/Core/src/Types.Abstractions/ISchemaDefinition.cs, lines 13–80):**

```csharp
public interface ISchemaDefinition
{
    IServiceProvider Services { get; }
    IObjectTypeDefinition QueryType { get; }
    IObjectTypeDefinition? MutationType { get; }
    IObjectTypeDefinition? SubscriptionType { get; }
    IReadOnlyTypeDefinitionCollection Types { get; }  // All types including scalars
    IReadOnlyDirectiveDefinitionCollection DirectiveDefinitions { get; }
    IObjectTypeDefinition GetOperationType(OperationType operation);
    bool TryGetOperationType(OperationType operation, [NotNullWhen(true)] out IObjectTypeDefinition? type);
    // ... (INameProvider, IDescriptionProvider, IFeatureProvider, etc.)
}
```

**Available to custom providers:**
- Direct iteration: `foreach (var type in schema.Types)`
- Type narrowing: `IComplexTypeDefinition`, `IEnumTypeDefinition`, `IInputObjectTypeDefinition`, `IScalarTypeDefinition`
- Fields via `IComplexTypeDefinition.Fields`
- `type.IsIntrospectionType` predicate
- `field.IsIntrospectionField` predicate
- `field.Type.NamedType()` to unwrap wrappers (NonNull, List)

**No ISchemaAccessor pattern found** — providers directly inject `ISchemaDefinition`.

---

## 5. Existing Storage/Persistence

**SQLite usage in platform:**
- Only in StrawberryShake client persistence layer: `/src/StrawberryShake/Client/src/Persistence.SQLite/`
- Project references: `Microsoft.Data.Sqlite.Core` only
- **No sqlite-vec or vector-specific packages** currently in the repo

**Implications:**
- Freedom to add `sqlite-vec` or `Microsoft.Data.Sqlite` without version conflicts
- Can choose SQLite as persistence backend without framework reluctance
- Vector search libraries (e.g., SqliteVec, sqlc-net) not yet integrated

---

## 6. Test Conventions & Schema Setup

**File:** `src/HotChocolate/Core/test/Types.Tests/Types/Introspection/Search/BM25SearchProviderTests.cs`

**Test class structure:**
- XUnit `public class BM25SearchProviderTests`
- Arrange/Act/Assert comment blocks (lines 8–21)
- Private test schema builder: `CreateTestSchema()` (lines 256–274)
  - Uses `SchemaBuilder.New()` fluent API
  - Defines Query type with field returning `ProductType`
  - Adds related types: `CategoryType`, `ProductStatusType`
  - Sets `o.StrictValidation = false`; `o.EnableSemanticIntrospection = false` (important for BM25-only testing)
  - Calls `.Create()` to build `Schema` instance

**Test patterns:**
- Direct instantiation: `var provider = new BM25SearchProvider(schema)` (no DI)
- Awaiting ValueTask: `.AsTask()` helper (line 47)
- Score normalization assertions: first result should be 1.0f (line 89)
- Pagination with cursor (lines 110–128)
- Concurrent calls for thread-safety (lines 149–167)
- PathsToRoot tests verify BFS ordering (lines 220–234)

**Key conventions:**
- Method names: `SearchAsync_Should_<behavior>_When_<condition>`
- Parameterized search: `await provider.SearchAsync(query, first: 10, after: null, minScore: null)`
- Default CancellationToken used (no token passed in tests)

---

## 7. Implementation Checklist for Embeddings Provider

**Must implement:**
1. `SearchAsync(query, first, after, minScore, ct)` returning `ValueTask<IReadOnlyList<SchemaSearchResult>>`
2. `GetPathsToRootAsync(coordinate, ct)` returning `ValueTask<IReadOnlyList<SchemaCoordinatePath>>`
3. Throw `InvalidSearchCursorException` on malformed cursor
4. Throw `SearchQueryTooLargeException` if needed (BM25 limit: 1024)
5. Normalize scores to [0, 1] or null
6. Support pagination via opaque cursor encoding (BM25 uses base64(int32 offset))
7. Sort results by score descending

**Can reuse:**
- `SchemaIndexer.Index()` static method for schema walk (or duplicate walk logic)
- Cursor encoding/decoding pattern (or own scheme)
- Test schema setup pattern from `BM25SearchProviderTests`

**Must differ from BM25:**
- Tokenizer: send full "name description" text to embedding model (no BM25 tokenization)
- Index building: async OpenAI API calls (embed text, store vectors in SQLite)
- Scoring: vector similarity (cosine) instead of BM25 formula
- Path finding: reuse BM25's reverse adjacency map + BFS logic

---

## 8. File Locations Summary

| File | Purpose |
|------|---------|
| `src/HotChocolate/Core/src/Types.Abstractions/ISchemaSearchProvider.cs` | Interface contract (ValueTask, cancellation tokens) |
| `src/HotChocolate/Core/src/Types.Abstractions/SchemaSearchResult.cs` | Search result struct (Coordinate, Score, Cursor) |
| `src/HotChocolate/Core/src/Types.Abstractions/SchemaCoordinatePath.cs` | Path struct for GetPathsToRootAsync |
| `src/HotChocolate/Core/src/Types/Types/Introspection/Search/BM25SearchProvider.cs` | Reference implementation (lazy index, double-checked lock) |
| `src/HotChocolate/Core/src/Types/Types/Introspection/Search/SchemaIndexer.cs` | Schema walk logic |
| `src/HotChocolate/Core/src/Types/Types/Introspection/Search/BM25Tokenizer.cs` | Tokenization (camelCase/PascalCase splitting) |
| `src/HotChocolate/Core/src/Types/Types/Introspection/Search/BM25Index.cs` | Inverted index, BM25 scoring, Search() method |
| `src/HotChocolate/Core/src/Types/SchemaBuilder.Setup.cs:608–613` | Core framework DI registration |
| `src/HotChocolate/Fusion/src/Fusion.Execution/Execution/FusionRequestExecutorManager.cs:411–416` | Fusion DI registration (optional) |
| `src/HotChocolate/Core/test/Types.Tests/Types/Introspection/Search/BM25SearchProviderTests.cs` | Test conventions & schema setup |

