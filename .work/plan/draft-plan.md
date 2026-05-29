# OpenAI + SQLite Embedding `ISchemaSearchProvider` — Draft Plan

## 0. The problem

HotChocolate ships a default `ISchemaSearchProvider` backed by BM25 (a lexical inverted index over schema names + descriptions). BM25 is fast and offline, but it only matches surface tokens — `"how do I look up a user by their mail"` does not retrieve `Query.userByEmail` reliably unless the description happens to contain the literal words.

We need a second provider implementation, opt-in, that:
- Generates dense vector embeddings of every searchable schema coordinate via **OpenAI's embeddings API** at build/warmup time.
- Stores those vectors in **SQLite** (using `sqlite-vec` for KNN) keyed by a stable schema fingerprint so embeddings are reused across restarts and hot reloads with no API cost.
- Implements the existing `ISchemaSearchProvider` contract bit-for-bit: same `SchemaSearchResult` shape, same cursor semantics, same exception types, same `__search` / `__definitions` behavior. Drop-in replacement.

The provider must work in Core and Fusion. It must survive Fusion hot reload. It must fail loudly on misconfiguration and never silently degrade to BM25.

## 1. Key constraints from research and scouts

These shape every downstream decision; pulled from the scouts and the existing implementation.

1. **Contract is `ValueTask<IReadOnlyList<...>>` + `CancellationToken`** on both methods. Cursor is an opaque string. Scores are `[0,1]` or null. `SchemaSearchResult.Cursor` is per-result.
2. **`BM25SearchProvider` is registered via `TryAddSingleton`** in both Core (`SchemaBuilder.Setup.cs:608-613`) and Fusion (`FusionRequestExecutorManager.cs:411-416`). Our extension uses `services.Replace<ISchemaSearchProvider>(...)` to override cleanly.
3. **`SchemaIndexer.Index(schema)` (`HotChocolate.Types`) already produces** `(SchemaCoordinate, name+" "+description)` documents *and* the reverse-adjacency map needed for `pathsToRoot`. This is the shared seam.
4. **`IRequestExecutorWarmupTask` with `ApplyOnlyOnStartup = false`** runs at executor build and again on every Fusion hot reload. Warmup *blocks* the executor going live; in-flight requests on the previous executor continue under Fusion's grace-period dispose.
5. **`SchemaFormatter.FormatAsString(schema, deterministicOpts)`** is deterministic when configured with `OrderTypesByName=true`, `OrderFieldsByName=true`, `PrintSpecScalars=false`, `PrintSpecDirectives=false`. That's the only stable schema fingerprint source.
6. **`Microsoft.Extensions.AI` is the right embedding abstraction in 2026.** `IEmbeddingGenerator<string, Embedding<float>>` is implemented by `Microsoft.Extensions.AI.OpenAI`, `.AzureOpenAI`, `.Ollama`, and community providers. Hardcoding the raw `OpenAI` SDK locks out every non-OpenAI deployment.
7. **`Microsoft.Extensions.VectorData` hit 1.0 in mid-2025.** Its `IVectorStore` / `VectorStoreCollection<TKey,TRecord>` abstraction is the .NET-wide standard. Reinventing it for three methods is hard to justify post-1.0.
8. **`sqlite-vec` has no first-class NuGet** for native binaries as of mid-2026. Distribution is the dominant operational risk. Mitigation: ship binaries under `runtimes/{rid}/native/`, expose the loader as an extension point, and provide an in-memory store for users who cannot or will not ship `vec0`.
9. **Score normalization must match BM25's `top=1.0` convention** — the existing implementation, tests, and end-user examples (research.md §5) all assume the top hit scores 1.0. Diverging silently breaks `min_score` semantics for users who flip providers.

## 2. Cross-review consensus on the four approaches

