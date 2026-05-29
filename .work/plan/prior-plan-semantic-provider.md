# Semantic `ISchemaSearchProvider` — OpenAI Embeddings + SQLite Vector Search

A drop-in alternative to HotChocolate's default `BM25SearchProvider` that ranks `__search` results with OpenAI embeddings and stores them in SQLite (`sqlite-vec`). Opt-in. Drop-in. Same contract as BM25, different ranker.

## 1. Problem

HotChocolate's default `__search` is BM25 — a lexical inverted index over schema names and descriptions. BM25 nails exact matches (`User.email` → `User.email` at the top), but it misses intent queries that share no surface tokens with the schema text — *"find a user by their mail"* does not score `Query.userByEmail` highly unless the description happens to use the literal words *"by their mail"*.

A semantic provider closes that gap. It embeds every searchable coordinate at warmup, embeds each query at request time, and ranks by cosine similarity. AI agents introspecting a schema get a far richer match for natural-language input — at the cost of an external API dependency, network latency on the query path, and persisted state. The provider must:

- Honor the existing `ISchemaSearchProvider` contract bit-for-bit (cursor format, score range, exception types, `pathsToRoot` semantics). A consumer flipping `BM25SearchProvider` → semantic provider should see the same shape of results back.
- Be opt-in. BM25 stays the default; semantic ships in a separate package.
- Persist embeddings across restarts and hot reloads keyed by a schema fingerprint, so re-embedding only happens when the schema actually changes.
- Survive Fusion hot reload with no in-flight request churn.
- Fail loudly on misconfiguration. No silent fallback to BM25 if the user opted in to semantic.

## 2. Constraints pulled from the codebase

Recorded so every decision below traces back to a real anchor.

1. **`ISchemaSearchProvider` is `ValueTask`-based with `CancellationToken`.** Cursor is opaque (`string?`). Scores are `[0,1]` or null. `SchemaSearchResult.Cursor` is per-result.
2. **`BM25SearchProvider` is registered via `TryAddSingleton`** in Core (`SchemaBuilder.Setup.cs:608-613`) and Fusion (`FusionRequestExecutorManager.cs:411-416`). Our extension uses `services.Replace<ISchemaSearchProvider>(...)` to override cleanly.
3. **`SchemaIndexer.Index(schema)`** (`HotChocolate.Types`, currently `internal`) emits `(SchemaCoordinate, name+" "+description)` documents *and* the reverse-adjacency map needed for `pathsToRoot`. Both are the seam to reuse.
4. **`IRequestExecutorWarmupTask` with `ApplyOnlyOnStartup = false`** runs at executor build and again on every Fusion hot reload. Warmup blocks the executor becoming visible; in-flight requests on the prior executor continue under Fusion's grace-period dispose.
5. **`SchemaFormatter.FormatAsString(schema, deterministicOpts)`** is the only stable schema fingerprint source. Configure with `OrderTypesByName=true`, `OrderFieldsByName=true`, `PrintSpecScalars=false`, `PrintSpecDirectives=false`.
6. **`HotChocolate.Types.csproj` already grants `InternalsVisibleTo` to ~30 shipped NuGets** (`HotChocolate.AspNetCore`, `.Caching`, `.Data`, `.CostAnalysis`, etc.) — not just test projects. Adding ours follows precedent.
7. **`Microsoft.Extensions.AI` is the .NET embedding-abstraction standard in 2026.** `IEmbeddingGenerator<string, Embedding<float>>` is implemented by `Microsoft.Extensions.AI.OpenAI`, `.AzureOpenAI`, `.Ollama`, and community providers. Hardcoding the raw `OpenAI` SDK locks out every non-OpenAI deployment.
8. **`Microsoft.Extensions.VectorData` is GA on the 10.x line (current 10.6.0, May 2026).** `VectorStoreCollection<TKey,TRecord>` is the .NET vector-store standard. Reinventing a custom three-method interface for it post-GA is hard to justify.
9. **`sqlite-vec` has no first-class single NuGet** for native binaries as of mid-2026. The connector packages (`Microsoft.SemanticKernel.Connectors.SqliteVec` — pending rename to `Microsoft.Extensions.VectorData.SqliteVec`) handle the SQL, but binary distribution is on us.

