# Approach D: Two-Axis Decomposition — `IEmbeddingGenerator` × `IVectorStore`

## TL;DR

Ship **one** `ISchemaSearchProvider` (the orchestrator) plus **two** small extension points:

1. `Microsoft.Extensions.AI.IEmbeddingGenerator<string, Embedding<float>>` — embed text. Reuse the MEAI standard; do not invent a HotChocolate abstraction.
2. `IVectorStore` — a HotChocolate-owned interface (small, ~3 methods) for upsert / version-check / KNN.

Default registrations: **OpenAI generator + SQLite (sqlite-vec) store**. Swap either axis without touching the other or the provider. 80% of users never write a provider — they pick a generator and a store. The remaining 20% can replace the orchestrator entirely.

## 1. Public API Surface

### 1.1 Primary ergonomics

```csharp
builder.AddGraphQL()
    .AddEmbeddingSearch()                                  // registers orchestrator
        .UseOpenAI(o =>
        {
            o.ApiKey     = builder.Configuration["OPENAI_API_KEY"];
            o.Model      = "text-embedding-3-small";
            o.Dimensions = 512;                            // optional, reduces cost
        })
        .UseSqliteStore("Data Source=schema-embeddings.db");
```

`AddEmbeddingSearch()` returns a small builder (`IEmbeddingSearchBuilder`) with two slots — `embedding generator` and `vector store`. `.UseOpenAI(...)`, `.UseAzureOpenAI(...)`, `.UseOllama(...)`, `.UseEmbeddingGenerator(IEmbeddingGenerator<...>)` fill the first slot. `.UseSqliteStore(...)`, `.UseInMemoryStore()`, `.UseVectorStore(IVectorStore)` fill the second.

### 1.2 Alternative configurations

**Azure OpenAI:**
```csharp
.AddEmbeddingSearch()
    .UseAzureOpenAI(o => { o.Endpoint = "..."; o.Deployment = "embed-3-small"; })
    .UseSqliteStore("embeddings.db");
```

**Ollama (offline dev) + in-memory store:**
```csharp
.AddEmbeddingSearch()
    .UseOllama("http://localhost:11434", model: "nomic-embed-text")
    .UseInMemoryStore();
```

**BYO generator (any MEAI-compatible):**
```csharp
.AddEmbeddingSearch()
    .UseEmbeddingGenerator(sp => sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>())
    .UseSqliteStore("embeddings.db");
```

This last form is the escape hatch: if Microsoft.Extensions.AI already provides a generator in the DI container (because the app uses it for chat completion too), reuse it directly.

### 1.3 Why MEAI's `IEmbeddingGenerator`, not a HotChocolate abstraction?

`Microsoft.Extensions.AI.IEmbeddingGenerator<string, Embedding<float>>` is the de-facto .NET standard, supported by:

- OpenAI (`Microsoft.Extensions.AI.OpenAI`)
- Azure OpenAI (same package)
- Ollama (`Microsoft.Extensions.AI.Ollama`)
- HuggingFace / community

If we wrap it, we either (a) duplicate that abstraction badly, or (b) shim every implementation users already have configured. Neither pays for itself. Use MEAI directly; **the only HotChocolate-specific bit is the orchestrator wiring**.

### 1.4 Should `IVectorStore` reuse MEAI's `IVectorStore`?

MEAI now has `Microsoft.Extensions.VectorData.IVectorStore` (the renamed Semantic Kernel connector abstraction). It is *generic over a record type* with `[VectorStoreRecordKey]`, `[VectorStoreRecordVector(Dimensions = N)]` attributes.

That fits a generic embedding scenario, but for us:

- We have a *fixed* record shape: `(version, coordinate, vector)`.
- Dimensions are not known at compile time (depend on the chosen embedding model).
- We want a tight 3-method surface, not the full CRUD + filtering API.
- We do not want to take a hard dependency on a still-evolving (pre-1.0) abstraction layer with attribute-based mapping.

**Decision:** ship a *small* HotChocolate `IVectorStore` interface, and provide a single **adapter** (`MEAIVectorStoreAdapter`) so a user already invested in `Microsoft.Extensions.VectorData` can plug their Qdrant/Pinecone/Postgres connector in.

## 2. Architecture

