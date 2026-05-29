# Endpoint Scout: Existing Semantic Search Index Analysis

**Date:** 2025-05-21  
**Objective:** Inventory what can be REUSED vs. COPY-AND-SIMPLIFY vs. must be NEW for the `/graphql/schema` endpoint (with semantic search + in-memory parent-type traversal).

---

## 1. Existing Architecture Overview

The semantic search system is layered in three tiers:

```
┌─────────────────────────────────────────────────────────┐
│  Gateway / Program.cs (DI Wiring)                       │
│  - AddSemanticSchemaSearch(openAiKey, vectorStore)      │
└────────────────────┬────────────────────────────────────┘
                     │
┌────────────────────▼────────────────────────────────────┐
│  SemanticSchemaSearchProvider (Provider)                │
│  - EnsureIndexAsync() → build fingerprint, chunk, embed │
│  - SearchAsync(query) → vector search → coordinates     │
│  - GetPathsToRootAsync(coord) → BFS over ReverseMap     │
└────┬───────────────────────────────────┬────────────────┘
     │                                   │
     │ Stores snapshot                   │ Reads snapshot
     ▼                                   ▼
┌──────────────────────┐     ┌─────────────────────────┐
│ SchemaIndexSnapshot  │     │ ISchemaSearchProvider   │
│ - Fingerprint        │     │ (interface from HC)     │
│ - ReverseMap         │     │ + GetPathsToRootAsync   │
│ - RootTypeNames      │     │ + SearchAsync           │
│ - Collection (vector)│     └─────────────────────────┘
│ - FrozenOptions      │
└──────────────────────┘

     ▼
┌──────────────────────────────────────────────────────┐
│ VectorStore (Microsoft.Extensions.VectorData)        │
│ - InMemoryVectorStore (in-memory demo impl)          │
│ - Or: custom backends (SQL, Pinecone, etc.)          │
└──────────────────────────────────────────────────────┘
```

---

## 2. Reusable Artifacts (SHARE via DI)

### 2.1 `IEmbeddingGenerator<string, Embedding<float>>`
- **File:** Registered via `OpenAISemanticSearchExtensions.cs:12-39`
- **Purpose:** Wraps OpenAI embedding API (or other backends).
- **Status:** ✅ **REUSE** — The generator itself is a generic abstraction. Both the existing index and the new `/graphql/schema` index can share the same embedding client. This is NOT "reusing the existing index"; it's reusing the embedding service.
- **How:** Inject the same `IEmbeddingGenerator` into the new provider factory.

### 2.2 `VectorStore` Instance
- **File:** Created by `vectorStoreFactory` in `SemanticSchemaSearchExtensions.cs:15-16`
- **Current:** `InMemoryVectorStore()` in `Program.cs:30`
- **Status:** ✅ **SHARE but use different collection names**
  - Existing index uses collection: `hc_embeddings__{dims}` (e.g., `hc_embeddings__1536`)
  - New index should use: `hc_schema_slice__{dims}` or similar
  - The VectorStore is a multi-collection container; both indices live in the same store without collision.
- **How:** Inject the existing `VectorStore` singleton into both providers.

### 2.3 Schema Fingerprinting Logic
- **File:** `/src/SemanticSearch/SchemaFingerprinter.cs`
- **What it does:** `ComputeFingerprint(schema)` → XxHash64 of SDL → `"v1:{hash}"` string
- **Status:** ✅ **REUSE** — Static utility. Call it from the new provider's `EnsureIndexAsync`.

### 2.4 `SemanticSchemaSearchOptions`
- **File:** `/src/SemanticSearch/SemanticSchemaSearchOptions.cs`
- **Fields:** `WarmupFailureMode`, `WarmupTimeout`, `MaxQueryLength`, `ScoreNormalization`, `BatchSize`, `MaxConcurrency`, `Dimensions`
- **Status:** ⚠️ **REUSE as-is OR CREATE NEW** — If the new index has the same embedding dims and batch strategy, share via Options Monitor. If it has different settings (unlikely), create a separate options class.
- **Recommended:** REUSE; both use same OpenAI dims (1536).

---

## 3. Copy-and-Simplify (NEW + ADAPTED)

