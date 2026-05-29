# Approach C: Hybrid BM25 + Embedding Reranker with Persistent SQLite Store

## 0. Thesis

Pure semantic search loses to BM25 on lookups that schema users actually do most: `User.email`, `Query.userById`, `OrderStatus.PENDING`. These are literal substring/token matches. The schema *is its own most relevant document* — names are uniquely identifying. BM25 returns these with zero ambiguity, zero network round-trips, and zero recurring cost.

Embeddings are still indispensable for the long tail: *"how do I find a user by their mail"*, *"give me the field for adding a thing to my basket"*, *"the way to cancel a pending order"*. Lexical retrieval misses these because surface forms diverge.

The right architecture is what production RAG stacks (Vespa, Elastic, OpenSearch + reranker, Cohere Rerank, etc.) have converged on: **first-stage lexical retrieval over the entire corpus, second-stage semantic rerank over a small candidate set**. The first stage is cheap and high-recall; the second stage is expensive and high-precision. We pay the precision cost only on the ~50 documents that survived the first stage. For a 200-coordinate schema, *every* coordinate would survive any first stage — so we'd still embed everything once. But the per-query path is bounded, deterministic, and locally computable.

This proposal: a `HybridSearchProvider` that **composes** the existing `BM25SearchProvider` and a new `IEmbeddingStore`, fuses their rankings with **Reciprocal Rank Fusion (RRF)**, and persists embeddings in **sqlite-vec** keyed by a SDL fingerprint.

Default OFF. Opt-in via a single registration extension.

## 1. Public API Surface

### 1.1 Registration

A separate package — `HotChocolate.Types.Search.Hybrid` (community/contrib, *not* HotChocolate core; see §11). Single extension method on the existing GraphQL request executor builder:

```
builder.AddGraphQL()
       .AddHybridSchemaSearch(o =>
       {
           o.EmbeddingModel  = "text-embedding-3-small";  // default
           o.Dimensions      = 1536;                       // default; 512 allowed
           o.FusionStrategy  = FusionStrategy.Rrf;         // default
           o.RrfK            = 60;                          // default
           o.Alpha           = 0.6f;                        // only used if FusionStrategy == Linear
           o.BM25TopK        = 50;                          // first-stage candidate window
           o.DescriptionWeight = 1.0f;                      // see §12
           o.StoragePath     = ".hc-schema-search/embeddings.db";
           o.EmbeddingTimeout = TimeSpan.FromSeconds(5);
       });
```

The extension does three things:

1. Removes any prior `ISchemaSearchProvider` registration via `services.Replace(ServiceDescriptor.Singleton<ISchemaSearchProvider, HybridSearchProvider>(...))` (so it *can* run alongside an existing BM25 default and supersede it).
2. Registers an `IEmbeddingGenerator<string, Embedding<float>>` only if not already registered, defaulting to OpenAI via `services.AddOpenAIEmbedding(...)`. Users can wire Azure OpenAI / Ollama themselves.
3. Registers an `IRequestExecutorWarmupTask` (`HybridSearchWarmupTask`) so the index is built on executor start and on hot reload.

Opt-in. No accidental cost. `EnableSemanticIntrospection` flag in `SchemaOptions` is independent and continues to gate the `__search` / `__definitions` fields themselves.

### 1.2 Public types

- `HybridSearchOptions` — configuration record.
- `FusionStrategy { Rrf, Linear }` enum.
- `IEmbeddingStore` — abstraction over sqlite-vec (allows users to plug an in-memory implementation for tests, or a remote pgvector implementation for fleet deployments).
- `HybridSearchProvider : ISchemaSearchProvider` — composition root.

Everything else is `internal`.

### 1.3 Honoring the contract

The provider implements exactly the two-method interface (research.md §3.1):

```
ValueTask<IReadOnlyList<SchemaSearchResult>> SearchAsync(
    string query, int first, string? after, float? minScore, CancellationToken ct);

ValueTask<IReadOnlyList<SchemaCoordinatePath>> GetPathsToRootAsync(
    SchemaCoordinate coordinate, CancellationToken ct);
```

