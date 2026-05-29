# Approach A: `sqlite-vec` + Persistent Fingerprinted Cache

## 0. Thesis

This variant optimizes for **production cold-start cost** and **steady-state query latency**. The embedding generation is the only expensive step; everything downstream (KNN, path tracing, normalization) is local SQLite work that completes in single-digit milliseconds.

The defining bet: **embeddings are a function of `(model, dimensions, document_text)`, not of process lifetime**. If the same schema (by SDL fingerprint) was indexed by the same model previously, we should pay zero embedding cost on restart. SQLite on disk + `sqlite-vec` virtual tables + an `XxHash64` fingerprint key gives us that for free.

We accept the cost of a native dependency (`vec0`) and direct coupling to the official `OpenAI` SDK. Both are deliberate: performance and predictability beat portability for this provider. Users who want a swappable abstraction can write a second provider on top of `Microsoft.Extensions.AI`.

## 1. Public API Surface

### 1.1 Package

New project: `HotChocolate.Types.Search.OpenAI`
NuGet ID: `HotChocolate.Types.Search.OpenAI`

Lives next to existing `HotChocolate.Types` under `src/HotChocolate/Core/src/`. Targets the same TFMs as `HotChocolate.Types` (`net8.0;net9.0`).

### 1.2 Registration extension

```csharp
builder.AddGraphQL()
    .AddOpenAIEmbeddingSearch(o =>
    {
        o.ApiKey = builder.Configuration["OpenAI:ApiKey"];
        o.Model = "text-embedding-3-small";   // default
        o.Dimensions = 512;                    // default; reduces from 1536
        o.DatabasePath = "schema-embeddings.db";
        o.MaxBatchSize = 100;
        o.EmbeddingTimeout = TimeSpan.FromSeconds(30);
        o.FallbackToBM25OnFailure = true;     // default true
    });
```

Mirror extension on the Fusion gateway builder: `AddOpenAIEmbeddingSearchForFusion(...)` (same options object) registered against the Fusion service collection.

### 1.3 Options

| Option | Type | Default | Notes |
|---|---|---|---|
| `ApiKey` | `string?` | `null` | Falls back to `OPENAI_API_KEY` env var; if both null and `FallbackToBM25OnFailure=true`, BM25 is registered instead |
| `BaseAddress` | `Uri?` | `null` | For Azure OpenAI / proxies |
| `Model` | `string` | `"text-embedding-3-small"` | |
| `Dimensions` | `int` | `512` | OpenAI 3-series allows downscaling 1536→N |
| `DatabasePath` | `string` | `"schema-embeddings.db"` | Resolved relative to `AppContext.BaseDirectory` if not rooted |
| `ReadOnlyDatabase` | `bool` | `false` | Skip writes; useful for read-replica scenarios |
| `MaxBatchSize` | `int` | `100` | Embed N documents per OpenAI call |
| `MaxConcurrentBatches` | `int` | `4` | Parallelism for cold index |
| `EmbeddingTimeout` | `TimeSpan` | `30s` | Per-batch HTTP timeout |
| `MinScore` | `float` | `0.0f` | Default floor when caller doesn't pass `min_score` |
| `MaxQueryLength` | `int` | `1024` | Match BM25 |
| `FallbackToBM25OnFailure` | `bool` | `true` | Behavior on startup embed failure |
| `EmbeddingClient` | `EmbeddingClient?` | `null` | Test injection point — bypasses construction from `ApiKey` |

The API key is read in this order: explicit `Options.ApiKey` → `OPENAI_API_KEY` env var → user-secrets via `IConfiguration` if available. The provider never writes the key to logs or to the SQLite file.

## 2. Architecture

### 2.1 Components

