# Approach B — `Microsoft.Extensions.AI` + In-Memory Cosine (Optional SQLite Persistence)

## 0. Thesis

The default `BM25SearchProvider` proves the pattern: lazy, per-executor, schema-walking index, no native deps, no I/O. An embedding-based provider should preserve that ergonomic profile and only diverge where embeddings genuinely require it: an outbound HTTP call at warmup and a float vector store.

Two design forces:

1. **Embedding source is not ours to pick.** Users will plug Azure OpenAI, OpenAI, Ollama, vLLM, even a hand-rolled `IEmbeddingGenerator`. `Microsoft.Extensions.AI` already standardises this. Hard-coding the OpenAI SDK is a step backward.
2. **N is small.** A typical HotChocolate schema indexes hundreds, sometimes a few thousand coordinates. At d=512 float32, 2000 vectors = ~4 MB. A SIMD cosine scan over a contiguous `float[]` runs in <5 ms on a single core. `sqlite-vec` is engineered for millions; using it here is the wrong tool.

So: depend on the abstraction (`IEmbeddingGenerator<string, Embedding<float>>`), default to an in-memory store, push SQLite into a sister package that users opt into only when they need cross-process cache reuse to avoid re-embedding on every startup.

## 1. Public API Surface

### 1.1 Core registration extension

The provider package ships an extension on `IRequestExecutorBuilder`:

```
builder.AddGraphQLServer()
       .AddEmbeddingSearch(options =>
       {
           options.Dimensions       = 512;            // optional; default = generator's natural dim
           options.SearchBatchSize  = 64;             // OpenAI embed-batch size at warmup
           options.MaxConcurrency   = 4;              // parallel batches
           options.MaxQueryLength   = 1024;           // mirrors BM25
           options.MinScoreFloor    = 0.0f;           // default cosine cutoff
           options.IncludeDescriptions = true;
           options.RetryPolicy      = EmbeddingRetryPolicy.Default; // 429/5xx backoff
       });
```

Registration semantics:

- `AddEmbeddingSearch()` does **not** register an `IEmbeddingGenerator`. That's the host's job — they call `.AddOpenAIEmbeddingGenerator(...)` or `.AddAzureOpenAIEmbeddingGenerator(...)` or `.AddOllamaEmbeddingGenerator(...)` exactly as Microsoft.Extensions.AI documents it. We just `services.TryAddSingleton<ISchemaSearchProvider>` with our `EmbeddingSearchProvider` that resolves `IEmbeddingGenerator<string, Embedding<float>>` from DI.
- Replaces the default BM25 registration via `AddSingleton` (not `TryAddSingleton`) for this slot. The default BM25 was registered with `TryAdd` so an unconditional `Add` overrides it cleanly.
- Default OFF. The extension only fires when the user calls it. If they don't, BM25 remains.

### 1.2 Plugging different embedding providers

OpenAI:
```
builder.Services.AddOpenAIEmbeddingGenerator("text-embedding-3-small", apiKey);
builder.AddGraphQLServer().AddEmbeddingSearch();
```

Azure OpenAI:
```
builder.Services.AddAzureOpenAIEmbeddingGenerator(deployment, endpoint, credential);
builder.AddGraphQLServer().AddEmbeddingSearch();
```

Ollama (local):
```
builder.Services.AddOllamaEmbeddingGenerator("http://localhost:11434", "nomic-embed-text");
builder.AddGraphQLServer().AddEmbeddingSearch();
```

Custom generator:
```
builder.Services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(new MyAnthropicProxyGenerator(...));
builder.AddGraphQLServer().AddEmbeddingSearch();
```

This is the entire point of the approach: users don't relearn our DSL. They use the existing MEAI ecosystem.

### 1.3 Optional SQLite persistence

Sister package `HotChocolate.Types.Search.Embeddings.Sqlite`:

```
builder.AddGraphQLServer()
       .AddEmbeddingSearch(o => { ... })
       .UseSqlitePersistence("/var/cache/hc-search.db");
```