Same exceptions thrown (`InvalidSearchCursorException`, `SearchQueryTooLargeException`). Same score normalization to `[0, 1]`. Same cursor semantics (base64 offset).

## 2. RRF vs Linear: Defended Choice

We pick **Reciprocal Rank Fusion** as the default. The reasons:

**Linear combination** (`score = α·bm25_norm + (1−α)·cosine_sim`) requires:
- BM25 normalization to `[0, 1]` (we already have it via `BM25SearchProvider`).
- Cosine similarity already lives in `[0, 1]` after clipping (`(x + 1) / 2` or `max(0, x)`).
- A tunable α that the operator has to *guess*. There is no principled way to set it — it varies by schema, by query distribution, by embedding model.

The pathologies of linear fusion are well-known: one channel's score distribution silently dominates the other. With BM25, the top hit on a literal-match query has score 1.0 and the next has ~0.4 (huge gap). With embeddings, top similarity might be 0.92 and the next 0.91 (tiny gap). Linear fusion with α=0.5 means BM25 effectively wins every literal-match query and embeddings effectively get ignored on intent queries.

**RRF** sidesteps this entirely. For each ranker, each document gets `1 / (k + rank)` (rank is 1-based). Sum across rankers. Sort by sum. The constant `k=60` is the literature default (Cormack et al. 2009) and is robust across corpora and query types. It works because:

- It uses *rank* (ordinal) not *score* (interval). Score distributions are irrelevant.
- It naturally rewards documents that appear in both rankings (they get two contributions). This is exactly what we want — agreement between the two channels is a strong signal.
- It degrades gracefully when one channel is empty or noisy (the other channel still ranks).
- It needs no calibration.

We expose `FusionStrategy.Linear` for users who want it, with a documented warning that they will need to tune α themselves. The default stays RRF.

**Output score**: after RRF, fused scores are tiny (sums of `1/(k+rank)` values, max ≈ `2/(k+1)` for two rankers). We normalize the fused list to `[0, 1]` the same way `BM25SearchProvider` does — divide by the top score — so the API contract ("1.0 = top result") is preserved.

## 3. Architecture

```
                    ┌────────────────────────────────────────┐
                    │      HybridSearchProvider              │
                    │                                        │
   query ──────────►│  1. validate (length ≤ 1024, first…)   │
                    │                                        │
                    │   ┌────────────────┐   ┌────────────┐  │
                    │   │ BM25 channel   │   │ Embedding  │  │
                    │   │ (composed,     │   │ channel    │  │
                    │   │  internal)     │   │            │  │
                    │   │                │   │ embed q ──►│  │
                    │   │ tokenize ──►   │   │  KNN over  │  │
                    │   │  inverted idx  │   │  sqlite-vec│  │
                    │   │  top-K=50      │   │  top-K=50  │  │
                    │   └──────┬─────────┘   └──────┬─────┘  │
                    │          │                    │        │
                    │          ▼                    ▼        │
                    │   ranked BM25 list      ranked emb list│
                    │          │                    │        │
                    │          └────────┬───────────┘        │
                    │                   ▼                    │
                    │            RRF fusion                  │
                    │            (or Linear)                 │
                    │                   │                    │
                    │                   ▼                    │
                    │            normalize → [0, 1]          │
                    │                   │                    │
                    │                   ▼                    │
                    │            apply minScore filter       │
                    │                   │                    │
                    │                   ▼                    │
                    │            slice [offset, offset+first]│
                    │                   │                    │
                    │                   ▼                    │
                    └───────────────► results + next cursor  │
                                       (base64 offset)       │
```

Parallelism: the two channels are invoked with `Task.WhenAll`. BM25 is in-process and effectively sync; the embedding channel does one OpenAI round-trip (~100ms) plus a sub-ms sqlite-vec KNN. End-to-end p50: ~120ms cold, ~110ms warm. The BM25 channel is the latency floor lower bound; embedding latency dominates.