| Class | Role |
|---|---|
| `OpenAIEmbeddingSearchOptions` | POCO with all options above |
| `OpenAIEmbeddingSearchProvider` | `ISchemaSearchProvider` implementation. Thin facade — delegates to `EmbeddingIndex`. |
| `EmbeddingIndex` | The actual indexed state: holds the SQLite connection pool, the active fingerprint, the in-memory `pathsToRoot` reverse adjacency, and a `Channel<>`-fed page-session cache. Multiple instances can coexist during reload. |
| `EmbeddingIndexBuilder` | Builds an `EmbeddingIndex` from `ISchemaDefinition`: walks schema, computes fingerprint, opens/creates SQLite file, decides cache hit/miss, batches OpenAI calls. |
| `SchemaFingerprinter` | `Compute(ISchemaDefinition) → string` — uses `SchemaFormatter.FormatAsString` with canonical options, hashes with `XxHash64`, returns hex. |
| `SqliteVecConnectionFactory` | Builds connections with WAL pragmas applied, loads the `vec0` extension once, provides a pool. |
| `VecExtensionLoader` | Locates and `LoadExtension("vec0")` from `runtimes/{rid}/native/`. Throws structured exceptions on missing binary. |
| `OpenAIEmbeddingService` | Wraps `OpenAI.Embeddings.EmbeddingClient`. Batches inputs, retries with exponential backoff on 429/5xx, surfaces a typed failure type. |
| `SchemaDocumentExtractor` | Static walker — reuses logic equivalent to `SchemaIndexer` (could be shared via `internal` visibility): emits `(SchemaCoordinate, text)` pairs, skips introspection + directives. Also builds the reverse adjacency map. |
| `PageSessionCache` | `MemoryCache`-backed: `queryHash → ranked SchemaSearchResult[]` with a 5-minute sliding expiration. Keyed by `(fingerprint, model, dims, queryText, minScore)`. |
| `EmbeddingIndexWarmupTask` | `IRequestExecutorWarmupTask` that triggers `EmbeddingIndexBuilder.BuildAsync(...)` and atomically swaps the active index on the provider. |
| `BM25FallbackProvider` | Lazy-resolved BM25 used when `FallbackToBM25OnFailure=true` and initialization failed. |

### 2.2 ASCII flow

```
                           ┌─────────────────────────────┐
                           │ AddOpenAIEmbeddingSearch()  │
                           │  → register options         │
                           │  → register provider singl. │
                           │  → register warmup task     │
                           └──────────────┬──────────────┘
                                          │
              ┌───────────────────────────┴───────────────────────────┐
              │ executor build / fusion hot reload                    │
              │ IRequestExecutorWarmupTask.WarmupAsync(executor, ct)  │
              └──────────────┬────────────────────────────────────────┘
                             │
                             ▼
   ┌──────────────────────────────────────────────────────────┐
   │ EmbeddingIndexBuilder.BuildAsync(schema, ct)             │
   │                                                          │
   │  1. fingerprint = XxHash64(SchemaFormatter.Format(...))  │
   │  2. docs[] = SchemaDocumentExtractor.Extract(schema)     │
   │  3. reverseMap = SchemaDocumentExtractor.ReverseMap(...) │
   │  4. open SQLite (WAL, vec0 loaded)                       │
   │  5. SELECT 1 FROM schema_versions WHERE fingerprint=?    │
   └────────┬─────────────────────────────────────┬───────────┘
            │ hit                                 │ miss
            ▼                                     ▼
   ┌──────────────────┐               ┌─────────────────────────────────┐
   │ skip embeddings  │               │ OpenAIEmbeddingService          │
   │ open vec0 query  │               │   batch(docs, 100/req, 4 conc.) │
   │ handle as index  │               │   → float[dims][]               │
   └────────┬─────────┘               │ INSERT into embeddings(vec0)    │
            │                         │ INSERT schema_versions(fp,utc)  │
            │                         └─────────────┬───────────────────┘
            │                                       │
            └───────────────┬───────────────────────┘
                            ▼
            ┌────────────────────────────────┐
            │ EmbeddingIndex(fingerprint,    │
            │   sqliteConn, reverseMap,      │
            │   pageCache)                   │
            │ Provider._active = newIndex    │  ← atomic swap (Interlocked.Exchange)
            │ old index → Dispose after grace│
            └────────────────────────────────┘

   QUERY PATH ─────────────────────────────────────────────────────────────
              SearchAsync(query, first, after, minScore, ct)
                            │
                            ▼
   1. validate query length, first, cursor
   2. read _active EmbeddingIndex (Volatile.Read)
   3. cursor present?
        yes → PageSessionCache.TryGet(fingerprint+query+...) → slice + return
        no  → embed(query) via OpenAIEmbeddingService.EmbedQueryAsync
              SQL: SELECT coordinate, distance
                   FROM embeddings
                   WHERE fingerprint = @fp AND embedding MATCH @qvec
                   ORDER BY distance LIMIT @k
              normalize: score = 1.0 − distance  (cosine in vec0 returns 0..2,
                         but with normalized vectors → 0..2 mapped to 1..−1;
                         clamp(1 − distance/2, 0, 1))
              filter by effective minScore
              cache result list keyed by (fp, model, dims, query, minScore)
              slice [0..first], emit cursor for next page
```