| Approach | Strengths kept | Weaknesses dropped |
|---|---|---|
| **A — sqlite-vec + persistent fingerprinted cache, OpenAI SDK direct** | Persistence-by-default keyed by fingerprint; atomic `Interlocked.Exchange` hot-swap with grace-period dispose; rich cursor design (query-bound hash); detailed warmup pipeline | Hardcoded OpenAI SDK breaks the swap point users expect; `FallbackToBM25=true` default is a silent footgun; vec0 schema mixes searchable columns with metadata columns (must use sidecar table or `auxiliary` syntax); distance metric not pinned (defaults to L2, breaks the cosine math) |
| **B — MEAI generator + in-memory cosine, optional SQLite cache** | Right embedding abstraction (MEAI); SIMD scan is plenty fast for typical schemas; clean ergonomics | **Inverts the user's explicit ask** ("use SQLite to store and find"); hot-reload cost untenable when SQLite is opt-in (every reload re-embeds); atomicity gap on `_vectors` swap; misjudges schema size (OneGraph in the repo has ~64k searchable members) |
| **C — Hybrid BM25 + embedding reranker, RRF fusion** | RRF math is principled; "agreement wins" intuition useful | Scope creep — user did not ask for hybrid; first-stage truncation can hide synonym hits; requires public-API changes to BM25 that ChilliCream is unlikely to accept for an opt-in provider; latency dominated by OpenAI round-trip anyway, so BM25 adds little |
| **D — Two-axis (`IEmbeddingGenerator` × `IVectorStore`)** | Clean ergonomic builder; right pluggability seam; MEAI for generator | Reinvents `IVectorStore` despite MEAI 1.0; over-fragments into three packages; warmup failure mode hand-waved; "validate at BuildServiceProvider" not a real DI hook; cursor under hot reload silently wrong |

The synthesis: **D's shape + A's persistence and atomicity + reuse of `Microsoft.Extensions.VectorData.IVectorStore` (1.0) instead of D's custom interface + B's MEAI commitment**.

## 3. Final architecture

### 3.1 Components

```
                       ┌─────────────────────────────────────────────────────┐
                       │              ISchemaSearchProvider                  │
                       │                                                     │
                       │       SemanticSchemaSearchProvider                  │
                       │       (the only provider impl shipped)              │
                       │                                                     │
                       │   • EnsureIndexAsync(ct)   ← from warmup task       │
                       │   • SearchAsync(...)        ← per query             │
                       │   • GetPathsToRootAsync(...) ← in-memory BFS        │
                       │                                                     │
                       │   State (volatile snapshot, atomic-swapped):        │
                       │     SchemaIndexSnapshot {                           │
                       │       Fingerprint,                                  │
                       │       SchemaCoordinateGraph (reverseMap, rootTypes),│
                       │       VectorStoreCollection bound to this version   │
                       │     }                                               │
                       └────────┬───────────────────────────────┬────────────┘
                                │                               │
              uses (MEAI 1.0)   │                               │ uses (MEAI VectorData 1.0)
                                ▼                               ▼
        ┌────────────────────────────────────┐   ┌──────────────────────────────────────┐
        │ IEmbeddingGenerator<string,        │   │ VectorStoreCollection<               │
        │   Embedding<float>>                │   │    string,                           │
        │                                    │   │    SchemaEmbeddingRecord>            │
        │ Implementations:                   │   │ (Microsoft.Extensions.VectorData)    │
        │   OpenAI (default via              │   │                                      │
        │     .UseOpenAI())                  │   │ Implementations:                     │
        │   AzureOpenAI, Ollama,             │   │   SqliteVec (default via             │
        │   anything else MEAI ships         │   │     .UseSqliteStore())               │
        │                                    │   │   InMemory (for tests + AOT)         │
        └────────────────────────────────────┘   │   Qdrant / Postgres / Cosmos /       │
                                                 │   anything else MEAI ships           │
                                                 └──────────────────────────────────────┘

                       ┌─────────────────────────────────────────────────────┐
                       │   SemanticSearchWarmupTask                          │
                       │     : IRequestExecutorWarmupTask                    │
                       │     ApplyOnlyOnStartup = false                      │
                       └─────────────────────────────────────────────────────┘
                                │
                                ▼
                       ┌─────────────────────────────────────────────────────┐
                       │   SchemaIndexer.Index(schema) (existing in HC.Types)│
                       │     → documents + reverseMap                        │
                       │   SchemaFingerprinter (new, in our package)         │
                       │     → "v1:{xxhash64-of-canonical-SDL}"              │
                       └─────────────────────────────────────────────────────┘
```

