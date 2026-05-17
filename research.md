# Semantic Introspection Provider — HotChocolate / graphql-platform

Repo: `/Users/pascalsenn/kot/graphql-platform` (origin `ChilliCream/graphql-platform`)

This document consolidates findings from three parallel research streams: architecture, search/indexing, and end-user usage. Individual deep-dives remain in `.work/research/`.

## 1. What it is

Two new introspection fields injected onto the root `Query` type, alongside the standard `__schema` / `__type`:

```graphql
__search(query: String!, first: Int! = 10, after: String, min_score: Float): [__SearchResult!]!
__definitions(coordinates: [String!]!): [__SchemaDefinition!]!
```

with supporting types:

```graphql
type __SearchResult {
  cursor: String!
  coordinate: String!
  definition: __SchemaDefinition!
  pathsToRoot: [[String!]!]!
  score: Float
}

union __SchemaDefinition = __Type | __Field | __InputValue | __EnumValue | __Directive
```

`__search` is a BM25 full-text search over schema names+descriptions; `__definitions` is a batched coordinate-based lookup (e.g. `"User.email"`, `"OrderStatus.PENDING"`). Together they're the schema-aware surface AI agents/clients use to discover what to query without pulling the entire `__schema`.

## 2. Architecture (two layers)

### Core layer — `HotChocolate.Types`

| File | Role |
|---|---|
| `Core/src/Types/SchemaOptions.cs:116` | `EnableSemanticIntrospection` flag — **default `true`** |
| `Core/src/Types/Types/Introspection/IntrospectionTypeInterceptor.cs` | Type interceptor (position `uint.MaxValue - 200`) that conditionally appends `__search` and `__definitions` to the Query type's field list in `OnBeforeCompleteTypes()` |
| `Core/src/Types/Types/Introspection/IntrospectionFields.cs:71-197` | `CreateSearchField` / `CreateDefinitionsField` — arg & resolver wiring |
| `Core/src/Types.Abstractions/ISchemaSearchProvider.cs` | `SearchAsync(query, first, after, minScore)` + `GetPathsToRootAsync(coordinate)` |
| `Core/src/Types.Abstractions/SchemaSearchResult.cs` | `(Coordinate, Score, Cursor)` record struct |
| `Core/src/Types/SchemaBuilder.Setup.cs:608-613` | Default `BM25SearchProvider` registered as singleton via `TryAddSingleton<ISchemaSearchProvider>` — overridable |

Standard introspection (`__schema`, `__type`, `__typename`) is always injected; the two semantic fields are injected only when `EnableSemanticIntrospection` is true. When core introspection is globally disabled, semantic is also disabled regardless of this flag.

### Fusion layer — `HotChocolate.Fusion`

Fusion has its own execution model (`ITypeResolverInterceptor` / `FieldContext`) so it re-implements the same surface rather than reusing Core's resolvers.

| File | Role |
|---|---|
| `Fusion/src/Fusion.Execution.Types/FusionSchemaOptions.cs` | Mirrors `EnableSemanticIntrospection` for composite schemas |
| `Fusion/src/Fusion.Execution.Types/Completion/SemanticIntrospectionSchema.cs` | Inlined SDL for `__SearchResult` and `__SchemaDefinition` union, parsed once |
| `Fusion/src/Fusion.Execution.Types/Completion/CompositeSchemaBuilder.cs:74-79, 288-401` | Conditionally concatenates `SemanticIntrospectionSchema.Document.Definitions` into the composite document and inserts the two fields into the Query type with their argument definitions |
| `Fusion/src/Fusion.Execution/Execution/Introspection/Query.cs` | Resolver interceptor — dispatches `__schema`, `__type`, `__search`, `__definitions` (last two guarded by the flag). `SearchAsync` is async; `Definitions` is sync |
| `Fusion/src/Fusion.Execution/Execution/Introspection/__SearchResult.cs` | Field resolvers for `cursor`, `coordinate`, `definition`, `pathsToRoot` (async, calls `provider.GetPathsToRootAsync`), `score` |
| `Fusion/src/Fusion.Execution/Execution/Introspection/SchemaDefinitionTypeResolver.cs` | Maps runtime member objects → concrete object type name: `ITypeDefinition→__Type`, `IOutputFieldDefinition→__Field`, `IInputValueDefinition→__InputValue`, `IEnumValue→__EnumValue`, `IDirectiveDefinition→__Directive`. This is the union resolver. |
| `Fusion/src/Fusion.Execution/Execution/FusionRequestExecutorManager.cs:411-416` | Registers `BM25SearchProvider` as singleton when the flag is on |