```
                                  ┌──────────────────────────────────────────────┐
                                  │            ISchemaSearchProvider             │
                                  │                                              │
                                  │       EmbeddingSearchProvider                │
                                  │   (one implementation, shipped once)         │
                                  │                                              │
                                  │   • Fingerprint(schema)  → version key       │
                                  │   • Warmup: walk schema → embed → store      │
                                  │   • SearchAsync: embed query → KNN → page    │
                                  │   • GetPathsToRootAsync: reuse reverse map   │
                                  └────────┬──────────────────────────┬──────────┘
                                           │                          │
                              uses (MEAI)  │                          │ uses (HC-owned)
                                           ▼                          ▼
                  ┌───────────────────────────────────┐   ┌──────────────────────────────┐
                  │ IEmbeddingGenerator<string,       │   │ IVectorStore                 │
                  │   Embedding<float>>               │   │   (3 methods)                │
                  │   (Microsoft.Extensions.AI)       │   │                              │
                  └─────────┬─────────────────────────┘   └──────┬───────────────────────┘
                            │                                   │
              ┌─────────────┼──────────────┐         ┌──────────┼──────────────┐
              ▼             ▼              ▼         ▼          ▼              ▼
       OpenAI(default)  AzureOpenAI    Ollama    SqliteStore  InMemory    MEAI-Adapter
                                                  (default)              (Qdrant/etc.)
```

### 2.1 `EmbeddingSearchProvider` (orchestrator)

```
class EmbeddingSearchProvider : ISchemaSearchProvider
{
    ctor(
      ISchemaDefinition schema,
      IEmbeddingGenerator<string, Embedding<float>> generator,
      IVectorStore store,
      EmbeddingSearchOptions options,
      ILogger<EmbeddingSearchProvider> logger);

    // ISchemaSearchProvider
    ValueTask<IReadOnlyList<SchemaSearchResult>> SearchAsync(query, first, after, minScore, ct);
    ValueTask<IReadOnlyList<SchemaCoordinatePath>> GetPathsToRootAsync(coordinate, ct);

    // Lifecycle (called by warmup task)
    Task EnsureIndexAsync(ct);   // checks store.HasVersionAsync(_version), populates if missing

    // Internal state (built lazily, frozen after warmup)
    string _version;                                            // schema fingerprint
    IReadOnlyDictionary<string, IReadOnlyList<SchemaCoordinate>> _reverseMap;  // for paths
    IReadOnlyList<string> _rootTypeNames;                       // Query/Mutation/Subscription
}
```

It knows nothing about OpenAI, SQLite, or HTTP. Only the three boxes.

### 2.2 `IEmbeddingGenerator<string, Embedding<float>>` — reused verbatim

No wrapper. The orchestrator takes the MEAI interface directly. Cancellation, batching, dimensions options — all supplied by MEAI.

### 2.3 `IVectorStore` (HotChocolate-owned, small)

```csharp
public interface IVectorStore
{
    ValueTask<bool> HasVersionAsync(
        string schemaVersion,
        int dimensions,
        string embeddingModel,
        CancellationToken ct);

    ValueTask UpsertAsync(
        string schemaVersion,
        int dimensions,
        string embeddingModel,
        IReadOnlyList<VectorStoreEntry> entries,   // (Coordinate, ReadOnlyMemory<float>)
        CancellationToken ct);

    ValueTask<IReadOnlyList<VectorMatch>> SearchAsync(
        string schemaVersion,
        int dimensions,
        string embeddingModel,
        ReadOnlyMemory<float> queryVector,
        int k,
        CancellationToken ct);
}

public readonly record struct VectorStoreEntry(SchemaCoordinate Coordinate, ReadOnlyMemory<float> Vector);
public readonly record struct VectorMatch(SchemaCoordinate Coordinate, float Distance);
```

Note `(version, dimensions, model)` is the *full cache key* — passed on every call so the store can isolate rows from a previous run with different settings. The store does not need to interpret these; it stores them and uses equality.

### 2.4 Shipped vector stores