## 3. Storage Schema

Single SQLite database file. Two tables.

```sql
-- Plain table
CREATE TABLE IF NOT EXISTS schema_versions (
    fingerprint TEXT PRIMARY KEY,        -- hex XxHash64 of canonical SDL
    model       TEXT NOT NULL,           -- e.g. "text-embedding-3-small"
    dimensions  INTEGER NOT NULL,
    created_at  INTEGER NOT NULL         -- unix epoch seconds
);

-- vec0 virtual table — one row per schema document
CREATE VIRTUAL TABLE IF NOT EXISTS embeddings USING vec0(
    fingerprint  TEXT      PARTITION KEY,
    coordinate   TEXT      NOT NULL,
    document_text TEXT     NOT NULL,
    embedding    FLOAT[%DIMS%]            -- bound at create from options.Dimensions
);
```

The `PARTITION KEY` on `fingerprint` is critical: `sqlite-vec` partitions the index on that column so KNN queries scoped by `WHERE fingerprint = @fp` only scan rows for the active schema version. This lets multiple fingerprints coexist on disk without polluting each other's KNN results.

**Dimensions handling.** `Dimensions` are baked into the `FLOAT[N]` declaration. If a user changes the option, the schema fingerprint is *not* enough — we also key the cache by `(fingerprint, model, dimensions)`. On first run with new dims, we treat it as a miss and re-embed. Old rows for stale `(model,dims)` pairs are evicted lazily (next miss for that fingerprint deletes them).

**pathsToRoot storage.** *Not stored on disk.* The reverse adjacency map is built in memory from `ISchemaDefinition` during the build phase — same approach BM25 takes. It doesn't depend on embeddings, is small (one entry per type), and rebuilding it costs microseconds. Persisting it would couple the cache file to schema topology details that XxHash64 of the SDL already encodes; if the fingerprint matches, the adjacency is necessarily the same. We rebuild it from the live schema anyway because the reverse map's BFS produces `SchemaCoordinatePath`s that reference the current `ISchemaDefinition`'s coordinate identities.

**Pragmas applied on every connection open:**

```
PRAGMA journal_mode = WAL;
PRAGMA synchronous  = NORMAL;
PRAGMA cache_size   = -10000;   -- 10 MB
PRAGMA temp_store   = MEMORY;
PRAGMA busy_timeout = 5000;
```

## 4. Query Path — SearchAsync

```
SearchAsync(query, first, after, minScore, ct)
  ├─ if query.Length > options.MaxQueryLength → throw SearchQueryTooLargeException
  ├─ if first <= 0                            → throw ArgumentOutOfRangeException
  ├─ index = Volatile.Read(_active)
  │  if index == null and FallbackToBM25OnFailure: delegate to BM25 fallback
  ├─ effectiveMin = minScore ?? options.MinScore
  ├─ cursor present?
  │   ├─ decode → (queryHash, offset)
  │   │  if queryHash mismatch → throw InvalidSearchCursorException
  │   ├─ ranked = pageCache.Get(queryHash)
  │   │  if null → throw InvalidSearchCursorException ("page session expired")
  │   └─ return ranked.Skip(offset).Take(first) + nextCursor
  │
  └─ first page:
       1. queryVec = await embedQuery(query, ct)   // single OpenAI call
       2. results = await knn(index, queryVec, k = max(first * 4, 50), effectiveMin)
       3. normalize each row: cosineSim = 1 - (distance / 2);  // vec0 cosine distance ∈ [0,2]
                              score = clamp(cosineSim, 0, 1)
       4. filter score >= effectiveMin
       5. sort by score desc (vec0 already returns ascending distance, so already sorted)
       6. queryHash = stable hash of (fp,model,dims,query,effectiveMin)
       7. pageCache.Set(queryHash, results, sliding 5 min)
       8. page = results.Take(first)
       9. nextCursor = if results.Count > first then Encode(queryHash, first) else null
       10. each result.Cursor = Encode(queryHash, indexInRanked)
       11. return page
```