## 3. The four approaches we considered (and what we took from each)

Four architects proposed competing designs; each was cross-reviewed. Detailed write-ups live in `.work/plan/`. Summary:

| Approach | Bet | Why we kept it / dropped it |
|---|---|---|
| **A — sqlite-vec + persistent fingerprinted cache, OpenAI SDK direct** | Performance over portability; persist by default | **Kept:** persistence-by-default keyed by fingerprint; atomic `Interlocked.Exchange` snapshot swap with grace-period dispose; explicit failure modes. **Dropped:** hardcoded OpenAI SDK (closes off Azure / Ollama / on-prem); silent `FallbackToBM25=true` default (footgun); under-specified vec0 DDL (mixed column types + default L2 metric). |
| **B — MEAI + in-memory cosine, optional SQLite cache** | Portability over persistence; SIMD scan over `float[]` | **Kept:** commit to `IEmbeddingGenerator` as the abstraction; in-memory store as a useful test vehicle. **Dropped:** inverts the user's stated requirement (SQLite as primary search index, not a persistence-only cache); re-embeds on every hot reload by default; doesn't handle hot-swap atomicity. |
| **C — Hybrid BM25 + embedding rerank with RRF fusion** | Combine lexical and semantic for best-of-both | **Dropped entirely.** Scope creep — user asked for semantic search, not a fused ranker. Requires public-API changes to BM25 internals. Latency is dominated by the OpenAI embed call regardless, so the BM25 channel adds complexity for marginal gain on the typical query mix. Hybrid is best shipped later as a composition wrapper *on top of* a clean semantic provider, not as the v1 deliverable. |
| **D — Two-axis `IEmbeddingGenerator` × `IVectorStore` orchestrator** | Pluggability at both seams; one orchestrator, swappable parts | **Kept:** the orchestrator shape; the fluent `.UseOpenAI() / .UseSqliteStore()` builder; the symmetric Fusion extension. **Dropped:** custom `IVectorStore` interface (reinvents `VectorStoreCollection`, which is now GA); hand-waved warmup failure mode; hand-waved registration-time validation. |

The synthesis: **D's shape + A's persistence and atomicity + MEAI's GA `VectorStoreCollection` instead of a custom interface.**

Detailed criticism that drove the synthesis:
- `.work/plan/review-sqlite-vec-persistent.md`
- `.work/plan/review-meai-inmemory.md`
- `.work/plan/review-hybrid-rerank.md`
- `.work/plan/review-two-axis.md`
- `.work/plan/final-review.md` (against this synthesized plan)
- `.work/plan/devils-advocate.md` (against this synthesized plan)