| Store | Project | Use case |
|---|---|---|
| `SqliteVectorStore` | `HotChocolate.Types.Search.Embeddings.Sqlite` | Production default. Uses `sqlite-vec` virtual table. |
| `InMemoryVectorStore` | `HotChocolate.Types.Search.Embeddings` (core) | Dev/test, ephemeral, no native deps. |
| `MEAIVectorStoreAdapter` | `HotChocolate.Types.Search.Embeddings.MEAI` (optional) | Bridge to `Microsoft.Extensions.VectorData.IVectorStore`. |

### 2.5 Shipped generators

| Generator | Project | Note |
|---|---|---|
| `OpenAIEmbeddingGenerator` | `HotChocolate.Types.Search.Embeddings.OpenAI` | Thin `.UseOpenAI()` wrapper over `Microsoft.Extensions.AI.OpenAI`. |
| `AzureOpenAIEmbeddingGenerator` | same | Same package, different DI extension. |

Ollama et al. — users add them via MEAI's existing extensions and call `.UseEmbeddingGenerator(...)`. We don't ship Ollama-specific packages; MEAI does.

## 3. Storage Details (SQLite + sqlite-vec)

### 3.1 Schema

```sql
-- Version metadata
CREATE TABLE IF NOT EXISTS embedding_versions (
    schema_version    TEXT NOT NULL,
    embedding_model   TEXT NOT NULL,
    dimensions        INTEGER NOT NULL,
    created_at        INTEGER NOT NULL,           -- unix epoch
    PRIMARY KEY (schema_version, embedding_model, dimensions)
);

-- Vector table — one row per (version, coordinate)
CREATE VIRTUAL TABLE IF NOT EXISTS embeddings USING vec0(
    rowid             INTEGER PRIMARY KEY,
    embedding         FLOAT[]                     -- dimensions configured at create-time per dim bucket
);

-- Sidecar table mapping rowid → version + coordinate
CREATE TABLE IF NOT EXISTS embedding_coordinates (
    rowid             INTEGER PRIMARY KEY,
    schema_version    TEXT NOT NULL,
    embedding_model   TEXT NOT NULL,
    dimensions        INTEGER NOT NULL,
    coordinate        TEXT NOT NULL,
    FOREIGN KEY (schema_version, embedding_model, dimensions)
        REFERENCES embedding_versions(schema_version, embedding_model, dimensions)
);

CREATE INDEX IF NOT EXISTS idx_emb_coord_version
    ON embedding_coordinates(schema_version, embedding_model, dimensions);
```

**Why a sidecar table?** `vec0` virtual tables don't index non-vector columns efficiently for filtering. We filter the candidate rowids by version *first*, then KNN-match. Alternative: one `vec0` table per `(model, dimensions)` bucket — but that's also fine and avoids the join. Choose **per-bucket virtual tables** named like `embeddings__text_embedding_3_small__512`. Cleaner KNN, no join, manageable proliferation (1-2 buckets in practice).

### 3.2 Search query (per bucket)

```sql
SELECT coordinate, distance
FROM embeddings__text_embedding_3_small__512 e
JOIN embedding_coordinates c USING (rowid)
WHERE c.schema_version = @ver
  AND embedding MATCH @qvec
ORDER BY distance
LIMIT @k;
```

`sqlite-vec` returns **L2 distance** by default; cosine via `vec_distance_cosine()`. We use cosine.

### 3.3 Connection management

- `PRAGMA journal_mode=WAL`, `synchronous=NORMAL`, `cache_size=10000`, `temp_store=MEMORY`.
- Pool connections; one writer at a time.
- `sqlite-vec` native binary located via `runtimes/{rid}/native/` convention. We ship a helper that calls `connection.LoadExtension("vec0")` and surfaces a clear error if the binary is missing.

### 3.4 Cleanup

On `EnsureIndexAsync`, after a successful upsert for the current `(version, model, dims)`:
- Delete rows where `schema_version` is *not* in the most-recent N versions (N=2, configurable).

## 4. Schema Fingerprint

`SchemaFormatter.FormatAsString(schema)` is deterministic with `OrderTypesByName=true`, `OrderFieldsByName=true`. Hash with `System.IO.Hashing.XxHash64`:

```
version = "v1:" + XxHash64(SchemaFormatter.FormatAsString(schema, deterministicOpts)).ToString("x16")
```

Prefix `v1:` is our own scheme version. The cache key the store sees: `(schema_version, embedding_model, dimensions)`.

## 5. Warmup