`UseSqlitePersistence` swaps the registered `IEmbeddingStore` from `InMemoryEmbeddingStore` to `SqliteEmbeddingStore` keyed by schema fingerprint. Same provider, swapped store.

### 1.4 Fusion

`HotChocolate.Fusion.Search.Embeddings` — mirror extension on the Fusion gateway builder; same options. Registers an `IFusionConfigurationProvider`-aware warmup task so hot reload triggers re-embed.

## 2. Architecture

```
                          ┌────────────────────────────────────┐
                          │       ISchemaSearchProvider        │  (existing interface)
                          └────────────┬───────────────────────┘
                                       │
                          ┌────────────▼───────────────────────┐
                          │     EmbeddingSearchProvider        │
                          │                                    │
                          │  • SearchAsync(query, ...)         │
                          │  • GetPathsToRootAsync(coord)      │
                          │  • EnsureIndexAsync()              │
                          └─────┬───────────────┬──────────────┘
                                │               │
                ┌───────────────▼───┐     ┌─────▼─────────────────────┐
                │ IEmbeddingGenerator│    │     IEmbeddingStore       │ (pluggable)
                │   <string,Emb<f>>  │    │                           │
                │   (from MEAI)      │    │ • UpsertAll(coords, vecs) │
                └───────────────┬────┘    │ • QueryTopK(qVec, k)      │
                                │         │ • TryLoad(fingerprint)    │
              ┌─────────────────┘         │ • Save(fingerprint)       │
              │                           └─────┬────────────┬────────┘
              │                                 │            │
       ┌──────▼──────┐                  ┌───────▼─────┐  ┌───▼──────────────┐
       │  OpenAI     │                  │ InMemory    │  │ Sqlite           │
       │  Azure      │                  │ EmbedStore  │  │ EmbedStore       │
       │  Ollama     │                  │ (default)   │  │ (optional pkg)   │
       │  Custom     │                  │             │  │                  │
       └─────────────┘                  └─────────────┘  └──────────────────┘

                          ┌────────────────────────────────────┐
                          │  EmbeddingWarmupTask               │
                          │  : IRequestExecutorWarmupTask      │
                          │  ApplyOnlyOnStartup = false        │
                          └────────────────────────────────────┘
                                       │
                          ┌────────────▼───────────────────────┐
                          │  SchemaIndexer.Index(schema)       │ (reused from BM25)
                          │  → documents + reverse adjacency   │
                          └────────────────────────────────────┘
```

Core types:

- **`EmbeddingSearchProvider`** — implements `ISchemaSearchProvider`. Holds `IEmbeddingGenerator`, `IEmbeddingStore`, `ISchemaDefinition`, and a `EmbeddingSearchOptions` snapshot. Lazy `EnsureIndexAsync` with `SemaphoreSlim`-guarded build (not `lock`/double-checked, because the build is async and we need to await the embedding generator).
- **`IEmbeddingStore`** — internal abstraction (public so the SQLite package can implement it). Methods:
  - `ValueTask UpsertAllAsync(ReadOnlyMemory<SchemaCoordinate> coords, ReadOnlyMemory<float> packedVectors, int dimensions, string fingerprint, CancellationToken ct)`
  - `IReadOnlyList<(int Index, float Score)> QueryTopK(ReadOnlySpan<float> queryVector, int k, float? minScore)`
  - `SchemaCoordinate GetCoordinate(int index)`
  - `ValueTask<bool> TryLoadAsync(string fingerprint, int expectedDimensions, CancellationToken ct)`
  - `int Count { get; }`
- **`InMemoryEmbeddingStore`** — default. Owns a single contiguous `float[]` of length `N * d` (normalized at insert time) and a parallel `SchemaCoordinate[]` index array. No SQLite, no I/O, no fingerprint persistence (fingerprint is ignored — each executor builds its own index).
- **`SqliteEmbeddingStore`** — sister package. Stores rows `(fingerprint, ordinal, coordinate, vector BLOB)` + a `meta` table with `(fingerprint, dimensions, model, generator_id, created_at)`. On `TryLoadAsync`, checks fingerprint + dimensions + generator identity match; if so, hydrates into the same in-memory layout (`float[]` + `SchemaCoordinate[]`) and uses the *same* SIMD scan. SQLite is only an L2 cache to skip the embedding API call across process restarts; query path is still in-process cosine.