The devil's-advocate review of this plan made two points we acted on: the cursor design was over-engineered (we now match BM25's 4-byte cursor), and the warmup failure default deserved a strong defense (it's there in §7). Its broader objection — "ship a sample, not a feature" — is noted; the user explicitly asked for a provider implementation.

## 4. Architecture

```
                       ┌─────────────────────────────────────────────────────┐
                       │              ISchemaSearchProvider                  │
                       │                                                     │
                       │       SemanticSchemaSearchProvider                  │
                       │       (single implementation)                       │
                       │                                                     │
                       │   • EnsureIndexAsync(ct)   ← from warmup task       │
                       │   • SearchAsync(...)        ← per request           │
                       │   • GetPathsToRootAsync()   ← in-memory BFS         │
                       │                                                     │
                       │   _snapshot : volatile SchemaIndexSnapshot          │
                       │     ├ Fingerprint  (string)                         │
                       │     ├ ReverseMap   (for pathsToRoot)                │
                       │     ├ Collection   (bucket bound to model+dims)     │
                       │     └ FrozenOptions (snapshotted at build time)     │
                       └────────┬───────────────────────────────┬────────────┘
                                │                               │
              MEAI 10.x         │                               │ MEAI VectorData 10.x
                                ▼                               ▼
        ┌────────────────────────────────────┐   ┌──────────────────────────────────────┐
        │ IEmbeddingGenerator<string,        │   │ VectorStoreCollection<               │
        │   Embedding<float>>                │   │    string, SchemaEmbeddingRecord>    │
        │                                    │   │                                      │
        │ Implementations (user-picked):     │   │ Implementations (user-picked):       │
        │   OpenAI (default .UseOpenAI())    │   │   SqliteVec (default .UseSqliteStore)│
        │   AzureOpenAI, Ollama, anything    │   │   InMemory (default tests/AOT)       │
        │   else MEAI ships                  │   │   Qdrant / Postgres / Cosmos / …     │
        └────────────────────────────────────┘   └──────────────────────────────────────┘

                       ┌─────────────────────────────────────────────────────┐
                       │   SemanticSearchWarmupTask                          │
                       │     : IRequestExecutorWarmupTask                    │
                       │     ApplyOnlyOnStartup = false                      │
                       └────────────────────────────────────┬────────────────┘
                                                            │
                                                            ▼
                       ┌─────────────────────────────────────────────────────┐
                       │   SchemaIndexer.Index(schema)  (HC.Types, internal) │
                       │   SchemaFingerprinter           (this package)      │
                       └─────────────────────────────────────────────────────┘
```

### 4.1 Why these specific shapes

- **One orchestrator, two swap points.** `SemanticSchemaSearchProvider` is the only `ISchemaSearchProvider` implementation we ship. The swap points are MEAI's `IEmbeddingGenerator<,>` (any provider) and MEAI's `VectorStoreCollection<,>` (any store). 80% of users wire `OpenAI + SqliteVec` and never see the abstractions. The 20% who run Ollama-offline-dev / Qdrant-in-prod / Azure-OpenAI-on-managed-identity pay no extra cost because nothing about the orchestrator changes.
- **No custom `IVectorStore` interface.** Approach D proposed one; the review rejected it after VectorData hit GA. We use the standard types and ship one record type:
  ```csharp
  internal sealed class SchemaEmbeddingRecord
  {
      [VectorStoreKey]                    public required string Id          { get; init; }   // "{fingerprint}|{coordinate}"
      [VectorStoreData(IsIndexed = true)] public required string Fingerprint { get; init; }
      [VectorStoreData]                   public required string Coordinate  { get; init; }
      [VectorStoreVector]                 public required ReadOnlyMemory<float> Embedding { get; init; }
  }
  ```
- **Runtime dimensions handled at the collection level, not the attribute.** `[VectorStoreVector(Dimensions = 1536)]` is compile-time; our dimensions are runtime. We use MEAI's **fluent record-definition API** (`VectorStoreCollectionDefinition`) to build the definition with runtime dims, and we name the collection `hc_embeddings__{Hash(model)}__{dims}` so different `(model, dims)` configurations never share a bucket. Each bucket is its own KNN namespace; a query-vector dimension mismatch becomes a clean "collection not found" rather than silent garbage.
- **Atomic snapshot swap.** The provider holds a single `SchemaIndexSnapshot` reference; warmup builds a new one off-thread and swaps with `Interlocked.Exchange`. The old snapshot is `Dispose()`d after a 30 s grace period so in-flight queries finish. Reads use `Volatile.Read` — no lock on the hot path.
- **Options frozen into the snapshot.** Final review caught this: `ScoreNormalization` and other options could change at runtime via `IOptionsMonitor`. We snapshot them at warmup so a query's behavior stays consistent for the lifetime of its snapshot. Cursor encoding does not depend on options, so config reload never invalidates outstanding cursors.

### 4.2 Public API

```csharp
builder.AddGraphQLServer()
    .AddSemanticSchemaSearch(o =>
    {
        o.WarmupFailureMode  = WarmupFailureMode.ThrowAndFailExecutor;   // default
        o.WarmupTimeout      = TimeSpan.FromSeconds(60);
        o.MaxQueryLength     = 1024;                                      // mirrors BM25
        o.ScoreNormalization = ScoreNormalization.TopRelative;            // default, matches BM25
        o.BatchSize          = 64;                                        // inputs per embed request at warmup
        o.MaxConcurrency     = 4;                                         // parallel batches at warmup
    })
        .UseOpenAI(c =>
        {
            c.ApiKey     = builder.Configuration["OpenAI:ApiKey"];        // or OPENAI_API_KEY env var
            c.Model      = "text-embedding-3-small";
            c.Dimensions = 1536;                                           // 512 reduces cost ~3x
        })
        .UseSqliteStore("Data Source=schema-embeddings.db");
```

`.UseOpenAI(...)` and `.UseSqliteStore(...)` are required. Validation runs at registration time via an `IValidateOptions<>` that fails fast on missing slots — not at first request. Alternative wirings (no orchestrator change):

```csharp
// Azure OpenAI with managed identity
.UseAzureOpenAI(c => { c.Endpoint = "..."; c.Deployment = "embed-3-small"; c.Credential = new DefaultAzureCredential(); })
.UseSqliteStore("...");

// Offline dev with Ollama + in-memory
.UseEmbeddingGenerator(sp => sp.GetRequiredKeyedService<IEmbeddingGenerator<string,Embedding<float>>>("ollama"))
.UseInMemoryStore();

// Host already has MEAI VectorStore wired (e.g. Qdrant)
.UseOpenAI(...)
.UseVectorStore(sp => sp.GetRequiredService<VectorStore>())
```

Fusion symmetry: `HotChocolate.Fusion.Search.Semantic` exposes the same builder on the gateway builder; same `services.Replace<ISchemaSearchProvider>` pattern; same warmup task; same hot-reload semantics.

## 5. Request flow

### 5.1 Warmup (executor build + Fusion hot reload)

```
SemanticSearchWarmupTask.WarmupAsync(executor, ct)
    │
    ▼
SemanticSchemaSearchProvider.EnsureIndexAsync(ct)
    │
    ├─ schema      = executor.Schema
    ├─ docs, rmap  = SchemaIndexer.Index(schema)                        [existing in HC.Types]
    ├─ fingerprint = "v1:" + XxHash64Hex(SchemaFormatter.FormatAsString(schema, deterministic))
    ├─ bucketName  = $"hc_embeddings__{Hash(model)}__{dims}"
    ├─ collection  = vectorStore.GetCollection<string, SchemaEmbeddingRecord>(bucketName, definition)
    ├─ await collection.EnsureCollectionExistsAsync(ct)
    │
    ├─ cacheHit = await collection.GetAsync(r => r.Fingerprint == fingerprint).AnyAsync(ct)
    │
    ├─ if cacheHit:
    │     metric.embedding_cache_hit.inc()
    │
    ├─ else:
    │     // batch + parallelism + per-batch transaction so partial failure is resumable
    │     toEmbed = await collection.GetAsync(r => r.Fingerprint == fingerprint)
    │                                .Select(r => r.Coordinate)
    │                                .ToHashSetAsync(ct)
    │     todo    = docs.Where(d => !toEmbed.Contains(d.Coordinate.ToString())).ToList()
    │
    │     foreach batch in todo.Chunk(BatchSize):
    │         vectors = await embedGen.GenerateAsync(batch.Texts, opts, ct)
    │         records = Zip(batch, vectors).Select(toRecord(fingerprint))
    │         await collection.UpsertAsync(records, ct)            // commits per batch
    │
    ├─ await retention.PruneOldFingerprintsAsync(collection, fingerprint, keep: 2, ct)
    │
    ├─ frozenOpts  = options.Snapshot()                                  // freeze for snapshot lifetime
    ├─ newSnapshot = new SchemaIndexSnapshot(fingerprint, rmap, collection, frozenOpts)
    ├─ old         = Interlocked.Exchange(ref _snapshot, newSnapshot)
    └─ if old is not null: _ = DisposeAfterGraceAsync(old, gracePeriod: 30s)
```

The cache-miss path is **resumable across warmup failures**. If batch 30 of 50 fails on a network blip, the embedded rows for batches 1-29 are already committed. The next warmup walks `collection.GetAsync(r => r.Fingerprint == fp)` to find what's already done and only embeds the gap. This addresses a flaw the final review identified.

### 5.2 Query path

```
SearchAsync(query, first, after, minScore, ct):

    1. validate query.Length <= snapshot.FrozenOpts.MaxQueryLength       → SearchQueryTooLargeException
    2. snapshot = Volatile.Read(ref _snapshot)
       if snapshot is null: throw InvalidOperationException("executor not warmed")   // defensive; warmup blocks visibility
    3. decode `after` (Base64 of int32 offset)                            → InvalidSearchCursorException on malformed
       offset = decoded value or 0
    4. queryVec = (await embedGen.GenerateAsync(new[] { query }, opts, ct))[0].Vector
    5. k = Math.Min(150, (offset + first) * 2 + 10)
    6. hits = await snapshot.Collection.SearchAsync(
                  queryVec, k,
                  new VectorSearchOptions<SchemaEmbeddingRecord> {
                      Filter = r => r.Fingerprint == snapshot.Fingerprint,
                      Top = k,
                  }, ct).ToListAsync(ct)
    7. raw = hits.Select(h => (h.Record.Coordinate, Math.Max(0f, (float)h.Score)))   // clamp cosine to [0,1]
    8. final = snapshot.FrozenOpts.ScoreNormalization switch {
           TopRelative   => DivideByMax(raw, minScore),                  // matches BM25's contract
           CosineAbsolute => raw.Where(r => r.Score >= (minScore ?? 0)),
       }
    9. page = final.Skip(offset).Take(first)
   10. return page.Select((r, i) => new SchemaSearchResult(
              new SchemaCoordinate(r.Coordinate),
              r.Score,
              cursor: EncodeCursor(offset + i + 1)))
```

Cursor is **`Base64(BitConverter.GetBytes(int32 offset))`** — identical encoding to BM25, four bytes. Final review and devil's advocate both flagged that a versioned/hashed cursor was over-engineering; BM25's design lets cursors survive harmlessly across hot reload (offset into the new ranking, which may differ but doesn't error). We adopt BM25-parity for true drop-in compatibility.

### 5.3 `GetPathsToRootAsync`

Identical to BM25's: BFS over `snapshot.ReverseMap`, capped at 5 shortest-first paths. Reuses the same internal helper. No OpenAI call, no vector-store call.

## 6. Score normalization — `TopRelative` default

The existing contract (research.md §5) and BM25 implementation establish **top result = 1.0**. Existing tests (`Core/test/Execution.Tests/SemanticIntrospectionTests.cs`, `Fusion/test/Fusion.AspNetCore.Tests/SemanticIntrospectionTests.cs`) assert this. A user flipping `BM25SearchProvider` → semantic must not see their `min_score = 0.7` filters silently change semantics. We default to `TopRelative` (raw cosine ÷ max raw cosine within the result set) for contract parity.

`CosineAbsolute` (cosine similarity unclipped, except the `[-1,1] → [0,1]` step) is opt-in for callers who specifically want stable cross-query thresholds — typically AI agents tuning relevance. The devil's-advocate argued this should be the default for the "AI-agent introspection" use case; we disagree because the API contract has a documented invariant we shouldn't unilaterally redefine, and `CosineAbsolute` is a single-line opt-in for those who need it.

## 7. Failure modes

| Failure | When | Behavior |
|---|---|---|
| `IEmbeddingGenerator` throws at warmup | Cold cache miss, executor not yet live | `WarmupFailureMode`. Default `ThrowAndFailExecutor`: executor never goes live, host crashes / health check fails — loud. Alternative `DegradeToBM25WithLoudWarning`: log `LogLevel.Error`, emit `hotchocolate.semantic_search.degraded` OTel counter, install a BM25 fallback snapshot. **No silent fallback.** |
| `IEmbeddingGenerator` throws on query | After successful warmup | Throw `EmbeddingProviderTransientException` mapped to GraphQL error with `extensions.code = "EMBEDDING_PROVIDER_UNAVAILABLE"`. Never mid-flight degrade to BM25 — that would silently change ranking for a single request. |
| Wrong-dimensional vector returned | First embed result | Throw `EmbeddingDimensionMismatchException` (expected vs actual). Fast fail. |
| `VectorStoreCollection` throws at warmup | Cold path | Honor `WarmupFailureMode`. Corrupt-file detection (`SQLITE_CORRUPT`) renames file to `<path>.corrupt.<unix>` and retries once with empty DB before giving up. |
| `vec0` extension fails to load | Provider construction | Throw with actionable message: RID attempted, path searched, link to docs. No silent fallback. |
| OpenAI API key missing | `BuildServiceProvider()` | `IValidateOptions<>` fails at registration time. App fails to start with "OpenAI:ApiKey not configured". |
| Cancellation during warmup | Any await | Propagate `OperationCanceledException`. Partial state is discarded (no `Interlocked.Exchange` happens). Batches already upserted survive — next warmup resumes. |
| Hot reload while warmup-1 still running | Two concurrent warmups | Both build; last `Interlocked.Exchange` wins; earlier snapshot disposed after grace period. |
| Stale cursor after hot reload | User holds cursor across fingerprint change | Offset is still numerically valid — points into the new ranking. Same behavior as BM25 today. Documented. |
| Multi-tenant (one process, many schemas) | Multiple executors built in same host | DI registration is per-executor; each gets its own provider singleton. Snapshots don't cross-contaminate. Vector-store *file* may be shared because every row carries its fingerprint and KNN is filtered. |

The default `WarmupFailureMode.ThrowAndFailExecutor` will surprise some operators. The defense: a user who explicitly opts in to semantic search and silently runs on BM25 has a debugging nightmare on their hands. Loud failure surfaces config errors at the moment a deploy happens — not in production telemetry six hours later when ranking quality is "weird." For users who genuinely need degradation, `DegradeToBM25WithLoudWarning` is a one-line opt-in and emits an OTel counter so alerts can fire.

## 8. Schema fingerprint

```
fingerprint = "v1:" + XxHash64Hex(
    SchemaFormatter.FormatAsString(schema, deterministicOptions)
)
```

`deterministicOptions = new SchemaFormatterOptions { OrderTypesByName=true, OrderFieldsByName=true, PrintSpecScalars=false, PrintSpecDirectives=false }`.

The `"v1:"` prefix is a scheme version. If we later change *what* feeds into the hash (e.g. include argument signatures in the indexed text), we bump to `"v2:"`. The retention policy evicts entries with mismatched scheme prefixes at the next warmup — clean migration story.

Model name and dimensions are **not** in the fingerprint. They're encoded in the *collection name* (`hc_embeddings__{Hash(model)}__{dims}`), which gives stronger isolation: two `(model, dims)` configurations never share a `vec0` virtual table, so a query vector can't be cosine-compared against an incompatible bucket.

## 9. Code reuse from `HotChocolate.Types`

Two things to share with BM25:
- `SchemaIndexer.Index(schema)` — the schema walker that emits documents and the reverse adjacency map.
- The `pathsToRoot` BFS helper.

Both are currently `internal` in `HotChocolate.Types`. We add `InternalsVisibleTo("HotChocolate.Types.Search.Semantic")` — the same pattern already in use for ~30 other shipped NuGets in this repo (verified). No new public API.

If a maintainer prefers a narrow public seam, the fallback is to extract `public static class SchemaSearchIndexing.Index(...)` returning a public `SchemaIndexResult` record. Both options are mechanical; `InternalsVisibleTo` is preferred because it matches existing patterns and ships fewer publicly-stable surfaces.

## 10. Package layout

```
src/HotChocolate/Core/src/Types.Search.Semantic/                 [NEW]
  HotChocolate.Types.Search.Semantic.csproj
    PackageRefs:
      Microsoft.Extensions.AI                                    (abstractions only)
      Microsoft.Extensions.VectorData.Abstractions
    ProjectRefs:
      HotChocolate.Types                                         (InternalsVisibleTo grant)
      HotChocolate.Types.Abstractions
      HotChocolate.Execution.Abstractions
  Provider/
    SemanticSchemaSearchProvider.cs
    SchemaIndexSnapshot.cs
    SchemaEmbeddingRecord.cs
    SchemaFingerprinter.cs
    SemanticSearchWarmupTask.cs
    Cursor.cs                                                    (4-byte offset, BM25-parity)
  Configuration/
    SemanticSchemaSearchOptions.cs
    WarmupFailureMode.cs
    ScoreNormalization.cs
    ISemanticSchemaSearchBuilder.cs
    SemanticSchemaSearchBuilder.cs
    SemanticSchemaSearchServiceCollectionExtensions.cs           (.AddSemanticSchemaSearch)
    SemanticSchemaSearchValidator.cs                             (IValidateOptions<>)
  Retention/
    RetentionPolicy.cs

src/HotChocolate/Core/src/Types.Search.Semantic.OpenAI/          [NEW]
  PackageRefs: Microsoft.Extensions.AI.OpenAI
  OpenAIEmbeddingExtensions.cs                                   (.UseOpenAI, .UseAzureOpenAI)

src/HotChocolate/Core/src/Types.Search.Semantic.Sqlite/          [NEW]
  PackageRefs: Microsoft.Extensions.VectorData.SqliteVec
               (currently named Microsoft.SemanticKernel.Connectors.SqliteVec — pin at impl time)
  SqliteVectorStoreExtensions.cs
  runtimes/{linux-x64,linux-arm64,linux-musl-x64,osx-x64,osx-arm64,win-x64,win-arm64}/native/
    vec0.{so,dylib,dll}                                          (seven RIDs)

src/HotChocolate/Fusion/src/Fusion.Search.Semantic/              [NEW]
  FusionSemanticSchemaSearchExtensions.cs                        (mirror builder on Fusion side)

test/                                                            [NEW test projects]
  HotChocolate.Types.Search.Semantic.Tests/
    FakeEmbeddingGenerator.cs                                    (deterministic hash → vector)
    SemanticSchemaSearchProviderTests.cs
    SchemaFingerprinterTests.cs
    CursorTests.cs
    WarmupFailureModeTests.cs
    HotReloadSwapTests.cs                                        (incl. Windows file-lock case)
  HotChocolate.Types.Search.Semantic.Sqlite.Tests/
    SqliteSchemaTests.cs                                         (dumps DDL, asserts auxiliary + cosine)
    SqliteRetentionTests.cs
    NativeBinaryLoadTests.cs                                     (per-RID, skipped if binary absent)
  HotChocolate.Fusion.Search.Semantic.Tests/
    FusionSemanticSearchTests.cs                                 (HTTP-driven, mirrors existing pattern)
```

Three runtime packages + one Fusion symmetry package. The split is justified by dependency cost: a user picking Ollama doesn't pay for `Microsoft.Extensions.AI.OpenAI`; a user picking in-memory or Qdrant doesn't pay for `vec0` native-binary distribution. Devil's advocate argued for one package; we keep three because the dependency-cost separation is real and the cross-package surface is small.

## 11. Native binary distribution

Ship `vec0.{so,dylib,dll}` under `runtimes/{rid}/native/` for seven RIDs:
- `linux-x64`, `linux-arm64`, `linux-musl-x64` (Alpine — the most common .NET container base; final review caught this gap in approach A's four-RID plan)
- `osx-x64`, `osx-arm64`
- `win-x64`, `win-arm64`

Expose `SqliteVecBinaryLoader.RegisterCustomBinary(string path)` for users on uncommon RIDs (PowerPC, FIPS-compliant variants, etc.). Document the gap in `README.md` of the SQLite package. The error when a binary isn't found is actionable — it includes the RID, the path searched, and a link to the docs page with the manual loader call.

CI uses `docker buildx` to verify binary loading on each Linux RID; macOS and Windows verify on hosted runners.

## 12. Cost & latency budget

Typical 200-coordinate schema, `text-embedding-3-small` @ 1536 dims, ~30 tokens/doc (description-rich; the prior estimate of 10 tokens was undershoot per final review):

| Scenario | Wall-clock | $ |
|---|---|---|
| Cold start (fingerprint miss) | ~600 ms (2 batches × ~300 ms with parallelism + SQLite writes) | $0.00012 (200 × 30 tokens × $0.02/1M) |
| Warm start (fingerprint hit) | ~20 ms (SQLite open + reverse map + cache-hit check) | $0 |
| Per query (no cursor) | ~100 ms (dominated by OpenAI embed) + ~1 ms KNN | ~$0.0000004 |
| Per query (with cursor, same query) | ~100 ms + ~1 ms (re-embed, slice the new top-k) | ~$0.0000004 |
| Hot reload (matching fingerprint) | ~20 ms | $0 |
| Hot reload (schema changed) | ~600 ms | $0.00012 |

For a 10k-coordinate federated supergraph, cold start scales to ~30 s and ~$0.006 per fingerprint. Query cost is identical regardless of schema size — one embed call per query.

Devil's advocate correctly noted persistence saves only cents per restart. We keep it anyway because (a) the implementation cost is modest given MEAI's connector does the heavy lifting, (b) it eliminates the OpenAI dependency from the boot path entirely after first build, (c) it makes hot reloads from Fusion zero-cost in the common "config didn't actually change" case.

## 13. Phases

1. **P1 — Core provider, in-memory store, fakes-only.** Build `SemanticSchemaSearchProvider`, `SchemaIndexSnapshot`, `Cursor`, `SchemaFingerprinter`, fakes, warmup task, options/builder/validator. Use MEAI's `InMemoryVectorStore` for tests. Acceptance: green test suite covering cursor parity with BM25, warmup failure modes, atomic snapshot swap, fingerprint stability under reorderings, `pathsToRoot` parity. **No network calls in this phase's tests.**

2. **P2 — OpenAI extension package.** `HotChocolate.Types.Search.Semantic.OpenAI` with `.UseOpenAI()` / `.UseAzureOpenAI()`. Integration tests behind `OPENAI_API_KEY`, skipped in default CI.

3. **P3 — SQLite store package + binary distribution.** `HotChocolate.Types.Search.Semantic.Sqlite` with `.UseSqliteStore()`. Bundle `vec0` natives for seven RIDs. **Acceptance includes:** a `SqliteSchemaTests` test that dumps the actual `CREATE VIRTUAL TABLE` DDL from a built collection and asserts both `auxiliary` column syntax for the non-vector columns and `distance=cosine` (or whichever vec0 syntax the connector uses for cosine). This is a real check, not "we trust MEAI" — it caught a P0 bug in approach A and we don't want to recreate it.

4. **P4 — Fusion symmetry.** `HotChocolate.Fusion.Search.Semantic` mirrors the API. Hot-reload swap tests against a `CreateGatewayAsync()` fixture, matching `Fusion/test/Fusion.AspNetCore.Tests/SemanticIntrospectionTests.cs`.

5. **P5 — Docs, samples, release.** End-user docs covering: enabling, model + dimension selection, key management (env / Key Vault / managed identity), cost expectations, `WarmupFailureMode` / `ScoreNormalization` semantics, migration from BM25 (cursor behavior, score-normalization differences in `CosineAbsolute` mode, opt-out path). A `samples/SemanticSearch/` showing OpenAI + SQLite, Ollama + InMemory, and Azure-OpenAI + Qdrant side-by-side.

## 14. Open questions worth flagging before P1 starts

1. **Query-embedding cache?** Pagination re-embeds the query string. For high-QPS agent traffic that's wasteful. A small process-local LRU keyed by query string would cut latency in half on repeat-paginate. Risks: cache growth, model-rotation invalidation. **Defer to v2** — keep v1 stateless on the query path.
2. **Indexed text composition.** We use the same `"name description"` BM25 uses (via `SchemaIndexer`). Adding field arguments, type kind, return-type hints could improve semantic recall. **Defer to v2 (`v2:` fingerprint prefix)** to keep BM25 text-parity in v1.
3. **`Microsoft.Extensions.VectorData.SqliteVec` package rename.** The connector currently ships as `Microsoft.SemanticKernel.Connectors.SqliteVec` with a rename in flight. We pin to whatever's current at P3 implementation time and document the version in the package README.
4. **Hybrid as a future composition wrapper.** Approach C was rejected as a v1 scope. If users ask for it, ship `HotChocolate.Types.Search.Hybrid` as a wrapper that composes any two `ISchemaSearchProvider`s with RRF — orthogonal to this package, not blocking.