### Request lifecycle (Fusion path)

```
GraphQL { __search(query: "user", first: 10) { coordinate score pathsToRoot definition { ... } } }
  │
  ├─ Query.OnApplyResolver("__search") → AsyncResolveFieldValue(SearchAsync)
  │
  ├─ SearchAsync:
  │    • get ISchemaSearchProvider from DI; if null → empty list
  │    • parse args, validate first ∈ (0, 150]
  │    • provider.SearchAsync(query, first, after, minScore) → IReadOnlyList<SchemaSearchResult>
  │    • map InvalidSearchCursorException / SearchQueryTooLargeException → GraphQL errors
  │    • write each SchemaSearchResult as an object value (runtime parent)
  │
  └─ __SearchResult resolvers per field:
       • cursor / coordinate / score   → pure value reads from parent struct
       • definition                    → SchemaDefinitionTypeResolver picks concrete union type, attaches member
       • pathsToRoot                   → async provider.GetPathsToRootAsync(coordinate)
```

`__definitions` is simpler: parse each coordinate via `SchemaCoordinate.TryParse`, look up via `Schema.TryGetMember`, error on unknown, write each member with its resolved concrete union type.

## 3. The default provider — BM25

Files in `Core/src/Types/Types/Introspection/Search/`: `SchemaIndexer`, `BM25Tokenizer`, `BM25Document`, `BM25Index`, `BM25SearchProvider`.

### What gets indexed

Walking the schema, the indexer emits one `BM25Document` per:
- Object / interface / input / enum / scalar **type**
- Each output **field** on object & interface types
- Each input **field**
- Each **enum value**

Skipped: introspection types (`__`-prefixed), introspection fields, **directives** (no fetch path — explicit code comment: "directives have no fetch path and are excluded from search"). Each document's searchable text is `name + " " + description` (just `name` if no description). Identifier is a `SchemaCoordinate` (e.g. `Product`, `Product.name`, `OrderStatus.ACTIVE`).

### Tokenization (`BM25Tokenizer`)

Order matters here. The tokenizer:
1. Splits on any non-letter/non-digit boundary (space, `_`, `-`, etc.)
2. Splits on camelCase boundaries (`productName` → `product`, `name`)
3. Detects acronym boundaries — `XMLParser` → `xml`, `parser`
4. Lowercases via `ToLowerInvariant`
5. **Drops single-character tokens**

**No stemming**. `"products"` and `"product"` are different terms. This is a deliberate simplification; relevance comes from BM25 + the way schema names are typically multi-token.

### Scoring (`BM25Index`)

Standard BM25 with `k1 = 1.2`, `b = 0.75`:

```
idf = ln((N − df + 0.5) / (df + 0.5) + 1)
score += idf · (tf · (k1 + 1)) / (tf + k1 · (1 − b + b · (dl / avg_dl)))
```

Raw scores are then **normalized to [0, 1]** by dividing by the max raw score (`BM25SearchProvider:62-87`). Hence the top-ranked result always has `score: 1.0` in the API. `min_score` filters after normalization. Pagination cursor is a Base64-encoded offset; invalid cursors throw `InvalidSearchCursorException` → GraphQL error. Query length cap is 1024 chars.