**Score normalization detail.** `sqlite-vec` returns cosine *distance* (not similarity). For unit vectors it's in `[0, 2]`. OpenAI `text-embedding-3-*` returns normalized vectors. We map distance `d` → `score = max(0, min(1, 1 - d/2))`. That puts identical vectors at `1.0` and opposite at `0.0`. No further scaling is necessary — unlike BM25 we don't divide by a per-query max, because cosine is already a meaningful absolute scale. This means `min_score = 0.5` has stable semantics across queries.

**Choice of `k`.** We always pull `max(first * 4, 50)` neighbors from vec0 even on the first page, so the page-session cache has a buffer for subsequent `after` requests without re-querying. If a paged session walks past that buffer, we re-issue a KNN with a larger `k` and refill the cache. Hard cap `k = 500` to bound work.

## 5. Cursor Strategy

Embedding KNN with `after` semantics has two reasonable designs:

| Strategy | Pros | Cons |
|---|---|---|
| Re-run KNN with larger `k` per page | Stateless; survives process restarts | Re-embeds the query string every page (cost), and OpenAI sampling stability is high but not guaranteed bit-identical |
| Hash-keyed page-session cache | Single embed per session; deterministic page-to-page | Cache eviction means a stale cursor errors out |

**We pick the hybrid: page-session cache as primary, re-rank fallback on miss.**

**Cursor format:** Base64-encoded struct, fixed shape, opaque to caller.

```
[ 1 byte version = 0x01 ]
[ 8 bytes queryHash (XxHash64 of fp|model|dims|query|minScore) ]
[ 4 bytes int32 offset ]
```

13 bytes raw → 20 chars base64. We pick this shape (not just offset, unlike BM25) because:
- The hash binds the cursor to a query. Pasting a cursor from a different query yields a clean error instead of a confusing wrong-page result.
- The hash binds to the fingerprint, so cursors from a previous schema version error out after hot reload instead of returning stale matches.

**Cache miss policy:** If `queryHash` decodes correctly but the page-session cache has evicted (5-min sliding), we re-embed the query, re-run KNN with `k = (offset + first) * 2`, and rebuild the entry. We do *not* throw on this path — only invalid hash format or fingerprint mismatch throws `InvalidSearchCursorException`. This makes natural-language usage robust to short pauses.

## 6. pathsToRoot

Identical strategy to BM25 — built once per `EmbeddingIndex` from `ISchemaDefinition` and held in memory.

```
EmbeddingIndex.ReverseMap : Dictionary<string, List<SchemaCoordinate>>
                            (return type name → coordinates of fields returning it)
```

`GetPathsToRootAsync` BFS's backwards from the target coordinate's owning type through the reverse map until a root operation type is reached. Up to 5 paths, shortest first. Returns `ValueTask<IReadOnlyList<SchemaCoordinatePath>>`.

This logic is *literally the same* as BM25's. We extract a shared helper `internal static class SchemaPathTracer` in `HotChocolate.Types` and reuse it from both providers. If the platform team prefers not to expose `internal` to a new project, we re-implement (it's ~80 lines).

## 7. Failure Modes & Fallbacks

| Failure | Behavior |
|---|---|
| `ApiKey` null and no env var | Log warning; if `FallbackToBM25OnFailure`, register `BM25SearchProvider` instead and skip warmup task entirely. Otherwise throw at registration. |
| `vec0` extension fails to load | Throw at first build with `EmbeddingProviderInitializationException` wrapping the SQLite error. If `FallbackToBM25OnFailure`, log error and degrade to BM25 (provider field set to a BM25 instance lazily). |
| SQLite file corrupt (`SQLITE_CORRUPT` on open) | Rename file to `<path>.corrupt.<unix>` and recreate empty. Log warning. Continue with embed-from-scratch path. |
| SQLite file is read-only and fingerprint missing | Log error; if `FallbackToBM25OnFailure` → BM25. Otherwise throw. Existing read-only fingerprints still serve queries fine. |
| OpenAI 429 (rate limit) during initial embed | Exponential backoff with jitter, up to 5 retries per batch. Batches that exhaust retries fail the whole build (consistency requirement). |
| OpenAI 5xx / timeout during initial embed | Same retry policy. After exhaustion: if `FallbackToBM25OnFailure` → BM25 + warn; else throw. |
| OpenAI failure on **query** embed (after successful index) | Throw a transient `EmbeddingProviderTransientException` mapped to a GraphQL error with `extensions.code = "EMBEDDING_PROVIDER_UNAVAILABLE"`. **Do not** fall back to BM25 mid-flight — different ranking would silently confuse clients. |
| Cancellation during build | Build is abandoned; previous `_active` (or null) remains; warmup task surfaces the `OperationCanceledException`. |
| Cancellation during query | Pass `ct` to both OpenAI embed and `SqliteCommand.ExecuteReaderAsync`. Translation to `OperationCanceledException` is standard. |