### 5.1 Mechanism

Register `EmbeddingIndexWarmupTask : IRequestExecutorWarmupTask`:

```csharp
class EmbeddingIndexWarmupTask : IRequestExecutorWarmupTask
{
    public bool ApplyOnlyOnStartup => false;   // also runs on Fusion hot-reload
    public Task WarmupAsync(IRequestExecutor executor, CancellationToken ct)
        => _provider.EnsureIndexAsync(ct);
}
```

### 5.2 Does warmup block requests?

**Yes** — the executor is registered *after* `WarmupExecutorAsync()` returns. Until warmup completes, callers await; the new executor is not yet visible.

This is the **right** semantic for us:
- First request after startup or hot-reload waits for the embedding index. Good — first-request latency amortized, cache hit guaranteed for users.
- Hot-reload: old executor keeps serving (grace period = `evictionTimeout`) while the new one warms; zero-downtime.
- If warmup throws, the executor never goes live → request fails fast.

**Important corollary:** if the OpenAI API is unreachable at startup and the index hasn't been built for the current version, warmup hangs/fails. Need a circuit-breaker / timeout on warmup.

### 5.3 What warmup does

```
EnsureIndexAsync(ct):
  1. Walk schema → produce List<(SchemaCoordinate, string text)> using shared SchemaWalker
       text = "name" or "name description"  (same as SchemaIndexer today)
  2. Build _reverseMap and _rootTypeNames (always, even on cache hit — needed for pathsToRoot)
  3. If store.HasVersionAsync(version, model, dims) → return.   // cache hit, no API call
  4. Batch coordinates (e.g., 64 per request) → generator.GenerateAsync(...)
  5. store.UpsertAsync(version, model, dims, entries, ct)
  6. Mark _version = version
```

## 6. Query Path

```
SearchAsync(query, first, after, minScore, ct):

  1. Validate:
       - query.Length ≤ 1024  → SearchQueryTooLargeException
       - decode `after` cursor (Base64 → int32 offset). Invalid → InvalidSearchCursorException.

  2. await EnsureIndexAsync(ct).

  3. Generate query embedding:
       var emb = await _generator.GenerateAsync(new[] { query }, options, ct);
       ReadOnlyMemory<float> queryVec = emb[0].Vector;

  4. KNN:
       int kOverFetch = Math.Min(150, (offset + first) + 20);
       var matches = await _store.SearchAsync(version, model, dims, queryVec, kOverFetch, ct);

  5. Normalize → SchemaSearchResult:
       float score = NormalizeCosine(match.Distance);

  6. Filter minScore, skip offset, take first.
       cursor = Base64(int32(offset + first)) if more remain.

  7. Return.
```

## 7. Score Normalization

**The problem:** sqlite-vec returns *distance*; HotChocolate's contract is "score ∈ [0, 1], 1.0 = best." Two viable approaches:

### Option A: top-relative (BM25-style)
```
score_i = 1 - (distance_i / max_distance_in_result_set)
```
**Defect:** "max distance" is arbitrary; `minScore` becomes meaningless across queries.

### Option B: cosine similarity, bounded
With L2-normalized vectors, cosine distance ∈ [0, 2]. Convert:
```
cosine_sim = 1 - cosine_distance         // ∈ [-1, 1], but in practice ∈ [0, 1] for sane text
score      = max(0, cosine_sim)          // clip negatives
```
**Defect:** top result is rarely 1.0; users used to BM25's "1.0 = top hit" semantics will be surprised.

### Decision: **Option B (raw cosine similarity, clipped)**.

Reasons:
1. **Cross-query comparability.** A `minScore = 0.7` actually means "0.7 cosine similarity."
2. **No degenerate top-result inflation.** A query with no good matches won't fake a 1.0.
3. **Matches industry norm.** OpenAI, Pinecone, Qdrant all expose cosine similarity directly.

**For users who really want BM25-style:** expose an option `EmbeddingSearchOptions.ScoreNormalization = ScoreNormalization.TopRelative | ScoreNormalization.Cosine` (default Cosine).

## 8. PathsToRoot

`SchemaIndexer` is already a static utility under `HotChocolate.Types.Introspection.Search`. It returns documents + reverse map. **Reuse it.** Either move to a less BM25-flavored namespace OR keep it where it is and reference cross-project.

