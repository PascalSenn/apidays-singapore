# Semantic Introspection: Search & Indexing

## Overview

The semantic introspection search system is built on **BM25 full-text search** and consists of four main layers:
1. **SchemaIndexer** — converts schema definitions into indexed documents
2. **BM25Tokenizer** — normalizes text (handles camelCase/PascalCase, lowercasing)
3. **BM25Index** — inverted index with BM25 scoring
4. **BM25SearchProvider** — exposes ISchemaSearchProvider interface and wires into GraphQL

---

## 1. What Gets Indexed

### Indexed Types
- **Object types** (including Query, Mutation, Subscription root types)
- **Interface types** and their fields
- **Enum types** and their values
- **Input object types** and their fields
- **Scalar types**

### Excluded from Indexing
- **Introspection types** (names starting with `__`) — skipped at SchemaIndexer:27-28
- **Introspection fields** (e.g., `__typename`) — skipped at SchemaIndexer:67-68
- **Directive definitions** — explicitly not indexed (SchemaIndexer:106, comment: "directives have no fetch path and are excluded from search")

### Document Content

Each indexed element is paired with **searchable text** built from:
- **Field/Type name** (e.g., `productName`, `Product`)
- **Field/Type description** (if provided)

Example from SchemaIndexer:113-121:
```csharp
private static string BuildText(string name, string? description)
{
    if (string.IsNullOrEmpty(description))
    {
        return name;
    }
    
    return string.Concat(name, " ", description);
}
```

Test example (SchemaIndexerTests:152-170):
- Input: Field `product` with description `"Gets a product by ID"`
- Document text: `"product Gets a product by ID"`
- Both parts are tokenized and searchable

### Indexed Elements Structure

Each indexed element is represented as a `BM25Document` with:
- **Coordinate**: `SchemaCoordinate` — uniquely identifies the element (type name + optional field name)
- **Text**: concatenated name + description

Examples:
- Type-level: `new SchemaCoordinate("Product")` 
- Field-level: `new SchemaCoordinate("Product", "name")`
- Enum value: `new SchemaCoordinate("Status", "ACTIVE")`
- Input field: `new SchemaCoordinate("ProductFilterInput", "name")`

---

## 2. BM25 Implementation Details

### Algorithm Parameters

From BM25Index:12-13:
```csharp
private const float K1 = 1.2f;
private const float B = 0.75f;
```

**k1 = 1.2**: Controls term frequency saturation. Higher values amplify the impact of term frequency, but diminish returns beyond ~2.0. 1.2 is the standard default.

**b = 0.75**: Controls document length normalization (0.0 = no normalization, 1.0 = full normalization). 0.75 is the standard.

### Scoring Formula

From BM25Index:156-166:
```csharp
// IDF = ln((N - df + 0.5) / (df + 0.5) + 1)
var df = postings.Length;  // document frequency (how many docs contain this term)
var idf = MathF.Log(((_documentCount - df + 0.5f) / (df + 0.5f)) + 1f);

foreach (var posting in postings)
{
    var tf = posting.TermFrequency;  // term frequency in this document
    var documentLength = _documentLengths[posting.DocumentId];
    var numerator = tf * (K1 + 1f);
    var denominator = tf + K1 * (1f - B + B * (documentLength / _averageDocumentLength));
    scores[posting.DocumentId] += idf * (numerator / denominator);
}
```

**IDF (Inverse Document Frequency)**:
- High when a term appears in few documents (rarer = more relevant)
- Formula: `ln((N - df + 0.5) / (df + 0.5) + 1)`
- The 0.5 smoothing prevents zero division and extreme values

**TF component**:
- Numerator: `tf * (k1 + 1)` — accounts for term frequency
- Denominator: `tf + k1 * (1 - b + b * (dl / avgdl))` — applies k1 and length normalization
- Result is multiplied by IDF to get the final score contribution

### Scoring Workflow

1. **Index building** (BM25Index:60-116):
   - For each document, tokenize its text and count term frequencies
   - Build inverted index: `term → [(docId, tf), ...]`
   - Store document lengths and compute average document length