**Critical insight:** SQLite isn't used for vector search at all in approach B. It's just persistence. The hot path is always SIMD-on-`float[]`. This is the architectural inversion vs. approach A.

## 3. Cosine Scan Implementation

### Data layout

- One backing `float[] _vectors` of length `N * d`, allocated contiguously. Row `i` is `_vectors[i*d .. i*d + d]`.
- Parallel `SchemaCoordinate[] _coordinates` of length `N`.
- At insert time, **every vector is L2-normalized**. This means cosine similarity = dot product, no per-query division.
- Query vectors are also L2-normalized once on entry.

### Inner loop

Use `System.Numerics.Vector<float>` for portable SIMD (auto-vectorizes to AVX2/AVX-512/NEON):

- Process 8 floats per iteration on AVX2 (`Vector<float>.Count` = 8 on x86-64-v3).
- For each row `i`, accumulate dot product into a `Vector<float>` accumulator; `Vector.Dot` is a hardware op or unrolled multiply-add.
- Tail handling for `d % Vector<float>.Count != 0` (with d=512 there's no tail).
- Single contiguous array means CPU prefetcher hits the next row exactly. Jagged `float[][]` would cause pointer-chase misses; we reject that.

### Top-K

- Maintain a `PriorityQueue<int, float>` of size K (k = `first + offset`), min-heap on score so we can pop the worst.
- For each row score, if heap size < k push; else if score > heap.Peek, pop+push.
- Final pass: drain heap, reverse to descending.
- Apply `minScore` filter during heap admission so we don't pay for low-quality entries.

### Why this is fast enough

- 2000 rows × 512 dims × 4 bytes = ~4 MB. Fits comfortably in L2 of any modern CPU.
- Dot product throughput on AVX2: ~16 GFLOP/s/core. 2000×512 = ~1M FLOPs per query → ~60 µs of pure compute. Add memory latency, branch prediction, top-K bookkeeping, you land at ~1–3 ms.
- For pathological schemas with 20k coordinates, this is ~30 ms — still acceptable for an introspection call. If users hit that, they can switch to the SQLite variant or contribute an HNSW store.

### Normalization

`Normalize(span)`:
- Compute `sum = Σ x_i²` using SIMD.
- `scale = 1 / sqrt(sum)`. Guard against `sum == 0` (degenerate vector) → leave as zeros, will score 0 against any query.
- Multiply in place using SIMD.

## 4. Schema Fingerprint and Build Trigger

### When does indexing run?

`EmbeddingWarmupTask : IRequestExecutorWarmupTask` with `ApplyOnlyOnStartup = false`. This means:

- Fires on startup (initial executor build).
- Fires again on Fusion hot reload (`IFusionConfigurationProvider` publishes new config → new executor → warmup runs).
- For Core, fires on `IRequestExecutorEvents` rebuild.

The warmup task calls `EmbeddingSearchProvider.EnsureIndexAsync(ct)`. This is preferable to lazy-on-first-query because the first query would otherwise stall on hundreds of embedding API calls (~30s for a 2000-coordinate schema with batch=64 and four parallel batches).

### Fingerprint computation

Using research scout's finding: `SchemaFormatter.FormatAsString(schema, opts)` is deterministic (ordered types/fields, no spec scalars, no spec directives). Fingerprint =

```
SHA-256(
  SDL_string
  + "\n#dimensions=" + dimensions
  + "\n#model=" + (generator.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId ?? "unknown")
  + "\n#includeDescriptions=" + (true|false)
)
```

The model ID and dimensions are part of the fingerprint because changing embedding model invalidates cached vectors. `IEmbeddingGenerator` exposes metadata via `GetService<EmbeddingGeneratorMetadata>()` — we use it when available, fall back to a configured `Options.ModelHint` string.

### Fingerprint semantics by store

- **InMemoryEmbeddingStore:** Fingerprint is computed but mostly ignored. Each executor builds its own index from scratch on startup; the store doesn't survive process restart. Fingerprint is only used for an in-process sanity check during hot reload (skip rebuild if SDL didn't change — Fusion can republish identical configs).
- **SqliteEmbeddingStore:** Fingerprint is the cache key. On startup:
  1. `store.TryLoadAsync(fingerprint, dims)` — if SQLite has rows for this fingerprint and dims match, hydrate and skip embedding API entirely.
  2. Otherwise, walk schema, embed, `store.UpsertAllAsync(...)`, which writes to SQLite for next time.