If `embedding_channel` returns null/empty (OpenAI down, see §9), RRF degenerates to a single-channel ranking and the BM25 result is returned as-is.

If `bm25_channel` returns empty (extremely rare — schema text is huge), we fall back to embedding-only KNN over the entire embedding store.

`pathsToRoot` is delegated 1:1 to the composed `BM25SearchProvider` (which owns the reverse adjacency map via `SchemaIndexer`).

## 4. Index Build (Warmup)

The warmup task (`IRequestExecutorWarmupTask`, `ApplyOnlyOnStartup = false` so it re-runs on hot reload) does:

1. **Compute fingerprint**: `SchemaFormatter.FormatAsString(schema, deterministicOptions)` → XxHash64 → 16-char hex. Fingerprint key includes embedding model name + dimensions: `{model}:{dims}:{schema_hash}`. Distinct models or dimension settings invalidate the cache (see §5).

2. **Build BM25**: instantiate `BM25SearchProvider(schema)`. Call `SearchAsync("warmup", 1, null, null)` once to force `EnsureIndex` to run. Now the inverted index, document list, and reverse adjacency map are live.

3. **Probe sqlite-vec**: open `embeddings.db`. Check `schema_versions` table — does a row exist with our fingerprint?

   - **Hit**: load mapping `coordinate → rowid` into memory. Embedding KNN is now ready. **Skip OpenAI entirely.** No cost, no latency, no network dependency on startup. This is the steady-state path for an unchanged schema across restarts.

   - **Miss**: enumerate every document the BM25 indexer produced (we have direct access to it). For each, produce the text `name + " " + description` (matching `SchemaIndexer.BuildText`). Batch into groups of 50 (OpenAI's sweet spot per ecosystem scout). For each batch, call `_embeddingGenerator.GenerateAsync(batch, options, ct)`. Write `(fingerprint, coordinate, embedding)` rows to sqlite-vec inside a single transaction. Write the `schema_versions` row last (so partial writes don't poison the cache). On exception during embedding, the index is left in BM25-only mode for this run, but the partial transaction is rolled back so the next startup can retry cleanly.

4. **Old fingerprints**: purge on a configurable schedule. Default: keep last 3 fingerprints. Hot reload churn shouldn't blow up disk usage but should also tolerate quick rollbacks (which would hit the cache).

For a typical 200-coordinate schema:
- 200 texts × ~30 tokens each ≈ 6,000 tokens.
- One batch of 50 = ~5 round-trips at ~150ms each = ~750ms warmup.
- Cost: 6,000 × $0.00000002 = **$0.00012 per schema build**.

Warmup runs on a thread pool task; it does not block requests. The provider answers BM25-only until the embedding store is ready (see §9).

## 5. Persistent Storage Schema

sqlite-vec via `Microsoft.Data.Sqlite` + manually-loaded `vec0` extension. The DB is a single file at `o.StoragePath`, default `./.hc-schema-search/embeddings.db`.

```sql
-- Metadata table (regular SQLite)
CREATE TABLE IF NOT EXISTS schema_versions (
    fingerprint  TEXT PRIMARY KEY,         -- {model}:{dims}:{xxhash64}
    model        TEXT NOT NULL,
    dimensions   INTEGER NOT NULL,
    indexed_at   TEXT NOT NULL,            -- ISO-8601 UTC
    coord_count  INTEGER NOT NULL
);

-- Coordinate ↔ embedding rowid mapping
CREATE TABLE IF NOT EXISTS coordinates (
    rowid        INTEGER PRIMARY KEY,
    fingerprint  TEXT NOT NULL,
    coordinate   TEXT NOT NULL,            -- canonical SchemaCoordinate.ToString()
    UNIQUE (fingerprint, coordinate)
);
CREATE INDEX IF NOT EXISTS idx_coords_fp ON coordinates(fingerprint);

-- Vector virtual table — one per dimension config
-- We create on demand: vec_embeddings_1536, vec_embeddings_512, etc.
CREATE VIRTUAL TABLE IF NOT EXISTS vec_embeddings_1536 USING vec0(
    embedding FLOAT[1536]
);
```