**Logging.** Use `ILogger<OpenAIEmbeddingSearchProvider>`. Events:
- `SchemaFingerprintComputed { fingerprint, docCount }`
- `EmbeddingCacheHit { fingerprint }` — INFO
- `EmbeddingCacheMiss { fingerprint, docCount }` — INFO
- `EmbeddingBatchCompleted { batchSize, latencyMs }` — DEBUG
- `EmbeddingProviderFallback { reason }` — WARN
- `EmbeddingIndexBuildFailed { exceptionType }` — ERROR

Never log query text, embedding values, API key, or document text bodies.

## 8. Concurrency & Hot Reload

The interesting case: Fusion hot reload swaps the schema while a request is in flight using the old index.

**Model: copy-on-build, atomic swap, generation-tracked dispose.**

```
class OpenAIEmbeddingSearchProvider : ISchemaSearchProvider, IAsyncDisposable
{
    private volatile EmbeddingIndex? _active;

    // Called by warmup task on initial build AND on hot reload (ApplyOnlyOnStartup = false)
    internal async Task SwapAsync(ISchemaDefinition schema, CancellationToken ct)
    {
        var next = await _builder.BuildAsync(schema, ct);  // may take seconds on miss
        var prev = Interlocked.Exchange(ref _active, next);
        if (prev is not null)
            _ = DisposeAfterGraceAsync(prev, _options.IndexEvictionTimeout); // 30s
    }

    public ValueTask<IReadOnlyList<SchemaSearchResult>> SearchAsync(...)
    {
        var index = _active                                  // read once
            ?? throw new InvalidOperationException(...);
        return index.SearchAsync(...);                       // operates on captured snapshot
    }
}
```

Key properties:
- **No locking on the read path.** `Volatile.Read` (implicit via `volatile`) of `_active`.
- **Old index keeps its SQLite connection alive** until the grace period elapses. In-flight searches on the old fingerprint continue against the old `EmbeddingIndex` even after `_active` has been swapped.
- **Hot reload during a cold cache miss is allowed to overlap.** Two `BuildAsync` calls can run concurrently if reloads come fast; the last one to finish wins via `Interlocked.Exchange`. Earlier builds are simply disposed.
- **SQLite is single-writer, multi-reader.** With WAL mode and per-build connection scoping, concurrent builds against the same DB file are safe — both fingerprints get inserted, no conflict because partition key isolates them.

**Initialization race on first request before warmup completes.** If a request arrives before the warmup task finishes (rare but possible in some host configurations), `SearchAsync` sees `_active == null`. We `await` a `TaskCompletionSource<EmbeddingIndex>` set by the warmup task. Bounded by `EmbeddingTimeout * 2` to avoid hangs.

**Fusion hot reload subscription.** The warmup task is the right hook — Fusion's `FusionRequestExecutorManager.WarmupExecutorAsync` invokes it on every executor creation including post-reload (see `scout-schema.md` §4: "Non-startup tasks also run on hot reload"). We set `ApplyOnlyOnStartup = false`. No need to subscribe to `IFusionConfigurationProvider` directly.

## 9. Files to Add / Touch in `graphql-platform`