### 3.1 Chunking Logic → `SchemaSliceIndexer`
- **Current file:** `/src/SemanticSearch/SchemaIndexer.cs:14-593`
- **Status:** 📋 **COPY-AND-SIMPLIFY**
  - The existing `SchemaIndexer.Index()` produces:
    - **Type chunks** (lines 106–129): Type description + members
    - **Field chunks** (lines 131–181): `ParentType.FieldName`, args, return type, parent gloss
    - **Edge chunks** (lines 211–232): Type-to-type graph edges (for context)
  - For the new endpoint, you likely want **only Type and Field chunks** (skip Edge chunks to reduce noise).
  - Keep the same text templates (they're well-tuned).
  - Simplify if needed (e.g., skip edge traversal, remove deprecation warnings from searchable text).
- **Why:** The chunking strategy (what text goes into each embedding) is good; reusing it ensures consistency. But a simpler variant might be faster and cleaner.
- **Action:** Copy `SchemaIndexer.cs` → `SchemaSliceIndexer.cs`; remove `EmitComplexTypeChunks` edge logic, optionally shrink description max-chars.

### 3.2 Vector Search Result Handling → `SchemaSliceSearchResult`
- **Current:** Returns `SchemaSearchResult(SchemaCoordinate, float score, SearchCursor)`
- **New requirement:** Each hit should include:
  - `SchemaCoordinate` (what it hit)
  - `float Score` (search relevance)
  - `string ParentTypeName` (for fast traversal without extra queries)
  - `IReadOnlyList<SchemaCoordinatePath> PathToRoot` (5 shortest paths to a root type, from `GetPathsToRootAsync`)
- **Status:** 📋 **NEW RECORD CLASS** — Create `SchemaSliceSearchResult` record; enrich during search post-processing.
- **How:** In the new provider, after vector search hits are scored, call `GetPathsToRootAsync()` for each hit and hydrate the result (or batch hydrate).

### 3.3 In-Memory Parent-Type Lookup Map
- **Current `SchemaIndexSnapshot.ReverseMap`:**
  - Type `T` → list of field coordinates that reference `T`
  - Used by `FindPathsToRoot()` to walk backward to root.
- **New requirement:** Store a **richer adjacency structure in memory:**
  - `ParentTypeMap: Type → { Children: [Types], FieldRefs: [Coordinates] }`
  - Or simpler: `GetParentType(coordinate)` → direct lookup (instead of reverse search)
- **Status:** 📋 **NEW DATA STRUCTURE** — Add to a new `SchemaSliceIndexSnapshot`:
  - Same ReverseMap as existing (reuse for path traversal)
  - **PLUS** `FrozenDictionary<string, string> ChildToParent` (child type name → parent type name, for fast O(1) parent lookups)
- **How:** Build during `EnsureIndexAsync` by iterating the schema once; freeze it.

---

## 4. Must Be New

### 4.1 `SchemaSliceIndexProvider` Class
- **Purpose:** Parallel to `SemanticSchemaSearchProvider`, but:
  - Uses `SchemaSliceIndexer` (simplified chunker)
  - Stores in a separate collection (`hc_schema_slice__{dims}`)
  - Maintains its own `SchemaSliceIndexSnapshot` with parent-type map
  - Returns `SchemaSliceSearchResult` (rich results with paths + parent)
- **File location:** `/src/SemanticSearch/SchemaSliceIndexProvider.cs` (new)
- **Key methods:**
  - `EnsureIndexAsync(schema, ct)` — index & store
  - `SearchAsync(query, k, ct)` → `IReadOnlyList<SchemaSliceSearchResult>`
  - `GetParentType(coordinate)` → `string?` (fast direct lookup)

### 4.2 `SchemaSliceIndexSnapshot`
- **File:** `/src/SemanticSearch/SchemaSliceIndexSnapshot.cs` (new)
- **Fields:**
  - `Fingerprint`, `Collection`, `FrozenOptions` (same as existing)
  - `ReverseMap` (for path traversal, borrowed from existing)
  - **NEW:** `FrozenDictionary<string, string> ChildToParent` — type name → immediate parent type
  - **NEW:** `FrozenDictionary<string, string> FieldToParent` — `Type.Field` coordinate → parent type name
- **Methods:** Keep path-finding logic (`FindPathsToRoot`) identical to existing.

### 4.3 Warmup Task for New Index
- **File:** `/src/SemanticSearch/SchemaSliceWarmupTask.cs` (new)
- **Reason:** Decouples the two indices. If new index warmup fails, it doesn't break the existing search (and vice versa).
- **Implementation:** Copy `SemanticSearchWarmupTask.cs` → adapt for `SchemaSliceIndexProvider`.

### 4.4 DI Extension for New Index
- **File:** `/src/SemanticSearch/SemanticSchemaSliceExtensions.cs` (new)
- **Purpose:** Register the new provider in the DI container.
- **Similar to:** `SemanticSchemaSearchExtensions.cs:13-51`
- **Usage in `Program.cs`:**
  ```csharp
  builder.Services
    .AddSemanticSchemaSearch(/*existing*/)
    .AddSemanticSchemaSlice(/* use same embedding + vectorstore, different collection + options */);
  ```

### 4.5 GraphQL Endpoint `/graphql/schema`
- **File:** `/src/Gateway/Endpoints/SchemaSliceEndpoint.cs` (new)
- **Inject:** `SchemaSliceIndexProvider` + `IRequestExecutor` (for schema access)
- **Query param:** `?q=...` for semantic search
- **Response:** JSON array of `SchemaSliceSearchResult` (coordinate, score, parent, paths)

---

## 5. Detailed DI Registration Plan

### Current Wiring (Program.cs:23–33)
```csharp
builder
  .Services.AddGraphQLGateway()
  .AddSemanticSchemaSearch(
    openAiKey,
    _ => new InMemoryVectorStore(),
    model: "text-embedding-3-small",
    dimensions: 1536
  );
```

### Proposed New Wiring
```csharp
builder
  .Services.AddGraphQLGateway()
  .AddSemanticSchemaSearch(  // ← existing index
    openAiKey,
    _ => new InMemoryVectorStore(),  // ← SHARED vectorstore
    model: "text-embedding-3-small",
    dimensions: 1536
  )
  .AddSemanticSchemaSlice(   // ← NEW index (new extension method)
    openAiKey,
    _ => vectorStore,  // ← REUSE same instance
    model: "text-embedding-3-small",
    dimensions: 1536
  );
```

**DI Services Registered:**
- **Existing:** `SemanticSchemaSearchProvider`, `SemanticSearchWarmupTask`, `ISchemaSearchProvider`
- **New:** `SchemaSliceIndexProvider`, `SchemaSliceWarmupTask`, `ISchemaSliceSearchProvider` (new interface)

---

## 6. Reuse/Copy/New Inventory

| Artifact | Location | Status | Notes |
|----------|----------|--------|-------|
| `IEmbeddingGenerator` | OpenAI SDK | ✅ SHARE | Same embedding client for both indices |
| `VectorStore` (instance) | `InMemoryVectorStore` | ✅ SHARE | Different collection names prevent collision |
| `SchemaFingerprinter` | `SchemaFingerprinter.cs` | ✅ REUSE | Static utility; call from both providers |
| `SemanticSchemaSearchOptions` | `SemanticSchemaSearchOptions.cs` | ✅ REUSE | Same dims & batch config work for both |
| `SchemaIndexer` (chunking) | `SchemaIndexer.cs` | 📋 COPY→`SchemaSliceIndexer.cs` | Simplify: remove Edge chunks, keep Type/Field |
| `SchemaIndexSnapshot` | `SchemaIndexSnapshot.cs` | 📋 COPY→`SchemaSliceIndexSnapshot.cs` | Add `ChildToParent`, `FieldToParent` maps |
| `SemanticSearchWarmupTask` | `SemanticSearchWarmupTask.cs` | 📋 COPY→`SchemaSliceWarmupTask.cs` | Decouple index failures |
| `SemanticSchemaSearchExtensions` | `SemanticSchemaSearchExtensions.cs` | 📋 COPY→`SemanticSchemaSliceExtensions.cs` | New DI registration |
| `SchemaSearchResult` | (HC type) | 📋 NEW→`SchemaSliceSearchResult` | Add parent, paths |
| `SchemaSliceIndexProvider` | **NEW** | 📋 NEW | Main new provider class |
| `ISchemaSliceSearchProvider` | **NEW** | 📋 NEW | Interface for provider |
| `/graphql/schema` endpoint | **NEW** | 📋 NEW | HTTP endpoint handler |

---

## 7. Wiring Diagram: Existing + New Side-by-Side

```
┌─────────────────────────────────────────────────────────────────┐
│  Program.cs (Startup)                                           │
│  - VectorStore singleton (InMemoryVectorStore)                  │
│  - IEmbeddingGenerator singleton (OpenAI)                        │
└─────┬───────────────────────────────────────────────────────────┘
      │
      ├──────────────────────────────────────────┬─────────────────────────────────┐
      │                                          │                               │
      ▼                                          ▼                               ▼
┌──────────────────────────┐        ┌──────────────────────────┐    ┌─────────────────────┐
│ EXISTING: Schema Search  │        │ NEW: Schema Slice Search │    │ Shared Services     │
├──────────────────────────┤        ├──────────────────────────┤    ├─────────────────────┤
│ SchemaSearchProvider     │        │ SchemaSliceIndexProvider │    │ IEmbeddingGenerator │
│ ├─ SearchAsync()        │        │ ├─ SearchAsync()         │    │ VectorStore         │
│ └─ GetPathsToRootAsync() │        │ ├─ GetParentType()      │    │ SchemaFingerprinter │
│ SchemaIndexer           │        │ SchemaSliceIndexer       │    └─────────────────────┘
│ SchemaIndexSnapshot     │        │ SchemaSliceIndexSnapshot │
│ VectorCollection:       │        │ VectorCollection:        │
│   "hc_embeddings__1536" │        │   "hc_schema_slice_1536" │
└──────────────────────────┘        └──────────────────────────┘
      │                                   │
      │ [Used by HC internals]            │ [Used by /graphql/schema endpoint]
      │                                   │
      ▼                                   ▼
┌──────────────────────────┐        ┌──────────────────────────┐
│ BM25 Search Integration  │        │ /graphql/schema Endpoint │
│ (fallback if warm fails) │        │ ├─ query: semantic search│
│                          │        │ ├─ response: coordinate  │
│                          │        │ │   + parent type        │
│                          │        │ │   + paths to root      │
│                          │        │ │   + score              │
│                          │        │ └─ fast O(1) parent ✓    │
└──────────────────────────┘        └──────────────────────────┘
```

---

## 8. Key Implementation Notes

### Parent-Type Lookup Speed
The user wants **fast traversal** without extra queries. Two approaches:

1. **Direct Map (Recommended):** `FrozenDictionary<string, string>` mapping `Type.Field` → `ParentTypeName`
   - Built once during `EnsureIndexAsync` by walking the schema
   - O(1) lookup
   - No BFS needed for immediate parent

2. **Reverse Map (Reuse existing):** Walk `ReverseMap` backward (existing approach)
   - Already built; works well
   - O(n) per lookup (BFS)
   - Fine for paths, but slower for simple parent queries

**Recommendation:** Do both:
- Keep `ReverseMap` for `GetPathsToRootAsync` (path BFS)
- Add `ChildToParent` + `FieldToParent` for O(1) parent lookups in result enrichment

### Vector Collection Naming
- Existing: `hc_embeddings__{dims}` (1536)
- New: `hc_schema_slice__{dims}` (1536)
- They coexist peacefully in the same `VectorStore` instance.

### Chunk Text Simplification
Keep the `SchemaIndexer` logic but optionally:
- **Remove Edge chunks** (type-to-type relationship chunks) — these add noise for the new endpoint.
- **Keep Type chunks** (name, kind, description, members list).
- **Keep Field chunks** (parent.field, type signature, args, description, parent gloss).
- **Result:** ~30% fewer embeddings, cleaner search.

---

## 9. Files to Create/Modify

### New Files (in `/src/SemanticSearch/`)
1. `SchemaSliceIndexer.cs` — copied from `SchemaIndexer.cs`, simplified
2. `SchemaSliceIndexSnapshot.cs` — new data structure with parent maps
3. `SchemaSliceIndexProvider.cs` — main new provider
4. `SchemaSliceWarmupTask.cs` — copied from `SemanticSearchWarmupTask.cs`
5. `SemanticSchemaSliceExtensions.cs` — DI registration (copy from `SemanticSchemaSearchExtensions.cs`)
6. `ISchemaSliceSearchProvider.cs` — interface (optional; or use dynamic)
7. `SchemaSliceSearchResult.cs` — new result record

### Files to Modify
1. `/src/Gateway/Program.cs` — add `.AddSemanticSchemaSlice(...)` call
2. `/src/Gateway/Endpoints/*.cs` — add new `/graphql/schema` endpoint

---

## 10. Summary

- **REUSE:** Embedding generator, VectorStore (same instance, different collection), Fingerprinter, Options
- **COPY-SIMPLIFY:** Indexer (remove edges), Warmup task, DI extension, Snapshot (enrich with parent map)
- **NEW:** Index provider, result record, parent-lookup structures, endpoint
- **Impact:** ~7 new files, ~2–3 modified files, ~800 lines new code (mostly copies + light changes)
- **Zero breaking changes** to existing search functionality