**Why model + dimensions are part of the cache key**

The embeddings produced by `text-embedding-3-small@1536` are not comparable to those from `text-embedding-3-small@512` (different projection) or `text-embedding-3-large@1536` (different model entirely). They live in different vector spaces. A query vector embedded with model X must be searched against documents embedded with model X. If a user changes `o.EmbeddingModel` from small to large, every stored embedding is now garbage relative to the query embedding — cosine distance would be meaningless. Hence model + dims in the key. The miss path silently re-embeds; no user action required.

**Why one virtual table per dimension**

`vec0` virtual tables encode a fixed dimension in their schema. We can't store 1536-dim and 512-dim vectors in the same virtual table. So the fingerprint includes dims, and we create a dim-specific virtual table on demand (idempotent `CREATE VIRTUAL TABLE IF NOT EXISTS`).

**PRAGMAs at connection open**: `journal_mode=WAL`, `synchronous=NORMAL`, `cache_size=10000`.

## 6. Code Reuse — What Should Be `public`?

This is the central architectural decision and we have three options.

### Option 6.A — Make BM25 internals `public`

Pros: cleanest reuse. The hybrid provider just `new BM25SearchProvider(schema)` and is done. `SchemaIndexer.Index(schema)` is already a static method returning a value record — exposing it costs almost nothing.

Cons: BM25 is currently an implementation detail of `HotChocolate.Types`. Exposing it commits the project to API-stability guarantees on its internals, including the `BM25Document` shape and the `SchemaIndexResult` tuple. Future changes (e.g., adding a third channel like field-arg indexing) would be breaking.

### Option 6.B — Add a narrow public seam

Add **only** what the hybrid provider needs:

- `public static class SchemaSearchIndexing` with one method:
  `public static SchemaIndexResult Index(ISchemaDefinition schema)` — a stable wrapper that returns a public record `SchemaIndexResult(IReadOnlyList<SchemaSearchDocument> Documents, IReadOnlyDictionary<string, IReadOnlyList<SchemaCoordinate>> ReverseAdjacency)`.

- A new constructor on `BM25SearchProvider` that accepts a precomputed `SchemaIndexResult` (so the hybrid provider can hand it the indexed schema without re-walking).

- Keep `BM25SearchProvider` itself `public` (it already is implicitly via DI registration — the type *must* be resolvable from DI).

This is the minimal seam. The hybrid provider can:
1. Walk the schema once via `SchemaSearchIndexing.Index(schema)`.
2. Hand the result to `BM25SearchProvider` for BM25 indexing + `pathsToRoot`.
3. Use the document list for embedding generation (same text, same coordinates).

### Option 6.C — Duplicate the walk

Reimplement `SchemaIndexer` in the hybrid package. Nothing made public. ~80 lines of duplicated code.

Pros: zero coupling. Hybrid package can ship independently and never breaks because of core changes.

Cons: the walk logic has subtle rules — skip `IsIntrospectionType`, skip `IsIntrospectionField`, exclude directives, the exact `name + " " + description` text composition. Diverging from core means embedding text doesn't match BM25 text, which breaks the "agreement between rankers" property RRF relies on.

### Recommendation

**Option 6.B**. The duplication risk in 6.C is too high — the walk is the *contract* between the two channels and must stay identical. The cost of 6.A (committing to internals) is too high. 6.B keeps the public surface tiny (one static method, one record, one new constructor overload) and centralized.

If the HotChocolate maintainers reject any public-API changes (entirely reasonable for a contrib package), fall back to 6.C with a comment block in the duplicated `SchemaIndexer` saying *"must stay byte-identical to HotChocolate.Types' internal version; run XYZ tests on every HC bump"* and pin to a HotChocolate version range.

## 7. Query Path & Cursor Strategy

The fused ranking is deterministic for a given `(query, fingerprint, model, dims, fusion-config)`. As long as the schema doesn't change mid-page (i.e., fingerprint stable), pagination via offset is safe.