```
src/HotChocolate/Core/src/Types.Search.OpenAI/             ← NEW project
  HotChocolate.Types.Search.OpenAI.csproj
    ├─ <PackageReference Include="OpenAI" Version="2.7.*" />
    ├─ <PackageReference Include="Microsoft.Data.Sqlite" Version="9.*" />
    ├─ runtimes/linux-x64/native/vec0.so          ← bundled native binaries
    ├─ runtimes/osx-x64/native/vec0.dylib
    ├─ runtimes/osx-arm64/native/vec0.dylib
    ├─ runtimes/win-x64/native/vec0.dll
    └─ ProjectReference: HotChocolate.Types, HotChocolate.Types.Abstractions,
                          HotChocolate.Execution.Abstractions, HotChocolate.Fusion.Execution

  Configuration/
    OpenAIEmbeddingSearchOptions.cs
    OpenAIEmbeddingSearchServiceCollectionExtensions.cs    ← AddOpenAIEmbeddingSearch
    OpenAIEmbeddingSearchFusionExtensions.cs               ← Fusion variant
  Provider/
    OpenAIEmbeddingSearchProvider.cs                        ← ISchemaSearchProvider
    EmbeddingIndex.cs
    EmbeddingIndexBuilder.cs
    EmbeddingIndexWarmupTask.cs                             ← IRequestExecutorWarmupTask
    PageSessionCache.cs
    OpenAIEmbeddingCursor.cs
    EmbeddingProviderInitializationException.cs
    EmbeddingProviderTransientException.cs
  Indexing/
    SchemaFingerprinter.cs
    SchemaDocumentExtractor.cs                              ← may reuse internals of SchemaIndexer
    OpenAIEmbeddingService.cs                               ← batching + retry
  Storage/
    SqliteVecConnectionFactory.cs
    VecExtensionLoader.cs                                   ← runtimes/{rid}/native/
    EmbeddingStore.cs                                        ← typed wrapper over SQL
  BM25Fallback/
    BM25FallbackResolver.cs                                  ← resolves a BM25SearchProvider lazily

src/HotChocolate/Core/test/Types.Search.OpenAI.Tests/      ← NEW project
  OpenAIEmbeddingSearchProviderTests.cs
  EmbeddingIndexBuilderTests.cs
  SchemaFingerprinterTests.cs
  OpenAIEmbeddingCursorTests.cs
  FakeEmbeddingClient.cs                                     ← deterministic test stand-in
  PageSessionCacheTests.cs
  HotReloadSwapTests.cs
```

**Touches in existing code:**
- `src/HotChocolate/Core/src/Types/Types/Introspection/Search/SchemaIndexer.cs` — change visibility of helpers to `internal` + `InternalsVisibleTo("HotChocolate.Types.Search.OpenAI")` so we don't duplicate the walk and reverse-map logic. Alternative: extract a shared `internal static class SchemaIndexWalk` and have both BM25 and the new provider reuse it.
- `src/HotChocolate/Core/src/Types/Properties/AssemblyInfo.cs` — add the `InternalsVisibleTo`.
- **No changes to `SchemaBuilder.Setup.cs`.** BM25 stays the registered default. Our `AddOpenAIEmbeddingSearch()` extension uses `Replace` (not `TryAdd`) on `ISchemaSearchProvider` to override.
- **No changes to `FusionRequestExecutorManager.cs`.** Same pattern — Fusion extension replaces the registration.
- `eng/Packaging.props` (or wherever ChilliCream sets package metadata) — add new package to the publish list.

## 10. Cost & Latency Budget

Assume 200-coordinate schema (typical large API), `text-embedding-3-small` at 512 dims.

**Cold start (first run, fingerprint miss):**
- 200 documents, batches of 100 → 2 OpenAI calls, ~200ms each → ~400ms wall (sequential), ~200ms with `MaxConcurrentBatches=4`.
- Embedding cost: ~200 × ~10 tokens avg = 2,000 tokens × $0.02/1M = **$0.00004** (one-time, per schema version).
- SQLite write: 200 rows × ~2KB/embedding = 400KB, single transaction → <50ms.
- **Total cold start: ~250ms wall, $0.00004.**

**Warm start (fingerprint hit on disk):**
- `SELECT 1 FROM schema_versions WHERE fingerprint=?` → <1ms.
- Build reverse adjacency map in memory: <5ms for 200 types.
- Open SQLite connection: ~5ms.
- **Total warm start: ~10ms, $0.**