`BFS over reverseMap` for pathsToRoot is also identical — extract into `static class SchemaPaths.FindPathsToRoot(coordinate, reverseMap, rootTypes, maxPaths=5)` shared between providers.

## 9. Failure Modes

| Failure | Where it surfaces | Handling |
|---|---|---|
| Generator throws (network, 401, rate limit) **during warmup** | `WarmupAsync` | Bubble up. Executor fails to come online. `EmbeddingSearchOptions.WarmupTimeout = 30s` default. |
| Generator throws **during query** | `SearchAsync` | Log + throw `SchemaSearchException`. Optionally fall back to BM25 (advanced option `FallbackToBm25 = true`, default off). |
| Store throws (disk full, SQLite locked) **during upsert** | warmup | Same as generator: timeout/fail. |
| **Model dimension mismatch** | `store.SearchAsync` | Bucket key includes dimensions, so query against wrong bucket gets zero rows. Never silently mix dimensions. |
| Cursor decoded to offset > result count | SearchAsync | Return empty list, no cursor. |
| `query` length > 1024 | SearchAsync entry | Throw `SearchQueryTooLargeException`. |
| Invalid cursor | SearchAsync entry | Throw `InvalidSearchCursorException`. |
| sqlite-vec native binary missing | Store ctor | Throw with actionable error. |
| OpenAI API key not configured | DI registration / first call | Validate in `.UseOpenAI(...)` builder. |
| Schema reload arrives mid-warmup | Executor manager | Existing executor manager handles eviction; warmup task is just re-run on the new executor. |

## 10. Files / Projects

### Proposed layout

```
src/HotChocolate/Core/src/Types/
  Types/Introspection/Search/
    SchemaIndexer.cs                                  [existing, unchanged or extract reverseMap util]
    SchemaPaths.cs                                    [NEW — shared BFS, optional refactor]

src/HotChocolate/Search.Embeddings/                   [NEW solution folder]
  src/HotChocolate.Types.Search.Embeddings/
    EmbeddingSearchProvider.cs
    IVectorStore.cs
    VectorStoreEntry.cs / VectorMatch.cs
    InMemoryVectorStore.cs
    Configuration/
      EmbeddingSearchOptions.cs
      IEmbeddingSearchBuilder.cs
      EmbeddingSearchBuilder.cs
      EmbeddingSearchServiceCollectionExtensions.cs   (.AddEmbeddingSearch())
      EmbeddingIndexWarmupTask.cs
    Internal/
      SchemaTextBuilder.cs                            (name + description, mirrors BM25)
      ScoreNormalizer.cs

  src/HotChocolate.Types.Search.Embeddings.OpenAI/
    OpenAIEmbeddingExtensions.cs                      (.UseOpenAI, .UseAzureOpenAI)
    OpenAIEmbeddingOptions.cs

  src/HotChocolate.Types.Search.Embeddings.Sqlite/
    SqliteVectorStore.cs
    SqliteVectorStoreExtensions.cs                    (.UseSqliteStore)
    Internal/
      SqliteSchema.cs                                 (DDL)
      VecExtensionLoader.cs                           (native binary discovery)

  test/HotChocolate.Types.Search.Embeddings.Tests/
    EmbeddingSearchProviderTests.cs                   (uses InMemoryVectorStore + FakeEmbeddingGenerator)
    InMemoryVectorStoreTests.cs
    ScoreNormalizerTests.cs

  test/HotChocolate.Types.Search.Embeddings.Sqlite.Tests/
    SqliteVectorStoreTests.cs                         (requires sqlite-vec binary on CI)
```

### One project or three?

**Three.**

- **`.Embeddings` (core)** has no native dependencies. Pure managed. Includes `InMemoryVectorStore` so users can `.AddEmbeddingSearch().UseEmbeddingGenerator(...).UseInMemoryStore()` for tests/CI.
- **`.Embeddings.OpenAI`** has only managed deps (`Microsoft.Extensions.AI.OpenAI`). Users who choose Ollama don't pay the OpenAI dep cost.
- **`.Embeddings.Sqlite`** has the native binary dependency.

### Touched (read-only) files in `graphql-platform`