### 3.2 Why this shape

1. **Reuse MEAI's `VectorStoreCollection<TKey,TRecord>` instead of a custom `IVectorStore`.** Post-1.0 it's the .NET vector-store standard. Records use attributes (`[VectorStoreKey]`, `[VectorStoreVector(Dimensions=N)]`, `[VectorStoreData]`). Our record:

    ```csharp
    internal sealed class SchemaEmbeddingRecord
    {
        [VectorStoreKey]            public required string  Id { get; init; }   // "{fp}|{coord}"
        [VectorStoreData(IsIndexed = true)] public required string Fingerprint { get; init; }
        [VectorStoreData]           public required string  Coordinate  { get; init; }
        [VectorStoreVector(Dimensions = 1536, DistanceFunction = DistanceFunction.CosineSimilarity)]
        public required ReadOnlyMemory<float> Embedding { get; init; }
    }
    ```

   Dimensions are fixed per-collection. We instantiate one collection per `(model, dimensions)` tuple, named like `hc_embeddings__text_embedding_3_small__1536`. The name is hashed-and-prefixed (not raw user input) so `text-embedding-3-small` and an Azure deployment name with colons/slashes all sanitize the same way.

2. **Single orchestrator (`SemanticSchemaSearchProvider`) instead of multiple.** No hybrid, no rerank, no in-memory fallback. The user asked for embedding-based vector search; that's what we ship. Composition wrappers can come later if the community wants them — they sit *above* this provider, not inside it.

3. **Warmup is blocking and authoritative.** First request after startup waits for the index. This is what `IRequestExecutorWarmupTask` is for. We never serve partial/empty results during warmup — if the executor is live, the index is live. Failure modes (§7) are explicit and never silent.

4. **Atomic snapshot swap from approach A.** The provider holds a single `SchemaIndexSnapshot` field; warmup builds a new snapshot off-thread and swaps via `Interlocked.Exchange`. The previous snapshot's `VectorStoreCollection` reference is disposed after a grace period so in-flight queries against the old executor finish cleanly. Reads use `Volatile.Read` — no lock on the hot path.

5. **Cursor design from approach A (improved).** Cursor = `Base64(1B version || 8B queryHash || 4B offset)`. The query hash is `XxHash64(fingerprint || model || dims || query || minScore || normalizationMode)`. Mismatched hash → `InvalidSearchCursorException` (immediate, clean error rather than silently wrong page). Same-hash cursors survive within a process. After hot reload the fingerprint changes → hash changes → cursor errors out, which is the right behavior.

### 3.3 Public API

```csharp
builder.AddGraphQLServer()
    .AddSemanticSchemaSearch(o =>
    {
        o.WarmupFailureMode  = WarmupFailureMode.ThrowAndFailExecutor; // default
        o.WarmupTimeout      = TimeSpan.FromSeconds(60);
        o.MaxQueryLength     = 1024;
        o.ScoreNormalization = ScoreNormalization.TopRelative;         // default, matches BM25
        o.BatchSize          = 64;                                      // embed N inputs per request
        o.MaxConcurrency     = 4;                                       // parallel batches at warmup
    })
        .UseOpenAI(c =>
        {
            c.ApiKey     = builder.Configuration["OpenAI:ApiKey"];      // or use env var
            c.Model      = "text-embedding-3-small";
            c.Dimensions = 1536;                                        // 512 reduces cost ~3×
        })
        .UseSqliteStore("Data Source=schema-embeddings.db");
```