### Hot reload behavior

Fusion's `FileSystemFusionConfigurationProvider` already hashes documents and only notifies on actual change. When notified, FusionRequestExecutorManager builds a new executor → triggers warmup → we recompute fingerprint. If SQLite store and fingerprint matches a stored entry (because the config flapped or a deploy didn't actually change SDL), we load instantly. Otherwise re-embed.

## 5. Query Path

`SearchAsync(query, first, after, minScore, ct)`:

1. Validate `query.Length <= options.MaxQueryLength`; throw `SearchQueryTooLargeException` otherwise (mirrors BM25).
2. Validate `first` is in `(0, 150]` (the resolver layer already validates, but defensively).
3. Decode `after` cursor: base64 → int32 offset. Throw `InvalidSearchCursorException` on malformed.
4. `await EnsureIndexAsync(ct)` — semaphore-guarded; subsequent calls observe completed index.
5. Embed the query: `var emb = await _generator.GenerateAsync(new[] { query }, _embedOptions, ct);` → `ReadOnlyMemory<float> qVec = emb[0].Vector`.
6. Validate `qVec.Length == _store.Dimensions`. If mismatch → throw a clear exception (see §9).
7. Normalize `qVec` in place (copy first; we don't own the memory).
8. `var hits = _store.QueryTopK(qVec.Span, first + offset, minScore)`. Returns `(int index, float score)[]` in descending score, length ≤ `first + offset`.
9. Slice from `offset` to `offset + first`.
10. Map each `(index, score)` → `new SchemaSearchResult(_store.GetCoordinate(index), score, EncodeCursor(offset + i + 1))`.
11. Return the list.

### Score normalization

Cosine on normalized vectors is already in `[-1, 1]`. We clamp to `[0, 1]` via `Math.Max(0, raw)` (negative cosines mean opposite semantic direction — meaningless for "search" UX; treat as zero). This is **not** the BM25 "divide by max" normalization. The reasoning:

- BM25 raw scores are unbounded → must rescale per-query to make `minScore` meaningful.
- Cosine is already bounded → users can reason about `minScore=0.7` in absolute terms across queries, which is more useful than "always 1.0 for top result".
- The interface says scores are `[0, 1]` or null. We honor that.

This is a deliberate behavioral difference from BM25 that we document. Users who want "top is always 1.0" can wrap the provider.

## 6. pathsToRoot

The reverse-adjacency map built by `SchemaIndexer` is exactly what we need. Two options:

### Option 1: Extract `SchemaIndexer` adjacency builder to a reusable utility (recommended)

Move adjacency construction into a public/internal-shared helper in `HotChocolate.Types` (or `Types.Abstractions`):

- New type: `SchemaCoordinateGraph` with:
  - `static SchemaCoordinateGraph Build(ISchemaDefinition schema)`
  - `IReadOnlyList<SchemaCoordinatePath> GetPathsToRoot(SchemaCoordinate target, int maxPaths)`
- Refactor `BM25SearchProvider` and `EmbeddingSearchProvider` to both consume this.

This avoids drift between providers and gives the embedding provider an idiomatic dependency. Downside: a small refactor in `HotChocolate.Types` that needs review.

### Option 2: Duplicate the adjacency build

Copy the relevant lines from `SchemaIndexer`. Less risky for the embedding PR but creates a maintenance hazard (BM25 fixes a path-finding bug → embedding provider doesn't get it).

**Recommendation: Option 1.** This is one of those refactors that makes the codebase healthier; it's a public concept ("schema coordinate graph") that has nothing to do with BM25 specifically. The BM25 indexer can keep emitting documents but delegate adjacency to the new helper.

If reviewers push back, fall back to Option 2 and accept the duplication, but flag the drift risk.

## 7. Cursor Strategy

The existing BM25 cursor is `base64(int32 offset)`. Embedding provider should match exactly:

- `EncodeCursor(offset)` → `Convert.ToBase64String(BitConverter.GetBytes(offset))`
- `DecodeCursor(s)` → `BitConverter.ToInt32(Convert.FromBase64String(s))`
- Invalid → `InvalidSearchCursorException`.

Why offset and not, e.g., last-seen-score?

- Cosine scores can have ties (rare but possible). Offset is unambiguous.
- Repeat-pagination needs to re-execute the query (we don't keep server-side cursors), which means we re-embed the query (cost: one API call) and re-rank. Offset cursors mean we just slice the top-(offset+first) and return the tail.
- Inefficiency note: paginating to offset 100 means top-K computes 100+first. With K=110 on N=2000, this is still <5ms — accepted.
- The bigger cost is the second query embedding. We **don't** cache query embeddings server-side (would be a memory leak vector). Document this for users who paginate aggressively.

## 8. Embedding Generation Budget

### Startup cost model

For a 2000-coordinate schema:
- 2000 strings, each ~50–200 chars (name + description).
- Total ~250 KB of input text, ~50k tokens.
- At `text-embedding-3-small` pricing: ~$0.001 per startup. Negligible.
- Wall-clock: 2000 / 64 per batch = 32 batches. At 4-way parallelism = 8 sequential rounds. ~150 ms per round = ~1.2s warmup. SQLite cache turns this into ~50ms on restart.

### Batching strategy

```
options.SearchBatchSize  = 64;   // inputs per OpenAI request
options.MaxConcurrency   = 4;    // parallel batches
```

Algorithm:
1. `SchemaIndexer.Index(schema)` → list of `(coordinate, text)`.
2. Chunk into batches of `SearchBatchSize`.
3. Use `Parallel.ForEachAsync` with `MaxDegreeOfParallelism = MaxConcurrency` to fire batches.
4. Each batch: `await _generator.GenerateAsync(batchTexts, _embedOptions, ct)`.
5. Each result indexed back into the contiguous `float[]` at its known offset (compute offset from chunk index + within-batch index; preserves coordinate order).
6. Normalize each vector as it's written.

### Retry on 429 / 5xx

Two-layer:
- **Outer layer (us):** `EmbeddingRetryPolicy` — exponential backoff with jitter, max 5 attempts, retries on `HttpRequestException` with 429/500/502/503/504. Honors `Retry-After` header if present.
- **Inner layer (MEAI):** If the underlying generator already retries (Polly handlers, etc.), our retry is a no-op safety net.

Failures after retries → log + propagate. See §9 for warmup failure semantics.

### Token-length truncation

`text-embedding-3-small` accepts 8191 tokens. Coordinate texts are far below that. We don't truncate; if a user has a 10k-char description, we let the API reject it and log the offending coordinate (skip it, don't fail whole warmup).

## 9. Failure Modes

### `IEmbeddingGenerator` throws at warmup

- Catch in `EmbeddingWarmupTask`. Two policies, configurable:
  - `Strict` (default): throw, fail the executor build. Surfaces config issues immediately.
  - `Lenient`: log error, mark provider as `_indexBuildFailed`, return successfully. Subsequent `SearchAsync` calls return an empty result list (no error to the GraphQL client — matches BM25 behavior when no provider is registered) or throw a `SchemaSearchUnavailableException` mapped to a GraphQL error.
- Retry-on-next-warmup: in Lenient mode, the next hot reload re-attempts. In Strict, the host process won't even start.

### Wrong-dimensional vectors from generator

If `EnsureIndexAsync` receives a vector whose length doesn't match `options.Dimensions` (or the first vector's length, if Dimensions wasn't set), throw `EmbeddingDimensionMismatchException` with both expected and actual. This is the classic mistake of pointing at `text-embedding-3-large` when the option says 512 without setting Dimensions.

If a *query* vector at search time has a different length than the indexed vectors, throw the same exception. This usually indicates the user changed the model registration after startup without restart — clear actionable error.

### Embedding model changed between runs (SQLite store)

The fingerprint includes model id + dimensions. If `TryLoadAsync(newFingerprint)` returns false, the persistence layer treats it as a cache miss and re-embeds. Old rows for stale fingerprints are not auto-deleted (we keep them for the rare rollback case); we add a `Vacuum()` method users can call manually, or auto-vacuum entries older than `options.SqliteRetention` if configured.

If the user changes the OpenAI model id but the underlying generator doesn't expose `EmbeddingGeneratorMetadata`, we can't detect the change. Document this and recommend users set `options.ModelHint` explicitly. Worst-case symptom: stale embeddings until cache is busted manually. Mitigation: include a `force=true` flag on `UseSqlitePersistence` for redeploys.

### Concurrent warmup races

Multiple executors warming up simultaneously (unlikely but possible in tests):
- Per-provider `SemaphoreSlim(1)` guards `EnsureIndexAsync`.
- Idempotent: first caller builds, subsequent observe completed task via cached `Task` (TCS pattern).

### Cancellation

Honor `CancellationToken` in all paths:
- `EnsureIndexAsync(ct)` — propagated through `Parallel.ForEachAsync` and `_generator.GenerateAsync(_, _, ct)`.
- `SearchAsync(_, _, _, _, ct)` — the query embedding call is the only awaitable; pass `ct` through.
- Partial-build cancellation: if cancelled mid-build, drop the partial state, release semaphore, leave `_indexBuilt=false`. Next call retries.

## 10. Files to Add / Touch

### New package: `HotChocolate.Types.Search.Embeddings`

```
src/HotChocolate/Core/src/Types.Search.Embeddings/
  EmbeddingSearchProvider.cs           # ISchemaSearchProvider impl
  EmbeddingSearchOptions.cs            # User-facing options
  EmbeddingWarmupTask.cs               # IRequestExecutorWarmupTask
  EmbeddingDimensionMismatchException.cs
  SchemaSearchUnavailableException.cs
  Cosine.cs                            # SIMD dot-product helpers, Normalize
  Store/
    IEmbeddingStore.cs                 # Pluggable store contract
    InMemoryEmbeddingStore.cs          # Default; contiguous float[] + coord[]
    EmbeddingStoreMetadata.cs          # Fingerprint, dims, model id
  DependencyInjection/
    EmbeddingSearchRequestExecutorBuilderExtensions.cs
                                       # .AddEmbeddingSearch(...)
```

Dependencies:
- `Microsoft.Extensions.AI` (abstractions only — *not* `Microsoft.Extensions.AI.OpenAI`; the user picks)
- `HotChocolate.Types.Abstractions` (for `ISchemaSearchProvider`, `SchemaSearchResult`)
- `HotChocolate.Types` (for `SchemaIndexer` or the extracted `SchemaCoordinateGraph`)
- `HotChocolate.Execution.Abstractions` (for `IRequestExecutorWarmupTask`)

### New sister package: `HotChocolate.Types.Search.Embeddings.Sqlite`

```
src/HotChocolate/Core/src/Types.Search.Embeddings.Sqlite/
  SqliteEmbeddingStore.cs              # IEmbeddingStore over Microsoft.Data.Sqlite
  SqliteSchema.cs                      # Migrations / table create
  DependencyInjection/
    SqlitePersistenceExtensions.cs     # .UseSqlitePersistence(path)
```

Dependencies:
- `Microsoft.Data.Sqlite` (no `sqlite-vec`)
- `HotChocolate.Types.Search.Embeddings`

### New package: `HotChocolate.Fusion.Search.Embeddings`

```
src/HotChocolate/Fusion/src/Fusion.Search.Embeddings/
  FusionEmbeddingSearchExtensions.cs   # .AddEmbeddingSearch on Fusion builder
                                       # Subscribes to IFusionConfigurationProvider
                                       # Triggers re-embed on hot reload
```

### Touched files in existing tree

- `src/HotChocolate/Core/src/Types/Types/Introspection/Search/SchemaIndexer.cs` — extract adjacency into `SchemaCoordinateGraph` (Option 1 from §6). Keep document emission for BM25.
- `src/HotChocolate/Core/src/Types.Abstractions/SchemaCoordinateGraph.cs` (new) — extracted helper.
- No changes to `BM25SearchProvider.cs` itself (still works, still default).
- No changes to `IntrospectionFields.cs`, `IntrospectionTypeInterceptor.cs`, Fusion resolvers — the contract is unchanged.
- New test projects mirroring naming convention:
  - `Types.Search.Embeddings.Tests/EmbeddingSearchProviderTests.cs`
  - `Types.Search.Embeddings.Tests/InMemoryEmbeddingStoreTests.cs`
  - `Types.Search.Embeddings.Sqlite.Tests/SqliteEmbeddingStoreTests.cs`

Tests use a `FakeEmbeddingGenerator` that returns deterministic vectors (e.g., hash-based) — no network calls in CI.

### Should we split the SQLite package?

Yes. Reasoning:

1. **Dependency cost.** `Microsoft.Data.Sqlite` pulls in `SQLitePCLRaw.bundle_e_sqlite3` (native bundle ~2MB). 80% of users running with `InMemoryEmbeddingStore` shouldn't pay that.
2. **AOT/trimming.** `Microsoft.Data.Sqlite` has trimmer warnings; isolating it lets the core embeddings package stay trim-clean.
3. **Mental model.** "Add embedding search" should feel like one decision. "Add persistence" is a separate decision. Separate packages reinforces this.
4. **Alternative stores.** A community member who writes `HotChocolate.Types.Search.Embeddings.Redis` or `...Postgres` follows the same pattern. SQLite isn't privileged.

## 11. Trade-offs vs. sqlite-vec Approach

| Dimension | Approach B (this) | Approach A (sqlite-vec) |
|---|---|---|
| **Native binary** | None. Pure managed. | Required (`vec0.so/.dll/.dylib`), platform-specific shipping. |
| **Query latency, N=2000** | ~1–3 ms (SIMD scan) | ~0.5–1 ms (C SIMD + index) |
| **Query latency, N=100k** | ~50–100 ms | ~2–5 ms |
| **Query latency, N=10M** | Unusable | ~5–10 ms |
| **Cross-process cache** | Optional, via SqliteEmbeddingStore (still in-mem scan) | Inherent (the DB *is* the index) |
| **Multi-tenant / multi-schema** | Per-executor in-mem index; SQLite store can hold multiple fingerprints | Single SQLite, same |
| **Embedding provider flexibility** | Any `IEmbeddingGenerator` (MEAI) | Same |
| **Container size impact** | Small (~few MB) | +5-10 MB native binary per platform |
| **Cold start** | ~1.2s (in-mem) or ~50ms (SQLite cache hit) | Same |
| **Memory** | `N * d * 4` bytes resident | Lower (DB pages cached lazily) |
| **AOT/trim friendly** | Yes (no Microsoft.Data.Sqlite in core) | Harder |
| **Operational complexity** | DI + envvar | DI + envvar + native lib in image |
| **Debuggability** | Pure C# stack traces | C extension opaque on failure |

**What we give up:** Sub-millisecond queries on 100k+ vector schemas. Realistically, no GraphQL schema is 100k coordinates. Cases where it could happen: massive federated supergraphs (~50k+ types). For those users, approach A wins.

**What we gain:**
- Zero deployment friction. Drops into Lambda, container, Service Fabric, anywhere .NET runs, no platform-specific NuGet variants.
- AOT-compatible core.
- The `IEmbeddingStore` abstraction means a sqlite-vec-backed store could be a *third* package without changing the provider. Someone who wants approach A's perf characteristics can write `HotChocolate.Types.Search.Embeddings.SqliteVec` later and the provider doesn't change.
- Simpler mental model for the 95% case: schemas <2k coordinates, in-memory is invisible.
- The default works the same in dev, CI, staging, and prod — no "works in dev but native lib missing in prod container" failure mode.

**Counter to the obvious objection** ("but sqlite-vec is the future"): if the .NET ecosystem standardises on a sqlite-vec NuGet in late 2026 (per the Semantic Kernel issue noted in the ecosystem scout), we add a third store package using it. The architecture supports it. We don't have to choose now.

## 12. Open Questions and Risks

### Open questions

1. **Should query embeddings be cached per-process?** A small LRU of (query string → vector) would cut repeat-pagination latency in half. Risk: memory growth, cache invalidation on model change. Lean: no, document the cost; users who need it can wrap the provider.
2. **How should we surface the model id on results or in errors?** Useful for debugging "why did this rank differently after deploy". Could add a non-spec extension to the GraphQL error, but only on warmup failure. Lean: log it, don't change the public surface.
3. **Should `InMemoryEmbeddingStore` persist to a temp file as a "lite cache"?** No — that's what `SqliteEmbeddingStore` is for. Two ways to persist would confuse users.
4. **`SchemaCoordinateGraph` extraction — public or internal-shared?** Public is the right answer if other extension authors might want it (likely yes for tooling). Decide during review.
5. **Per-coordinate weighting?** Should `Query.userByEmail` (a root field) be ranked higher than `SomeNested.deeplyHiddenThing` for ambiguous queries? Out of scope for v1; embeddings handle this implicitly via description quality.

### Risks

1. **MEAI API churn.** `Microsoft.Extensions.AI` is still <1.0 at parts of its surface. We pin to a specific minor version range and re-evaluate. The risk is low — the `IEmbeddingGenerator<,>` interface is stable.
2. **OpenAI API outage at warmup.** With `Strict` policy this prevents executor from starting. Document `Lenient` mode for production resilience. Consider `EmbeddingSearchOptions.WarmupFailureMode = WarmupFailureMode.LogAndDegrade`.
3. **Embedding cost surprises.** A user with a 50k-coordinate schema and aggressive hot reloads could spend non-trivial $$. SQLite persistence + fingerprinting mitigates. Add a startup log line: "embedded N coordinates, ~M tokens, model=X" so users see the cost.
4. **SIMD portability.** `System.Numerics.Vector<float>` falls back to scalar on platforms without SIMD. ARM64 (Apple Silicon, Graviton) has NEON, well-covered. WASM has SIMD128 in recent runtimes. Worst case: slower but correct.
5. **`IEmbeddingGenerator` is keyed/named in some registrations.** MEAI supports keyed services. Our extension defaults to the unkeyed one but should expose `options.GeneratorServiceKey` for advanced multi-tenant scenarios.
6. **Schema with no documented coordinates.** If `IncludeDescriptions=true` but no field has a description, we embed just names. Embeddings of single PascalCase identifiers are weak signal — semantic search will degrade to fuzzy name match, which is *worse* than BM25 for that case. Document the trade-off: embeddings shine when descriptions are rich.
7. **Memory pressure on giant schemas.** A 100k-coordinate × 1536-dim schema = ~600 MB. We should `options.Dimensions = 512` by default to keep this at ~200 MB, and document the trick. For genuinely huge schemas, recommend the future sqlite-vec store.
8. **Test flake from network.** Unit tests must mock `IEmbeddingGenerator`. Integration tests against OpenAI should be opt-in (env var) and skipped in CI.