- `Core/src/Types/Types/Introspection/Search/SchemaIndexer.cs` — referenced for schema walk reuse.
- `Core/src/Types.Abstractions/ISchemaSearchProvider.cs` — implemented.
- `Core/src/Types/SchemaBuilder.Setup.cs:608-613` — registration is `TryAddSingleton`, so our `.AddEmbeddingSearch()` calls `services.Replace<ISchemaSearchProvider>(...)`.
- `Fusion/.../FusionRequestExecutorManager.cs:411-416` — same pattern.

**Zero edits to existing HotChocolate code.** New code only.

## 11. Why Two-Axis Beats Single-Axis

Concrete scenarios where the decomposition pays:

### Scenario A: offline development, online production
```csharp
#if DEBUG
    .UseOllama("http://localhost:11434", "nomic-embed-text")
    .UseInMemoryStore();
#else
    .UseOpenAI(...)
    .UseSqliteStore("embeddings.db");
#endif
```
Same `EmbeddingSearchProvider`. Two axes swap independently.

### Scenario B: same generator, different stores per environment
- Dev/CI: `InMemoryVectorStore` (no disk, fresh per test).
- Staging: `SqliteVectorStore` (single-file, easy backup).
- Production: a hypothetical `QdrantVectorStore` via the MEAI adapter (HA, multi-tenant).

### Scenario C: cost optimization via dimension reduction
Move from `dimensions = 1536` to `dimensions = 512`. Single config value change.

### Scenario D: hybrid (search both ways, A/B test)
User registers both `BM25SearchProvider` (default) and `EmbeddingSearchProvider` behind a feature flag wrapper.

### Scenario E: enterprise with private model
- Generator: a custom `IEmbeddingGenerator` calling an on-prem `bge-large-en` server.
- Store: `SqliteVectorStore`.

The argument isn't "more abstractions are better" — it's that **embedding-based search has two genuinely orthogonal moving parts** (where do embeddings come from, where do they live), and decomposing along that natural seam matches actual swap patterns in the wild.

## 12. Open Questions / Risks

### Open questions

1. **`Microsoft.Extensions.VectorData.IVectorStore` adapter — ship in v1 or v2?** Leaning v2.
2. **Should `.AddEmbeddingSearch()` register the orchestrator immediately, or wait for `.UseOpenAI().UseSqliteStore()` to complete?** Recommend validating *both* slots filled at `BuildServiceProvider` time.
3. **Cursor stability across warmups.** A user receives cursor `"AQAAAA=="` (offset=1), schema reloads, vectors change, user paginates with the stale cursor. Accept it.
4. **Per-coordinate or per-document embedding text?** Currently both BM25 and our plan use `"name description"`. Should we add field arguments / type kind / return-type info into the embedded text? Probably yes for v2.
5. **Index size budget for large schemas.** A 10K-coordinate schema × 512 floats × 4 bytes = 20MB raw. Negligible.
6. **OpenAI cost at warmup.** 10K coordinates × ~30 tokens each = 300K tokens × $0.02/1M = $0.006 per warmup.

### Risks

1. **sqlite-vec native binary distribution.** No first-class NuGet bundles `vec0` (mid-2026). We have to either ship the binaries in our own NuGet (cross-platform, RID-specific), or document "install sqlite-vec yourself."
2. **MEAI version churn.** `Microsoft.Extensions.AI` is still pre-1.0 in some pieces. Pin to a minor version range.
3. **Warmup blocks executor.** If the OpenAI API has a 5-minute incident at app startup, the executor doesn't come online. Mitigate with `WarmupTimeout` + a documented `WarmupBehavior` enum.
4. **Schema with no descriptions.** Embedding `"User"` alone gives weaker semantic vectors than `"User – Represents a registered customer..."`. Schemas without descriptions perform worse than BM25.
5. **Privacy.** Schema names + descriptions are sent to OpenAI during warmup. Document; recommend Azure OpenAI or Ollama for sensitive schemas.
6. **Provider replacement collision.** Our `.AddEmbeddingSearch()` must come *after* default Core registration but win. Use `services.RemoveAll<ISchemaSearchProvider>()` then `AddSingleton`.
7. **Fusion vs Core symmetry.** Both register `ISchemaSearchProvider` via `TryAddSingleton`. Our extension method must work in both contexts.