Cursor encoding: identical to BM25 — `Convert.ToBase64String(BitConverter.GetBytes(offset))`. This matches the existing implementation (research.md §3 normalizes & paginates the same way) and keeps cursor semantics interchangeable should an operator swap providers at runtime.

If a hot reload happens between page 1 and page 2 (fingerprint changes), the cursor is technically still numerically valid but points into a different ranking. We accept this — same behavior as BM25 today. Cursor is opaque, not stable across schema versions.

`SchemaSearchResult.Cursor` is generated per-result (offset-of-this-result + 1, base64). API contract preserved.

## 8. pathsToRoot

`pathsToRoot` is structural, not semantic. Rerank with embeddings does not help here at all. Delegate 1:1 to the composed `BM25SearchProvider.GetPathsToRootAsync(coordinate, ct)`, which already does the BFS over the reverse adjacency map produced by `SchemaIndexer`. No additional work in the hybrid provider.

## 9. Failure Modes

| Failure | Detection | Behavior |
|---|---|---|
| OpenAI down at warmup | Embedding batch throws `OperationCanceledException` or HTTP exception | Catch, log warning, set `_embeddingChannelReady = false`. Hybrid provider answers BM25-only. Retry on next warmup invocation (e.g., next hot reload), or expose a manual `RefreshAsync()` method. |
| OpenAI down at query time | Embedding generation exceeds `EmbeddingTimeout` or throws | Cancel embedding task, return BM25-only ranking. Single failed query never blocks others. |
| sqlite-vec extension fails to load | `LoadExtension("vec0")` throws on warmup | Fatal for the hybrid provider — fall back to BM25-only for the lifetime of the process. Log error. Don't crash the host. |
| Storage file corrupt (e.g., partial write, disk full) | SQLite throws on open or query | Catch, attempt to delete the file, recreate schema, force full re-embed on next warmup. |
| Schema fingerprint changes mid-query | Hot reload between two queries on the same cursor | Same behavior as BM25 today: cursor is technically valid offset; results may diverge from previous page. Documented limitation. |
| Embedding generator returns wrong dim | First embedding's `Vector.Length != options.Dimensions` | Fail warmup loudly — this is a misconfiguration, not a transient error. |
| Query embedding times out but BM25 succeeded | `Task.WhenAll` with `WhenAny` race | Use the BM25 ranking alone (RRF with single channel). |

The headline property: **the hybrid provider always returns BM25-quality results or better. It never regresses below BM25.** The reranker is purely additive.

## 10. Cost Analysis

Per schema build (cold or new model/dims):
- 200 coordinates × ~30 tokens avg ≈ 6,000 tokens
- At $0.02 / 1M tokens (text-embedding-3-small): **~$0.00012**.

Per restart (warm, cache hit): **$0**. No tokens consumed. Embeddings reloaded from sqlite-vec.

Per query:
- 1 embedding call for the query text, typically ~5–30 tokens: ~$0.0000002 - $0.0000006.
- 1 sqlite-vec KNN over ~200 vectors: <1ms in-process, free.
- 1 BM25 search: free, in-process.
- For 1M queries: ~**$0.20–$0.60 in embedding costs.**

This is essentially negligible. Even at 100× scale (20K-coordinate schema, 100M queries), embeddings cost ~$60. The economic argument for *not* doing this is weak.

The architectural argument for not doing this is the **operational complexity**: extra binary (`vec0.so`), extra dependency (OpenAI), extra failure surface (network, key rotation, key management). That's why it's opt-in, not default.

## 11. Files to Add / Touch

### New project

`src/HotChocolate/Search.Hybrid/` (or **separate community repo**):