**Per-query (cache miss):**
- Embed query: 1 OpenAI call, ~100ms.
- KNN over 200 rows at 512 dims: vec0 reports <1ms for this size.
- Score normalize + sort + cache: <1ms.
- **Total: ~100ms, ~$0.0000002 per query.**

**Per-query (cache hit, paginated):**
- Page-session cache lookup + slice: <1ms.
- **Total: <1ms, $0.**

**Hot reload with schema change:**
- Identical to cold start (~250ms), but happens out-of-band on the warmup task — does not block in-flight queries.

**Disk footprint:** ~400KB per fingerprint at 200 docs/512 dims. Multiple versions in the same file. Typical max: 10MB even with retained history.

## 11. Open Questions & Risks

1. **Native binary distribution.** `sqlite-vec` doesn't have an official .NET NuGet yet. We'd be the ones bundling `vec0.{so,dylib,dll}` under `runtimes/{rid}/native/`. Microsoft has an in-flight effort; if that ships before we do, we'd switch. Risk: ARM Linux variants we don't pre-build (musl, linux-arm) leave gaps. Mitigation: ship the four major RIDs, document the rest, expose `VecExtensionLoader` as a public extension point for users who self-host the binary.

2. **vec0 distance semantics on non-normalized vectors.** Assumed OpenAI returns L2-normalized vectors. Confirmed for `text-embedding-3-*`. If we ever support a model that doesn't, our distance→score mapping breaks. Mitigation: normalize defensively before insert (cost: ~1µs per vec).

3. **Fingerprint stability across HotChocolate versions.** `SchemaFormatter` output is "deterministic ordering" but the team can change defaults (e.g., new directive in spec scalars). If the formatter changes between HotChocolate versions, fingerprints flip and all caches rebuild on first run after upgrade. Acceptable for a perf optimization, but document it.

4. **Single-database concurrent writers.** Two processes targeting the same `DatabasePath` would race during build. WAL handles it, but if two pods on K8s share a PVC mount they'd both try to insert the same `(fingerprint, coordinate)` rows. Mitigation: `INSERT OR IGNORE`; document that the file is per-process. Recommend per-pod paths.

5. **Page-session cache memory pressure.** For high-QPS deployments, the 5-min sliding cache could grow. Cap with `MemoryCacheEntryOptions.Size` and a configurable `MaxPageCacheEntries` (default 1000).

6. **OpenAI as a hard dependency at startup.** Even with `FallbackToBM25OnFailure=true`, a flaky startup degrades silently to BM25 — users may not notice their semantic search isn't actually semantic. Mitigation: emit a structured WARN log + optional `IHealthCheck` integration.

7. **No batched query embedding.** Each search request triggers one OpenAI call. At 100ms/call we cap at ~10 QPS per instance without batching. For high-volume agent workloads we'd want request coalescing (a `Channel<>` that flushes every 50ms). Out of scope for v1; flag for v2.

8. **Score normalization across providers.** A consumer flipping from BM25 to embeddings will see different score distributions for the same query (BM25 always tops at 1.0; cosine may top at 0.85 if no document is "close enough"). `min_score` semantics shift accordingly. Document explicitly.

9. **PII in document text.** Schema descriptions occasionally contain proprietary information. Sending them to OpenAI may violate data-residency requirements. Mitigation: explicit option `IncludeDescriptions = true` (default true) — users can disable to embed only names, accepting accuracy loss.

10. **Test determinism.** OpenAI embeddings aren't bit-stable across model snapshot updates. Tests must use `FakeEmbeddingClient` (hash-to-vector) and never hit the real API in CI.

## Summary of Trade-offs Made

- **Native dependency** chosen over pure-managed (LiteDB) for 5-10× KNN speed and SIMD acceleration.
- **Direct OpenAI SDK** chosen over `Microsoft.Extensions.AI.OpenAI` for stable batching semantics and one less abstraction. A separate `HotChocolate.Types.Search.AI` package using the abstraction can come later.
- **Page-session cache** chosen over re-rank-per-page to halve the OpenAI query cost during pagination, accepting eviction-on-miss complexity.
- **In-memory pathsToRoot** chosen over disk-persisted to keep the SQLite file purely about embeddings, and because rebuild is microseconds.
- **`PARTITION KEY` on fingerprint** chosen over separate tables-per-version for cleaner cache eviction and a single connection pool.