2. **Search** (BM25Index:131-190):
   - For each query token, look up postings in inverted index
   - For each posting, compute BM25 score and accumulate into per-document scores
   - Collect documents with non-zero scores and sort by score descending

3. **Normalization** (BM25SearchProvider:62-87):
   - Divide all scores by the maximum raw score to normalize to [0, 1]
   - Filter by `minScore` threshold if provided
   - Encode cursor for pagination

---

## 3. GraphQL Surface

### Query Field

**Location**: Added to `__Schema` introspection type via `IntrospectionFields:71-142`

**Field signature** (IntrospectionFields:71-81):
```csharp
internal static ObjectFieldConfiguration CreateSearchField(IDescriptorContext context)
{
    var descriptor = ObjectFieldDescriptor.New(context, IntrospectionFieldNames.Search);
    
    descriptor
        .Argument("query", a => a.Type<NonNullType<StringType>>())
        .Argument("first", a => a.Type<NonNullType<IntType>>().DefaultValue(10))
        .Argument("after", a => a.Type<StringType>())
        .Argument("min_score", a => a.Type<FloatType>())
        .Type<NonNullType<ListType<NonNullType<__SearchResult>>>>()
        .Resolve(Resolve);
    // ...
}
```

### Arguments

| Argument | Type | Default | Notes |
|----------|------|---------|-------|
| `query` | String! | — | Search query string (max 1024 chars; IntrospectionFields:43) |
| `first` | Int! | 10 | Max results (must be > 0 and ≤ 150; IntrospectionFields:10, 100-114) |
| `after` | String | null | Opaque pagination cursor |
| `min_score` | Float | null | Minimum relevance score [0.0, 1.0] |

### Result Type (`__SearchResult`)

From `__SearchResult.cs`:11-48:

```csharp
Fields =
{
    new(Names.Cursor,
        "An opaque cursor for pagination.",
        nonNullStringType,
        pureResolver: Resolvers.Cursor),
    new(Names.Coordinate,
        "The schema coordinate of the matched element.",
        nonNullStringType,
        pureResolver: Resolvers.Coordinate),
    new(Names.Definition,
        "The matched schema definition.",
        nonNullSchemaDefinitionType,
        pureResolver: Resolvers.Definition),
    new(Names.PathsToRoot,
        "Paths from this element to a root type, each as a list of schema coordinates.",
        nonNullStringListListType,
        resolver: Resolvers.PathsToRootAsync),
    new(Names.Score,
        "The relevance score of the match, or null if scoring is not supported.",
        floatType,
        pureResolver: Resolvers.Score)
};
```

### Query Example

From BM25SearchProviderTests:256-275 (test schema):
```graphql
{
  __schema {
    search(query: "product", first: 10) {
      cursor
      coordinate
      score
      definition {
        # __SchemaDefinition type fields...
      }
      pathsToRoot
    }
  }
}
```

Expected result for `query: "product"` against test schema:
- Matches: `Query.product` field, `Product` type, `Product.name` field, etc.
- Scores normalized to [0, 1], with top match = 1.0
- Results ordered by score descending

### Error Handling

From IntrospectionFields:100-138:

| Condition | Error |
|-----------|-------|
| `first <= 0` | `ArgumentOutOfRangeException` → GraphQL error: "The `first` argument must be greater than zero." |
| `first > 150` | GraphQL error: "The `first` argument must not exceed 150." |
| `query` length > 1024 | `SearchQueryTooLargeException` → GraphQL error: "The search query exceeds the maximum allowed length." |
| Invalid `after` cursor | `InvalidSearchCursorException` → GraphQL error: "The value of `after` is not a valid cursor." |

---

## 4. Tokenization & Normalization

### Tokenizer Behavior

From `BM25Tokenizer:20-81`:

**Key rules**:
1. **Non-alphanumeric boundaries**: Any non-letter/digit character (space, underscore, hyphen, etc.) triggers token emission
2. **camelCase splitting**: Transition from lowercase to uppercase (e.g., `productName` → `["product", "name"]`)
3. **PascalCase splitting**: Uppercase run followed by uppercase+lowercase (e.g., `XMLParser` → `["xml", "parser"]`)
4. **Lowercasing**: All tokens converted to lowercase via `ToLowerInvariant()`
5. **Single-char filtering**: Tokens with length ≤ 1 are dropped

### Test Examples

From BM25TokenizerTests:

| Input | Tokens | Notes |
|-------|--------|-------|
| `"Product"` | `["product"]` | Simple lowercasing |
| `"productName"` | `["product", "name"]` | camelCase split |
| `"ProductName"` | `["product", "name"]` | PascalCase split |
| `"get_product-info"` | `["get", "product", "info"]` | Multiple separators |
| `"XMLParser"` | `["xml", "parser"]` | Acronym boundary detection |
| `"ID"` | `["id"]` | All uppercase (2+ chars kept) |
| `"getProductNameById"` | `["get", "product", "name", "by", "id"]` | Cascading camelCase |
| `"The product name field"` | `["the", "product", "name", "field"]` | Description text |
| `"a product b"` | `["product"]` | Single-char tokens filtered |

### Stemming

**NOT implemented**. The tokenizer does not perform stemming. Search relies on exact token matches after normalization.

---

## 5. Integration: How It Wires Into Introspection

### Registration Flow

1. **BM25SearchProvider instantiation** (BM25SearchProvider:26-30):
   - Takes `ISchemaDefinition` as constructor argument
   - Implements `ISchemaSearchProvider` interface
   - Lazy-builds index on first search (thread-safe double-checked lock at :183-225)

2. **Service registration** (referenced in IntrospectionFields:88):
   - `ISchemaSearchProvider` instance is retrieved from `ctx.Schema.Services`
   - Typically registered during schema build in `SchemaBuilder.Setup.cs`

3. **Field resolver** (IntrospectionFields:86-138):
   - Resolver extracts arguments: `query`, `first`, `after`, `min_score`
   - Calls `provider.SearchAsync(query, first, after, minScore, ctx.RequestAborted)`
   - Returns `IReadOnlyList<SchemaSearchResult>`

### Index Building (Lazy Initialization)

From BM25SearchProvider:183-225:
```csharp
private SearchData EnsureIndex()
{
    if (_searchData is not null)
    {
        return _searchData;  // Already built
    }
    
    lock (_syncRoot)
    {
        if (_searchData is not null)
        {
            return _searchData;  // Another thread built it
        }
        
        var (documents, reverseMap) = Index(_schema);  // Call SchemaIndexer
        var index = BM25Index.Build(documents);         // Build inverted index
        
        var rootTypeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            _schema.QueryType.Name
        };
        
        if (_schema.MutationType is not null)
        {
            rootTypeNames.Add(_schema.MutationType.Name);
        }
        
        if (_schema.SubscriptionType is not null)
        {
            rootTypeNames.Add(_schema.SubscriptionType.Name);
        }
        
        _searchData = new SearchData(index, reverseMap.ToFrozenDictionary(...), rootTypeNames.ToFrozenSet(...));
        return _searchData;
    }
}
```

### Reverse Adjacency Map

**Purpose**: For `GetPathsToRootAsync` — trace which fields/types reference a given type.

**Built during indexing** (SchemaIndexer:59-86):
```csharp
private static void IndexComplexTypeFields(
    IComplexTypeDefinition complexType,
    List<BM25Document> documents,
    Dictionary<string, List<SchemaCoordinate>> reverseMap)
{
    foreach (var field in complexType.Fields)
    {
        // ...
        var returnType = field.Type.NamedType();
        
        if (!reverseMap.TryGetValue(returnType.Name, out var references))
        {
            references = [];
            reverseMap[returnType.Name] = references;
        }
        
        references.Add(new SchemaCoordinate(complexType.Name, field.Name));
    }
}
```

Example:
- If `Query.product` returns `Product`, reverse map stores: `"Product" → [Query.product]`
- Used by `FindPathsToRoot` (BM25SearchProvider:107-181) to walk backwards from a type to root