### Paths-to-root

Indexed *alongside* the search index: a **reverse adjacency map** `returnTypeName → [coordinates of fields returning it]`. `GetPathsToRootAsync` BFS's from the coordinate's owning type backwards through this map until it hits Query/Mutation/Subscription, returning shortest paths first, capped at 5. For a type coordinate, paths end at the type; for a field coordinate, the field is appended to each path.

Index build is lazy (first `SearchAsync` call), double-checked-locked, then cached.

## 4. Enabling / disabling

```csharp
// Core
builder.AddGraphQL()
    .ModifyOptions(o => o.EnableSemanticIntrospection = true);  // default true

// Fusion
builder.AddGraphQLGateway()
    .ModifyFusionOptions(o => o.EnableSemanticIntrospection = true);

// Custom provider
services.AddSingleton<ISchemaSearchProvider, MyEmbeddingProvider>();  // before schema build
```

When disabled, the fields don't exist on Query at all — querying them yields a normal "field does not exist" validation error with `specifiedBy: graphql spec` extension.

## 5. End-user query examples

### Score-ranked search

```graphql
{ __search(query: "user") { coordinate score } }
```
```json
[
  { "coordinate": "User",             "score": 1.0  },
  { "coordinate": "Query.userByEmail","score": 0.897},
  { "coordinate": "User.name",        "score": 0.712},
  { "coordinate": "User.email",       "score": 0.712},
  { "coordinate": "User.age",         "score": 0.675}
]
```

### Description matching (multi-word)

```graphql
{ __search(query: "email address") { coordinate score } }
```
matches both `User.email` (score 1.0) and `Query.userByEmail` (0.92) — descriptions contribute to scoring.

### Natural-language queries

```graphql
{ __search(query: "How do I look up a user by their email address?") {
    coordinate score definition { ... on __Field { name description } }
  }
}
```
Top hit: `Query.userByEmail` (score 1.0). BM25 + camelCase tokenization is enough that stop-word-ish queries still rank the right field highest because stop words have very low IDF.

### Pagination

```graphql
{ __search(query: "product", first: 1) { cursor coordinate } }     # → cursor "AQAAAA=="
{ __search(query: "product", first: 1, after: "AQAAAA==") { ... }} # → next page
```

### Paths to root (for client UX showing "how to reach this field")

```graphql
{ __search(query: "product name") { coordinate pathsToRoot } }
```
```json
[
  { "coordinate": "Product.name", "pathsToRoot": [["Query.productSearch", "Product.name"]] },
  ...
]
```

### Coordinate batch lookup

```graphql
{ __definitions(coordinates: ["User", "Query.userByEmail", "OrderStatus.PENDING"]) {
    ... on __Type      { name kind fields { name } }
    ... on __Field     { name description args { name } }
    ... on __EnumValue { name description }
  }
}
```

### Limits & errors

| Condition | Error |
|---|---|
| `first <= 0` | "The `first` argument must be greater than zero." |
| `first > 150` | "The `first` argument must not exceed 150." |
| `query` length > 1024 | "The search query exceeds the maximum allowed length." |
| Invalid `after` cursor | "The value of `after` is not a valid cursor." |
| `coordinates.length > 150` | "The `coordinates` argument must not exceed 150 items." |
| Unknown coordinate | "No schema member was found for the coordinate '<x>'." (fails the whole query, partial returns are not supported) |

## 6. Tests

- **`Core/test/Execution.Tests/SemanticIntrospectionTests.cs`** — exercises Core path: pagination, scoring, natural-language queries, pathsToRoot variants across root fields / nested fields / scalars / enums / enum values / root types.
- **`Fusion/test/Fusion.AspNetCore.Tests/SemanticIntrospectionTests.cs`** — same coverage but driven over HTTP through the Fusion gateway. Uses SDL strings and `CreateGatewayAsync()`.
- **`Core/test/Types.Tests/Types/Introspection/Search/SchemaIndexerTests.cs`**, **`BM25SearchProviderTests.cs`**, **`BM25TokenizerTests.cs`** — unit-level coverage of indexing, scoring, and tokenization edge cases (camelCase, acronyms, separators, single-char filtering).