The `.UseOpenAI(...) / .UseSqliteStore(...)` chain is a fluent builder. Both slots are required. Validation fires *at registration time* via `IPostConfigureOptions<SemanticSchemaSearchOptions>` + an `IValidateOptions<>` that fails fast if either slot is unfilled — not at first request. (Approach D hand-waved this; we don't.)

Alternative wirings (no code changes required):

```csharp
// Azure OpenAI
.UseAzureOpenAI(c => { c.Endpoint = ...; c.Deployment = "embed-3-small"; c.Credential = new DefaultAzureCredential(); })
.UseSqliteStore("...");

// Ollama (offline)
.UseEmbeddingGenerator(sp => sp.GetRequiredKeyedService<IEmbeddingGenerator<string,Embedding<float>>>("ollama"))
.UseInMemoryStore();

// Use a host-registered MEAI VectorStore (e.g. user already has Qdrant wired)
.UseOpenAI(...)
.UseVectorStore(sp => sp.GetRequiredService<VectorStore>())
```

Default is **OpenAI generator + SQLite (sqlite-vec) store**, matching the user's stated requirement.

### 3.4 Fusion symmetry

`HotChocolate.Fusion.Search.Semantic` exposes the same builder method on the Fusion request executor builder. Registration replaces Fusion's `TryAddSingleton<ISchemaSearchProvider, BM25SearchProvider>` via `services.Replace(...)`. The warmup task runs on every executor build *including* hot reload because of `ApplyOnlyOnStartup = false`. The atomic-swap design from §3.2 ensures hot reload never serves partial state.

## 4. Storage schema (sqlite-vec)

We let MEAI's SQLite vector connector own the DDL — it understands `sqlite-vec` virtual tables and the partitioning model. Conceptually it creates:

```sql
-- One vec0 virtual table per (model, dimensions) bucket
CREATE VIRTUAL TABLE IF NOT EXISTS hc_embeddings__text_embedding_3_small__1536
USING vec0(
    id           TEXT PRIMARY KEY,
    fingerprint  TEXT PARTITION KEY,           -- partitions so KNN scoped per schema version
    coordinate   TEXT,                          -- auxiliary column (returned but not searched)
    embedding    FLOAT[1536] DISTANCE=cosine
);
```

Notes that fix bugs the reviews flagged in approach A:
- **Distance metric is explicitly `cosine`.** Without this, `vec0` defaults to L2 and the score math is wrong. The MEAI connector sets this from the `DistanceFunction` attribute on the record.
- **Non-vector columns are `auxiliary` (or live in a sidecar table)** — they're not first-class searchable columns. The MEAI connector handles this automatically.
- **One bucket per `(model, dimensions)`.** Two collections never share a table; you can't accidentally query a 512-dim collection with a 1536-dim query vector.
- **Bucket cleanup** is a `RetentionPolicy` (default: keep 2 most recent fingerprints per bucket; old rows pruned on each successful warmup). Stale buckets (no rows referencing them) drop their virtual tables on a separate `Vacuum()` call exposed for ops.

The connector applies SQLite-level `PRAGMA journal_mode=WAL`, `synchronous=NORMAL`, `cache_size=10000`, `temp_store=MEMORY` on every connection.

## 5. Request and warmup flow

### 5.1 Warmup (executor build + hot reload)

```
SemanticSearchWarmupTask.WarmupAsync(executor, ct)
    │
    ▼
SemanticSchemaSearchProvider.EnsureIndexAsync(ct)
    │
    ├─ schema = executor.Schema
    ├─ docs, reverseMap = SchemaIndexer.Index(schema)      [existing in HC.Types]
    ├─ fingerprint = "v1:" + XxHash64(SchemaFormatter.FormatAsString(schema, deterministic))
    ├─ bucketName = $"hc_embeddings__{Hash(model)}__{dims}"
    ├─ collection = vectorStore.GetCollection<string, SchemaEmbeddingRecord>(bucketName)
    ├─ await collection.EnsureCollectionExistsAsync(ct)
    │
    ├─ var anyExisting = await collection.QueryAsync(r => r.Fingerprint == fingerprint).AnyAsync(ct)
    ├─ if (anyExisting):
    │     // cache hit. embedding cost = 0. Done in <10ms for 1k coordinates.
    │
    ├─ else:
    │     // cache miss. embed everything.
    │     foreach batch in docs.Chunk(BatchSize):           // BatchSize=64 by default
    │         vectors = await embedGen.GenerateAsync(batch.Texts, opts, ct)
    │         records = batch.Zip(vectors, (d, v) => new SchemaEmbeddingRecord {
    │             Id = $"{fingerprint}|{d.Coordinate}",
    │             Fingerprint = fingerprint,
    │             Coordinate = d.Coordinate.ToString(),
    │             Embedding = v.Vector,
    │         })
    │         await collection.UpsertAsync(records, ct)
    │
    ├─ await retention.PruneAsync(collection, fingerprint, ct)
    │
    ├─ newSnapshot = new SchemaIndexSnapshot(fingerprint, reverseMap, rootTypes, collection)
    ├─ old = Interlocked.Exchange(ref _snapshot, newSnapshot)
    └─ if (old is not null) _ = DisposeAfterGraceAsync(old, gracePeriod=30s)
```

Failure during warmup is governed by `WarmupFailureMode`:
- **`ThrowAndFailExecutor`** (default) — embed or store failures throw `OperationCanceledException` if `ct`, otherwise an `EmbeddingProviderInitializationException`. The executor never becomes live. Subsequent reload re-attempts.
- **`DegradeToBM25WithLoudWarning`** — log error at `LogLevel.Error` *and* emit an OTel counter `hotchocolate.semantic_search.degraded`, then replace the snapshot with a `BM25Fallback` snapshot that delegates to a freshly-constructed `BM25SearchProvider`. This is the *opt-in* alternative to the silent fallback that approach A defaulted to. We do not let users opt into degradation without an audible failure signal.

There is no third mode and no silent fallback.

### 5.2 Query path

```
SearchAsync(query, first, after, minScore, ct)
    │
    ├─ if (query.Length > MaxQueryLength) throw SearchQueryTooLargeException
    ├─ snapshot = Volatile.Read(ref _snapshot)             // captured for whole call
    ├─ if (snapshot is null) throw InvalidOperationException("executor not warmed up")
    │
    ├─ if (after is not null):
    │     decode → (version, queryHash, offset)
    │     if version != 1 or queryHash != ExpectedHash(query, snapshot.Fingerprint, ...):
    │         throw InvalidSearchCursorException
    │
    ├─ var queryVec = (await embedGen.GenerateAsync(new[] { query }, opts, ct))[0].Vector
    ├─ var k = Math.Min(150, (offset + first) * 2 + 10)
    ├─ var searchOpts = new VectorSearchOptions<SchemaEmbeddingRecord> {
    │     Filter = r => r.Fingerprint == snapshot.Fingerprint,
    │     Top = k,
    │   }
    ├─ var hits = await snapshot.Collection.SearchAsync(queryVec, k, searchOpts, ct).ToListAsync(ct)
    │
    ├─ // hits[*].Score is cosine similarity ∈ [-1, 1] (MEAI bounds it). Map → [0,1]:
    ├─ var raw = hits.Select(h => (h.Record.Coordinate, Math.Max(0f, (float)h.Score!)))
    │
    ├─ // Normalize per option (default: TopRelative to match BM25 contract):
    ├─ var normalized = ScoreNormalization switch {
    │     TopRelative   => DivideByMax(raw, minScore),
    │     CosineAbsolute => raw.Where(r => r.score >= (minScore ?? 0))
    │   }
    │
    ├─ var page = normalized.Skip(offset).Take(first)
    ├─ return page.Select((r, i) => new SchemaSearchResult(
    │       new SchemaCoordinate(r.Coordinate),
    │       score: r.Score,
    │       cursor: EncodeCursor(snapshot.Fingerprint, queryHash, offset + i + 1)
    │   ))
```

Cancellation propagates through both `GenerateAsync` and `SearchAsync`.

### 5.3 `GetPathsToRootAsync`

Identical to BM25's implementation — BFS over the snapshot's `reverseMap`, capped at 5 paths shortest-first. This is structural, not semantic, and shares a helper extracted into `HotChocolate.Types.Internal` (the same place BM25 lives). The provider does *not* go to OpenAI or the vector store for this method.

## 6. Score normalization — default to `TopRelative`

Reviews of approaches B and D agreed: existing tests (`Core/test/Execution.Tests/SemanticIntrospectionTests.cs`, `Fusion/test/Fusion.AspNetCore.Tests/SemanticIntrospectionTests.cs`) and end-user examples in research.md §5 assume **top result = 1.0**. A user who flips `BM25SearchProvider` → semantic provider should not have their `min_score = 0.7` filters silently change semantics. We default to `TopRelative` (divide by max raw cosine similarity within the result set, same as BM25's normalizer) and expose `CosineAbsolute` as an opt-in for callers who specifically want stable cross-query thresholds (e.g., AI agents tuning relevance).

This makes the provider a *true* drop-in for BM25, which the contract documents and reviewers correctly pointed out approaches B and D violated.

## 7. Failure modes — explicit and audible

| Failure | When | Behavior |
|---|---|---|
| `IEmbeddingGenerator` throws at warmup | Cold cache miss, executor not yet live | Honor `WarmupFailureMode`. Default: throw, executor fails to start, host crashes / health check fails. Loud. |
| `IEmbeddingGenerator` throws on query | After successful warmup | Throw `EmbeddingProviderTransientException` → GraphQL error with `extensions.code = "EMBEDDING_PROVIDER_UNAVAILABLE"`. **No mid-flight BM25 fallback** — that would silently change ranking for the caller. |
| Wrong-dimensional vector returned | First embed result during warmup | Throw `EmbeddingDimensionMismatchException` with expected vs actual. Fast fail. |
| `VectorStoreCollection` throws (disk full, locked, corrupted) at warmup | Cold path | Honor `WarmupFailureMode`. Default: throw. Corrupt-file detection (`SQLITE_CORRUPT`) renames file to `<path>.corrupt.<unix>` and retries once with empty DB before giving up. |
| `vec0` extension fails to load | Provider construction | Throw with actionable message including which RID was attempted, where binary was searched, link to docs. No silent fallback. |
| OpenAI API key missing | `BuildServiceProvider()` | `IValidateOptions<>` fails at registration time. App fails to start with a clear "OpenAI:ApiKey not configured" error. |
| Cancellation during warmup | Any await | Propagate `OperationCanceledException`. Partial state is discarded (no `Interlocked.Exchange` happens). Next warmup retries cleanly. |
| Hot reload while warmup-1 is still running | Two concurrent warmups | Both build; last `Interlocked.Exchange` wins; earlier snapshot disposed. No interleaving on the hot path because `_snapshot` is a single field. |
| Stale cursor after fingerprint change | User holds a cursor across hot reload | Cursor's hash binds to the old fingerprint; decode → mismatch → `InvalidSearchCursorException`. Clean error, not silently wrong results. |
| Multi-tenant (one process, many schemas) | Multiple executors built in same host | Each executor has its own `SemanticSchemaSearchProvider` singleton (DI scope is per-executor). Snapshots don't cross-contaminate. The vector store *file* can be shared because every row carries its fingerprint; KNN is filtered. |

## 8. Schema fingerprint

```
fingerprint = "v1:" + XxHash64Hex(
    SchemaFormatter.FormatAsString(schema, deterministicOptions)
)
```

`deterministicOptions = new SchemaFormatterOptions { OrderTypesByName = true, OrderFieldsByName = true, PrintSpecScalars = false, PrintSpecDirectives = false }`.

The `"v1:"` prefix is a scheme version. If we ever change *what* we feed into the hash (e.g. include description weighting), we bump to `"v2:"`. The vector store can then evict v1 rows by prefix match — clean migration story.

We deliberately do **not** include the model name or dimensions in the fingerprint. Those are part of the *collection name* (`hc_embeddings__{modelHash}__{dims}`), which already isolates them. Mixing them into the fingerprint would mean a `(model, dims)` change invalidates every fingerprint, even though within each `(model, dims)` collection the fingerprint still cleanly identifies the schema version.

## 9. Code reuse from `HotChocolate.Types`

We need `SchemaIndexer.Index(schema)` (returns documents and reverse map) and the `pathsToRoot` BFS. Both currently `internal` to `HotChocolate.Types`.

Approach: add `InternalsVisibleTo("HotChocolate.Types.Search.Semantic")` in `HotChocolate.Types`'s assembly attributes. Same pattern already used internally in graphql-platform. No new public API. If the maintainers prefer a narrow public seam, we extract `public static class SchemaSearchIndexing.Index(...)` and a `public sealed class SchemaCoordinateGraph` — both small, both stable. But the `InternalsVisibleTo` path is enough.

## 10. Package layout

```
src/HotChocolate/Core/src/Types.Search.Semantic/                 [NEW project]
  HotChocolate.Types.Search.Semantic.csproj
    PackageRefs:
      Microsoft.Extensions.AI                              (abstractions only)
      Microsoft.Extensions.VectorData.Abstractions
    ProjectRefs:
      HotChocolate.Types
      HotChocolate.Types.Abstractions
      HotChocolate.Execution.Abstractions

  Provider/
    SemanticSchemaSearchProvider.cs
    SchemaIndexSnapshot.cs
    SchemaEmbeddingRecord.cs
    SchemaFingerprinter.cs
    SemanticSearchWarmupTask.cs
    Cursor.cs
    Exceptions/
      EmbeddingDimensionMismatchException.cs
      EmbeddingProviderInitializationException.cs
      EmbeddingProviderTransientException.cs
  Configuration/
    SemanticSchemaSearchOptions.cs
    WarmupFailureMode.cs
    ScoreNormalization.cs
    ISemanticSchemaSearchBuilder.cs
    SemanticSchemaSearchBuilder.cs
    SemanticSchemaSearchServiceCollectionExtensions.cs   // .AddSemanticSchemaSearch(...)
    SemanticSchemaSearchValidator.cs                     // IValidateOptions<>
  Retention/
    RetentionPolicy.cs

src/HotChocolate/Core/src/Types.Search.Semantic.OpenAI/          [NEW project — thin .UseOpenAI() / .UseAzureOpenAI()]
  PackageRefs: Microsoft.Extensions.AI.OpenAI
  OpenAIEmbeddingExtensions.cs
  AzureOpenAIEmbeddingExtensions.cs

src/HotChocolate/Core/src/Types.Search.Semantic.Sqlite/          [NEW project — thin .UseSqliteStore()]
  PackageRefs: Microsoft.Extensions.VectorData.SqliteVec
                (or Microsoft.SemanticKernel.Connectors.SqliteVec until the rename ships)
  SqliteVectorStoreExtensions.cs
  runtimes/{linux-x64,linux-arm64,linux-musl-x64,osx-x64,osx-arm64,win-x64,win-arm64}/native/
    vec0.{so,dylib,dll}

src/HotChocolate/Fusion/src/Fusion.Search.Semantic/              [NEW project — Fusion symmetry]
  FusionSemanticSchemaSearchExtensions.cs

test/                                                            [NEW test projects]
  HotChocolate.Types.Search.Semantic.Tests/
    FakeEmbeddingGenerator.cs                            // deterministic hash → vector
    SemanticSchemaSearchProviderTests.cs
    SchemaFingerprinterTests.cs
    CursorTests.cs
    WarmupFailureModeTests.cs
    HotReloadSwapTests.cs
  HotChocolate.Types.Search.Semantic.Sqlite.Tests/
    SqliteRetentionTests.cs
    NativeBinaryLoadTests.cs                             // skipped on RIDs without binary
  HotChocolate.Fusion.Search.Semantic.Tests/
    FusionSemanticSearchTests.cs                         // HTTP-driven, mirrors existing pattern
```

Three packages (not D's four) — the orchestrator + provider, the OpenAI bindings, and the SQLite store. Three is the minimum where dependency cost is genuinely separable: a user picking Ollama doesn't pay for OpenAI dep; a user picking in-memory or Qdrant doesn't pay for `vec0` native binary distribution.

## 11. Native binary distribution

Ship `vec0.{so,dylib,dll}` under `runtimes/{rid}/native/` for the seven RIDs above. Reviewers correctly noted approach A's "four RIDs" misses Alpine (`linux-musl-x64`, the most common .NET container base) and Graviton (`linux-arm64`). We ship seven.

Beyond that, expose `VecExtensionLoader.RegisterCustomBinary(string path)` for users on uncommon RIDs (PowerPC, RHEL FIPS variants). Document the gap loudly. The error when the binary is missing is actionable: it includes the RID, the searched path, and a link to the docs page.

## 12. Cost & latency budget (200-coordinate schema, `text-embedding-3-small` @ 1536 dims)

| Scenario | Wall-clock | $ |
|---|---|---|
| Cold start (fingerprint miss) | ~250 ms (2 batches × ~150 ms with parallelism) | $0.00004 (200 docs × ~10 tokens × $0.02/1M) |
| Warm start (fingerprint hit) | ~10 ms (SQLite open + reverse map build) | $0 |
| Per query (no cursor) | ~100 ms (dominated by OpenAI embed) + ~1 ms KNN | ~$0.0000002 |
| Per query (with cursor, same query) | ~100 ms + ~1 ms (re-embeds and re-pages) | ~$0.0000002 |
| Hot reload (matching fingerprint, e.g. config-only change) | ~10 ms | $0 |
| Hot reload (new schema) | ~250 ms | $0.00004 |

Even at the upper bound of a 10k-coordinate federated supergraph, cold start is ~12 seconds for warmup (still amortized once per fingerprint per cache) and ~$0.002 per fingerprint. Query cost is identical — one embed call per query regardless of schema size.

## 13. Phases

1. **P1 — Core provider, in-memory store, fakes-only.** Build `SemanticSchemaSearchProvider`, `SchemaIndexSnapshot`, `Cursor`, `SchemaFingerprinter`, fakes, the warmup task, and the options/builder/validator. Use MEAI's `InMemoryVectorStore` so we can ship tests without `vec0`. End state: green test suite covering cursor, warmup failure modes, atomic swap, fingerprint stability, `pathsToRoot` parity with BM25.
2. **P2 — OpenAI extension package.** Add `HotChocolate.Types.Search.Semantic.OpenAI` with `.UseOpenAI()` / `.UseAzureOpenAI()`. Integration tests behind an `OPENAI_API_KEY` env var, skipped in default CI.
3. **P3 — SQLite store package + binary distribution.** Add `HotChocolate.Types.Search.Semantic.Sqlite` with `.UseSqliteStore()`. Bundle `vec0` native binaries for seven RIDs. CI matrix that smoke-tests binary loading on each RID via `docker buildx`.
4. **P4 — Fusion symmetry.** `HotChocolate.Fusion.Search.Semantic` mirrors the API on the Fusion builder. Add the hot-reload swap tests against a `CreateGatewayAsync()` fixture, matching the existing `Fusion/test/Fusion.AspNetCore.Tests/SemanticIntrospectionTests.cs` style.
5. **P5 — Docs, samples, release.** End-user docs for: enabling, picking a model, picking dimensions, key management (env / Key Vault / managed identity), cost/latency expectations, and the `WarmupFailureMode` + `ScoreNormalization` options. A `samples/SemanticSearch/` project showing OpenAI + SQLite + Ollama + Qdrant configurations side-by-side.

## 14. Open questions worth flagging

1. **Should we provide a built-in query-embedding cache?** All four proposals rejected it for v1 (memory leak vector, model-rotation invalidation). For high-QPS agent workloads, pagination is wasteful without it. Defer to v2.
2. **Schema text composition.** We're using the same `"name description"` BM25 uses. Should we add field arguments, type kind, or return-type hints to the embedded text for richer semantics? Likely yes for v2; would bump fingerprint scheme to `v2:`. Out of scope for v1 to preserve BM25-parity.
3. **`Microsoft.Extensions.VectorData` package naming.** The SQLite-vec connector currently lives under `Microsoft.SemanticKernel.Connectors.SqliteVec` (with the rename in flight). We pin to whatever's current at implementation time and re-check before P3 ships.
4. **InternalsVisibleTo or public seam?** Recommend `InternalsVisibleTo` first; if a ChilliCream maintainer asks, fall back to extracting a narrow public seam. Doesn't affect users.