### Path-to-Root Resolution

From BM25SearchProvider:107-181:

**Algorithm**: BFS from a given coordinate's type, following reverse references (fields that return this type), until reaching a root type (Query, Mutation, Subscription).

**Key behavior**:
- Returns shortest paths first (sorted by length at line 102)
- Returns up to 5 paths by default (MaxPaths = 5, line 14)
- For field coordinates (e.g., `Product.name`), appends the field to the path
- For type coordinates (e.g., `Product`), returns empty if already a root type

Example: Query path to `Product.name`:
- Start at type `Product`
- BFS finds reverse reference: `Query.product` (returns Product)
- Path: `[Query.product, Product.name]`

---

## 6. Request/Response Shapes

### Full Request Example

```graphql
query SearchProducts {
  __schema {
    search(
      query: "product"
      first: 5
      min_score: 0.3
    ) {
      cursor
      coordinate
      score
      pathsToRoot
      definition {
        __typename
        ... on __Type {
          name
          kind
          description
        }
        ... on __Field {
          name
          type {
            name
          }
        }
      }
    }
  }
}
```

### Response Example

```json
{
  "data": {
    "__schema": {
      "search": [
        {
          "cursor": "AAAAAAA=",
          "coordinate": "Query.product",
          "score": 1.0,
          "pathsToRoot": [["Query.product"]],
          "definition": {
            "__typename": "__Field",
            "name": "product",
            "type": {
              "name": "Product"
            }
          }
        },
        {
          "cursor": "AAAAAQE=",
          "coordinate": "Product",
          "score": 0.85,
          "pathsToRoot": [["Query.product"]],
          "definition": {
            "__typename": "__Type",
            "name": "Product",
            "kind": "OBJECT",
            "description": "A product in the store"
          }
        }
      ]
    }
  }
}
```

### Pagination

Cursor format (BM25SearchProvider:227-228):
```csharp
private static string EncodeCursor(int offset)
    => Convert.ToBase64String(BitConverter.GetBytes(offset));
```

- Cursor is Base64-encoded offset into results
- Decoding validates offset is within result count (line 250)

**Pagination example**:
```graphql
{
  __schema {
    search(query: "product", first: 1) {
      cursor
      coordinate
    }
  }
}
```
Returns 1 result with cursor. Next request:
```graphql
{
  __schema {
    search(query: "product", first: 1, after: "<cursor>") {
      cursor
      coordinate
    }
  }
}
```

---

## 7. Thread Safety & Lazy Initialization

**Index is lazily built** on first `SearchAsync` call using double-checked locking (BM25SearchProvider:183-225):
- First check (line 185): unsynchronized read of `_searchData`
- Lock acquired if null
- Second check (line 192): synchronized read to handle race condition
- Index built once and cached in `volatile` field

**Concurrent search calls**: All subsequent calls see the cached `_searchData`, so searches are thread-safe.

---

## 8. Key Files & Line References

| File | Purpose | Key Lines |
|------|---------|-----------|
| `SchemaIndexer.cs` | Walks schema and produces BM25Document list + reverse map | 19-56 (Index method), 113-121 (BuildText) |
| `BM25Tokenizer.cs` | Normalizes text (camelCase splitting, lowercasing) | 20-81 (Tokenize) |
| `BM25Document.cs` | Document value type (Coordinate + Text) | 7-9 |
| `BM25Index.cs` | Inverted index, BM25 scoring | 12-13 (K1, B), 156-166 (scoring formula) |
| `BM25SearchProvider.cs` | Exposes ISchemaSearchProvider, lazy index build, path-to-root | 33-91 (SearchAsync), 107-181 (FindPathsToRoot) |
| `IntrospectionFields.cs` | GraphQL field setup, resolver | 71-142 (CreateSearchField) |
| `__SearchResult.cs` | GraphQL result type definition | 11-48 (Fields) |
| `ISchemaSearchProvider.cs` | Interface definition | 8-65 |
| `SchemaSearchResult.cs` | Public result struct | 6-46 |