- `src/HotChocolate.Types.Search.Hybrid.csproj` — `netstandard2.0; net9.0`, refs `HotChocolate.Types`, `HotChocolate.Types.Abstractions`, `Microsoft.Extensions.AI.OpenAI`, `Microsoft.Data.Sqlite`. Native `vec0` binaries under `runtimes/{rid}/native/`.
- `HybridSearchProvider.cs` — implements `ISchemaSearchProvider`.
- `HybridSearchOptions.cs` — config record + `FusionStrategy` enum.
- `IEmbeddingStore.cs` + `SqliteVecEmbeddingStore.cs` — storage abstraction.
- `HybridSearchWarmupTask.cs` — `IRequestExecutorWarmupTask`.
- `RrfFusion.cs`, `LinearFusion.cs` — fusion strategies, internal.
- `SchemaFingerprintCalculator.cs` — wraps `SchemaFormatter` + XxHash64.
- `HybridSearchServiceCollectionExtensions.cs` — `AddHybridSchemaSearch(...)`.
- `runtimes/linux-x64/native/vec0.so`, `runtimes/osx-arm64/native/vec0.dylib`, `runtimes/win-x64/native/vec0.dll`.

### Touched in HotChocolate core (only if 6.B is accepted)

- `src/HotChocolate/Core/src/Types/Types/Introspection/Search/SchemaIndexer.cs` — change `internal` to `public` on the `Index` method and the `SchemaIndexResult` record, or extract a thin public wrapper.
- `src/HotChocolate/Core/src/Types/Types/Introspection/Search/BM25SearchProvider.cs` — add overload constructor that accepts a precomputed `SchemaIndexResult`.

### Tests

- `test/HotChocolate.Types.Search.Hybrid.Tests/`
  - `HybridSearchProviderTests.cs` — exact-match queries (BM25 wins), intent queries (embeddings win), agreement queries (RRF rewards both).
  - `RrfFusionTests.cs` — golden-list fusion tests.
  - `SqliteVecEmbeddingStoreTests.cs` — round-trip, fingerprint hit/miss, dim mismatch detection.
  - `WarmupTests.cs` — cold start, warm start (cache hit), schema change invalidation, OpenAI-down fallback.
  - `FingerprintTests.cs` — ordering stability, spec-scalar exclusion stability.

### Should this live in HotChocolate core?

**No.** It's an optional, opt-in dependency on OpenAI and a native binary (`vec0`). HotChocolate core has no current SQLite or AI dependencies. Putting it in core forces a transitive dependency burden on every consumer. Putting it in a separate package keeps core lean and lets the hybrid package iterate faster.

Recommendation: separate package in the `ChilliCream/graphql-platform` *monorepo*, under `src/HotChocolate/Search.Hybrid/`, but its own NuGet and not referenced by any core package.

## 12. Trade-offs vs Pure-Semantic

When the hybrid approach *underperforms* pure-semantic:

- **Cryptic short names, rich descriptions**. Imagine a schema where types are named `T01`, `T02`, `T03` with descriptions like "Represents a user account". BM25 over-weights the `T01` text (because the name dominates the document text). Embeddings handle this gracefully. Mitigation: `DescriptionWeight` option. When > 1, the embedding text becomes `name + " " + (description × DescriptionWeight)` (repeated). For BM25 this approximates upweighting description terms; for embeddings it shifts the centroid toward description semantics.

- **Heavy use of synonyms in descriptions**. e.g. description says "purchase order" but users query "buy receipt". Embeddings will find this; BM25 won't even nominate it for reranking. **This is the limit of the hybrid approach** — the first stage can't rerank what it never retrieved.

  Mitigation: BM25TopK is configurable. If set high (e.g., 200), the first stage returns nearly everything and the second stage essentially becomes a full embedding rerank. At that point the architecture *is* pure-semantic with a free BM25 sanity-check. The default (50) trades some recall for substantial cost/latency savings.

  Stronger mitigation: if BM25 returns fewer than `MinBM25Candidates` (default 5), the hybrid provider transparently augments candidates with embedding KNN top-K. This is essentially the "empty BM25 → embedding-only" fallback applied at the candidate-set level rather than the top-level.

When the hybrid approach *outperforms* pure-semantic:

- **Exact name lookups** (the modal case for AI-agent introspection). `User.email` matches `User.email` literally. BM25 returns it at rank 1 with score 1.0. Embeddings might return it at rank 3 because `User.emailAddress`, `Account.email`, and `Customer.contactEmail` are semantically very close. RRF still puts `User.email` at rank 1 because it has rank-1 from BM25 contributing `1/61 ≈ 0.0164` plus rank-3 from embeddings `1/63 ≈ 0.0159`, sum `0.0323`, vs `Customer.contactEmail` getting only the embedding contribution `1/61 ≈ 0.0164`. **Agreement wins.**

- **Acronyms and abbreviations**. `URL`, `URI`, `API` — BM25's PascalCase splitting handles these. Embeddings may or may not, depending on tokenizer.

- **Plurals and morphology**. *Slight* win for embeddings (no stemming in BM25). RRF combines both.

## 13. Open Questions & Risks

1. **`vec0` distribution.** Native binaries for Linux/macOS/Windows × x64/arm64 must be bundled. As of May 2026 there's no official NuGet. We'd need to either (a) wait for Microsoft's upcoming NuGet, (b) bundle binaries ourselves under `runtimes/{rid}/native/`, or (c) fall back to LiteDB (pure managed, slower, no native deps). Recommendation: ship with bundled `vec0`; document LiteDB as an alternative `IEmbeddingStore` implementation.

2. **Async warmup in Fusion vs Core.** Core has `IRequestExecutorWarmupTask`; Fusion's `WarmupExecutorAsync` invokes the same interface. Both work. Confirm that on hot reload (`ApplyOnlyOnStartup = false`) the new schema is exposed to the warmup task — the existing scout shows yes.

3. **Schema fingerprint stability under future HotChocolate versions.** `SchemaFormatter` ordering rules could change. We must pin `SchemaFormatterOptions` explicitly (`OrderTypesByName = true`, `OrderFieldsByName = true`, `PrintSpecScalars = false`, `PrintSpecDirectives = false`) and assert in tests.

4. **OpenAI key management.** The package must not assume an env var. Users configure via `IEmbeddingGenerator` registration. Provide examples for `OPENAI_API_KEY`, Azure AD auth, Key Vault.

5. **Concurrency at warmup.** First request after startup may race with the warmup task. The provider must answer BM25-only during this window (BM25 is built synchronously and fast). Use a `TaskCompletionSource` for the embedding store's readiness; query path awaits with a short timeout (e.g., 50ms) before degrading.

6. **GDPR / data residency.** Schema names and descriptions are sent to OpenAI. Some users won't allow this. Document loudly. Support Azure OpenAI for EU/in-region inference. Support Ollama for fully-local inference (Microsoft.Extensions.AI lets you swap without code changes).

7. **Hot-reload thrash.** If a user's schema file flaps repeatedly, each rebuild triggers full re-embedding. Mitigation: the fingerprint check short-circuits identical schemas. But if the schema *actually* changes back-and-forth, we waste OpenAI calls. Mitigation: an LRU of recent fingerprints (configurable; default 3).

8. **Backwards-compatible registration.** If someone already registered a custom `ISchemaSearchProvider` and *then* calls `AddHybridSchemaSearch`, we should replace, not append. `services.Replace(...)` rather than `services.Add(...)`. Document this clearly.

9. **Tokenization mismatch.** BM25 tokenizes `User.email` → `["user", "email"]`. The embedding model receives `"User email"` (the document text), not the tokens. If a user's schema has Unicode identifiers (allowed by GraphQL spec amendments), BM25's ASCII-friendly tokenizer may drop tokens that the embedding model would have used. Probably fine — most production schemas are ASCII. Track as a potential future issue.

10. **What if the query is very long?** A natural-language query like "show me the field where I can pass a customer's email and get back their order history sorted by date" is ~25 tokens. Fine. Tokens cost almost nothing. But documents are short — embedding similarity on long queries vs short documents has known asymmetry. Mitigation (future): query expansion via the LLM (out of scope for this proposal).