## 7. Notable design decisions

1. **Two fields, one provider.** `__search` and `__definitions` share `ISchemaSearchProvider` but only `__search` actually invokes search logic — `__definitions` is a straight `Schema.TryGetMember` lookup. The provider interface co-locates `GetPathsToRootAsync` because path tracing reuses the same indexer's reverse adjacency map.
2. **Pluggable provider, BM25 default.** `BM25SearchProvider` is registered via `TryAddSingleton`, so consumers can substitute an embedding-based / LLM-backed provider without touching the resolvers or schema. The Fusion gateway has its own `TryAddSingleton` in `FusionRequestExecutorManager` — same pattern.
3. **Default on.** `EnableSemanticIntrospection = true` by default in Core. Fusion option also exists but defaults more conservatively (gated behind composite schema build).
4. **Async pathsToRoot.** Pure field resolvers for `cursor`/`coordinate`/`score` but `pathsToRoot` is async — leaves room for providers to compute graph traversal lazily or remotely (e.g. against a stored index).
5. **Score normalization to [0,1].** API contract is "1.0 = top result for this query". Real BM25 scores aren't bounded; normalization makes `min_score` meaningful to API consumers.
6. **No stemming, deliberate single-char filtering.** Schema identifiers are usually multi-token camelCase — tokenizer leans on that rather than NLP.
7. **Layer duplication is intentional.** Core and Fusion implement resolvers separately because Fusion's execution pipeline (`FieldContext` / `ITypeResolverInterceptor` / runtime-result feature collections) is not interchangeable with Core's `IResolverContext`. SDL and the provider are shared; the resolver glue is not.

## 8. Key file map

```
src/HotChocolate/Core/src/Types/
  SchemaOptions.cs:116                                                  EnableSemanticIntrospection flag
  SchemaBuilder.Setup.cs:608-613                                        BM25 provider registration
  Types/Introspection/
    IntrospectionTypeInterceptor.cs                                     Inject __search / __definitions into Query
    IntrospectionFields.cs:71-197                                       Field configurations + resolvers
    Search/
      SchemaIndexer.cs                                                  Schema walk → BM25Document[] + reverse map
      BM25Tokenizer.cs                                                  camelCase / acronym aware tokenization
      BM25Index.cs                                                      Inverted index + BM25 scoring (k1=1.2, b=0.75)
      BM25SearchProvider.cs                                             ISchemaSearchProvider impl, lazy build, pathsToRoot

src/HotChocolate/Core/src/Types.Abstractions/
  ISchemaSearchProvider.cs                                              Provider interface
  SchemaSearchResult.cs                                                 (Coordinate, Score, Cursor)

src/HotChocolate/Fusion/src/Fusion.Execution.Types/
  FusionSchemaOptions.cs                                                Fusion-side flag
  Completion/SemanticIntrospectionSchema.cs                             SDL: __SearchResult, __SchemaDefinition
  Completion/CompositeSchemaBuilder.cs:74-79, 288-401                   Wire SDL & fields into composite schema

src/HotChocolate/Fusion/src/Fusion.Execution/Execution/
  FusionRequestExecutorManager.cs:411-416                               BM25 provider DI registration
  Introspection/
    Query.cs                                                            Resolver dispatch (__search / __definitions)
    __SearchResult.cs                                                   __SearchResult field resolvers
    SchemaDefinitionTypeResolver.cs                                     Union → concrete type mapping
```

## 9. Deep-dive references

Full citations and verbatim code/snapshot excerpts in:
- `.work/research/architecture.md`
- `.work/research/search-indexer.md`
- `.work/research/usage-and-tests.md`
