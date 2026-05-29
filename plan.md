# `/graphql/schema` — Semantic Schema-Slice Endpoint

A new HTTP endpoint on the HotChocolate Fusion gateway that returns the full composed SDL, or — when a `q` parameter is provided — a **sliced** SDL containing only the Query root fields semantically relevant to the natural-language query, plus the transitive type closure they need to remain valid GraphQL.

## 1. Problem

The Singapore gateway exposes a federated schema with ~50 types and ~150 fields across 10 subgraphs. Today, an LLM asking "where do I find PSI air-quality data for Bedok?" either:

- Loads the whole SDL into its context (wasteful, especially as the schema grows), or
- Calls semantic introspection (`__search`, `__definitions`) iteratively to discover relevant pieces — N round-trips and an indexing/dedup burden on the agent itself.

The endpoint solves both: one HTTP GET, one round-trip, returns a focused, *valid* SDL the agent can drop straight into its prompt. The endpoint is also useful to humans (curl, IDE plugins) for the same reason.

The corridor is narrow and the user has spelled it out:

> NEW schema index — don't reuse the existing `SemanticSchemaSearchProvider`'s. Same embeddings per member. Store the Parent type in memory for traversal. On query: embed q → search → walk **path-to-root** → pick which Query root fields to include → emit SDL containing those root fields. For now, no per-field pruning inside chosen root return types.

The plan must respect that corridor without painting us into a corner for the eventual v2 (per-field pruning).

## 2. Constraints pulled from the codebase

Every decision below traces back to one of these.

1. **HotChocolate 16 schemas are immutable.** `ISchemaDefinition` exposes types/fields read-only. Modifying a schema means parsing its SDL into a `DocumentNode` (via `Utf8GraphQLParser`), rewriting AST, and printing. There is no built-in subset/projection API. (HC scout, §1, §5.)
2. **`SyntaxRewriter` is the canonical AST-mutation seam.** Override `RewriteObjectTypeDefinition`, `RewriteInterfaceTypeDefinition`, etc. Return `null` to drop a node. Built-in spec scalars and the introspection schema are already filtered by `schema.ToString()`. (HC scout, §4–5.)
3. **`SchemaIndexer.Index(schema)` already produces tuned chunk text** per type/field/edge plus a reverse-adjacency map. ~80% of its 593 lines is shared text-formatting that any new chunker would want. Copying it wholesale is bad reuse. (`SchemaIndexer.cs`, minimal-review §6.)
4. **`SchemaIndexer.BuildEdgeChunk` contains a stray `Console.WriteLine` (line 229)** — pre-existing bug. The new index doesn't emit edge chunks, so we sidestep it; the bug should be filed but isn't ours to fix in this PR.
5. **`IRequestExecutor.Schema` is the live composed schema at request time.** Injectable into minimal-API handlers. Fusion hot-reload swaps executors atomically; per-request `executor.Schema` is always coherent. (Gateway scout, §2–3.)
6. **The `/graphql/schema` route does not collide with `MapGraphQL()`.** HC's GraphQL middleware claims only `/graphql`, `/graphql/ws`, and IDE assets — not arbitrary subpaths. (Gateway scout, §1.)
7. **The gateway's only registered `VectorStore` is `InMemoryVectorStore`.** It implements predicate filtering as post-filter scans, not native ANN pushdown. Claims of "filter pushdown wins" on this store are phantom; the value of indexed columns here is *correctness and forward compatibility* (when a real vec store is plugged in later), not v1 performance. (Two-stage review, §3.)
8. **`IEmbeddingGenerator<string, Embedding<float>>` and `VectorStore` are already DI-registered singletons** (when `OPENAI_API_KEY` is present). Sharing them with the new index is not "reusing the index" — it's reusing the embedding client and vector-store host. The user's "NEW index" requirement means a separate **collection**, separate **records**, separate **snapshot**, separate **warmup task**. (Existing-index scout, §2.)
9. **Fusion composed schemas do NOT carry `@key` or `@id` directives.** Verified in `src/Gateway/schema.graphqls` — only `@specifiedBy` on scalars. Any "force-keep identity fields" heuristic based on those directives is inert in this codebase. (Two-stage review, §5.)
10. **`SchemaFingerprinter.ComputeFingerprint(schema)` currently hashes `schema.ToString()`** (`SchemaFingerprinter.cs`). The slicer uses the same SDL string source for fingerprinting, fallback output, and cached-AST parsing so snapshot checks compare like with like. If a deterministic formatter is introduced later, fingerprinting and parsing must switch together.

## 3. The three approaches we considered

Three architects proposed variants; each was cross-reviewed by the others. Detailed write-ups live in `.work/plan/`.

| Approach | Bet | What survived | What was cut |
|---|---|---|---|
| **Minimal** — one embed, top-K, fold to root via precomputed anchors, AST rewrite | Trust cosine; defer machinery until measured need | The **shape**: embed once → search → fold → AST rewrite → live-schema closure. The atomic snapshot swap. The fallback-to-full-SDL behavior. | `RootAnchors` denormalized onto vector records (sync bug source). Hard-coded magic numbers (`0.55`, K=40, N≤8). Wholesale copy of `SchemaIndexer.cs`. AST-cache punted. |
| **Weighted Vote** — multi-path votes per hit with depth decay and pathRank | Aggregate consensus across overlapping paths | Nothing structurally; the path-precompute-at-warmup *idea* informs how we shape the snapshot (paths are computed once, not per request). | The vote formula (`1/√depth` × `RootBoost` × `pathRank`) — undefended magic. `MaxPathLength=6` would silently break on Relay-style connection chains. Worked example actually demotes the most lexically-obvious root. Adds machinery that hides whether the *real* signal — fold-to-root — was sufficient. |
| **Two-stage, future-ready** — Stage 1 root selection, Stage 2 disabled per-type pruning behind a strategy interface | Pay the abstraction cost now, save it later | The `ParentTypeName` indexed column (cheap, future-friendly even if pushdown is phantom today). The fallback-mode response header. The honest "warmup not complete → full SDL, don't 503" rule. | The `IPruningStrategy` + `NoPruning` + keyed services + env-var/query-param toggle: five abstractions to ship a one-liner. `TypeIdentityFields` heuristic — inert (constraint #9). Primary "Stage 1 only Field-only-Query" sweep — when it loses, the fallback **is** the minimal approach, so the optimization adds value only when it both wins *and* deep-field signal would mislead — never demonstrated. |

The synthesis: **Minimal's shape + targeted fixes from both critiques.** Drop the denormalized `RootAnchors` (compute in-memory only). Keep `ParentTypeName` and `IsRootChild` indexed on the record as cheap forward-compat. Expose the magic numbers as `SchemaSliceOptions`. Refactor shared text-builders out of `SchemaIndexer` instead of copying it. Cache the parsed `DocumentNode` keyed by fingerprint. Enumerate edge cases. Skip the `IPruningStrategy` abstraction — the seam can be added later without changing record shape.

## 4. Architecture

```
                ┌─────────────────────────────────────────────────────────────────┐
                │                  /graphql/schema endpoint                       │
                │                                                                 │
                │   GET /graphql/schema           → executor.Schema.ToString()    │
                │   GET /graphql/schema?q=<text>  → SchemaSliceProvider.SliceAsync│
                └───────────────┬─────────────────────────────────────────────────┘
                                │
                                ▼
                ┌─────────────────────────────────────────────────────────────────┐
                │             SchemaSliceProvider (singleton)                     │
                │                                                                 │
                │   _snapshot : volatile SchemaSliceIndexSnapshot                 │
                │     ├ Fingerprint                                               │
                │     ├ Collection           ← VectorStoreCollection<string,Rec>  │
                │     ├ ParsedDocument       ← cached AST of full SDL (lazy)      │
                │     ├ RootTypeNames                                             │
                │     ├ CoordinateToParent   ← Frozen Coordinate → ParentType    │
                │     ├ TypeToFields         ← Frozen TypeName  → declared fields │
                │     ├ TypeAnchors          ← Frozen TypeName  → anchoring root  │
                │     │                                            fields (Query) │
                │     ├ CoordinateAnchors    ← Frozen Coordinate → anchoring root │
                │     │                                            fields (Query) │
                │     └ FrozenOptions                                             │
                │                                                                 │
                │   EnsureIndexAsync(schema, ct)   ← from warmup                  │
                │   SliceAsync(schema, q, ct) → SliceResult                       │
                └───────────────┬─────────────────────────────────┬───────────────┘
                                │                                 │
   shared with existing index   │                                 │ new
                                ▼                                 ▼
        ┌────────────────────────────────┐   ┌──────────────────────────────────────┐
        │ IEmbeddingGenerator<string,    │   │ VectorStoreCollection<               │
        │   Embedding<float>>            │   │   string, SchemaSliceEmbeddingRecord>│
        │   (singleton, OpenAI default)  │   │                                      │
        └────────────────────────────────┘   │ collection name:                     │
                                             │   "hc_schema_slice__{dims}"          │
                                             │                                      │
                                             │ shares the same VectorStore singleton│
                                             │ as hc_embeddings__{dims} but with a  │
                                             │ separate, namespaced collection      │
                                             └──────────────────────────────────────┘

        ┌────────────────────────────────────────────────────────────────────────┐
        │  SchemaSliceWarmupTask : IRequestExecutorWarmupTask                    │
        │    ApplyOnlyOnStartup = false                                          │
        │    failure mode: log + degrade (endpoint returns full SDL until warm)  │
        └────────────────────────────────────────────────────────────────────────┘
```

### 4.1 Why these specific shapes

- **One provider, one snapshot, atomic swap.** Mirrors the existing `SemanticSchemaSearchProvider` pattern bit-for-bit. `Interlocked.Exchange` + grace-period dispose of the old snapshot. No locks on the read path — `volatile` reads are sufficient.
- **Anchors are *in-memory only*.** This is the structural fix to minimal's `RootAnchors`-on-record gotcha. Vector records store *content-derived* data (text, hash, embedding, parent name, kind). Topology-derived data (anchors, path-to-root, type closure) lives on the snapshot, computed once from the live schema during warmup. Re-running warmup on hot reload rebuilds them; no chance of stale anchors on cached records.
- **`ParentTypeName` is on the record AND indexed**, even though `InMemoryVectorStore` doesn't push down filters today. Three reasons: (a) the column costs ~30 bytes/record × ~700 records = trivial; (b) the moment someone swaps to a real vec store (Postgres, Qdrant, sqlite-vec), the filter becomes a real speedup with zero migration; (c) it makes the record self-describing for debugging.
- **`IsRootChild` is also on the record** but *not* sold as a hot-path optimization. Useful for filtered debugging searches ("show me what's matching `User.email` for q='login'") and for a future v2 that wants to bias retrieval.
- **Cached `DocumentNode` on the snapshot.** Parsing the full SDL on every `?q=` request costs 50–200ms on a non-trivial schema. The snapshot owns a `Lazy<DocumentNode>` initialized from `Schema.ToString()`. First request pays; subsequent requests rewrite a clone.
- **Shared `IEmbeddingGenerator`, shared `VectorStore`, separate collection.** Honors the user's "NEW index" requirement (collection + records + snapshot are new) while not duplicating infrastructure (embedder + store host). The new index is opt-in alongside the existing one: if `OPENAI_API_KEY` is present, register both.

### 4.2 The record

```csharp
internal sealed class SchemaSliceEmbeddingRecord
{
    [VectorStoreKey]                       public required string Id           { get; init; }   // "F|Query.user", "T|User", "I|UserFilter.email"
    [VectorStoreData(IsIndexed = true)]    public required string Fingerprint  { get; init; }
    [VectorStoreData(IsIndexed = true)]    public required string Kind         { get; init; }   // "Type" | "Field" | "InputField" | "EnumValue"
    [VectorStoreData(IsIndexed = true)]    public required string ParentTypeName { get; init; } // "Query" for Query.foo; "User" for User.email; "User" for type chunk of User
    [VectorStoreData(IsIndexed = true)]    public required bool   IsRootChild  { get; init; }   // true iff ParentTypeName is a root (Query)
    [VectorStoreData]                      public required string Coordinate   { get; init; }   // "Query.user", "User.email", "User"
    [VectorStoreData]                      public required string Text         { get; init; }   // the embedded text
    [VectorStoreData]                      public required string TextHash     { get; init; }   // xxHash64 of Text — drives incremental re-embed
    [VectorStoreVector(SchemaSliceDefaults.DefaultDimensions)]
                                            public required ReadOnlyMemory<float> Embedding { get; init; }
}
```

Justifications:

- `Id` — deterministic from `(Kind, Coordinate)`. Enables stable upsert across fingerprints; `TextHash` mismatch triggers re-embed, otherwise reused.
- `Fingerprint` — indexed; every query filters by it to ignore records from stale generations during the swap window.
- `Kind`, `ParentTypeName`, `IsRootChild` — indexed scalar columns. Cheap. Forward-compatible with future filtered searches. No staleness risk because these are functions of *content*, not graph topology.
- `Coordinate`, `Text`, `TextHash`, `Embedding` — obvious. The attribute uses the default dimension constant as the reflection marker needed by the in-memory store; the runtime `VectorStoreCollectionDefinition` still passes the configured `options.Dimensions`.
- **No `RootAnchors`** — moved to the snapshot.
- **No `EdgeChunk`** records — they're noise for slicing; the existing indexer's edge chunks improve retrieval recall for certain phrasings but the snapshot's `CoordinateAnchors` map serves the same role here.

### 4.3 The snapshot's in-memory maps

| Map | Type | Built from | Used by |
|---|---|---|---|
| `RootTypeNames` | `FrozenSet<string>` | `schema.QueryType.Name` (+ mutation/sub if we later extend) | Anchor compute, rewriter |
| `CoordinateToParent` | `FrozenDictionary<string, string>` | Walk types and fields | Closure walks |
| `TypeToFields` | `FrozenDictionary<string, FrozenSet<string>>` | Walk types | Rewriter (skip re-walk of live schema for in-closure type bodies) |
| `TypeAnchors` | `FrozenDictionary<string, FrozenSet<string>>` | Forward BFS from each `Query.X` through return/arg types, recording the visited type → `{ "Query.X" }` | Rolling up deep hits |
| `CoordinateAnchors` | `FrozenDictionary<string, FrozenSet<string>>` | Same BFS; record visited coordinates → `{ "Query.X" }`. For coord = root field, anchors = `{ self }` | Rolling up hits |
| `ReverseMap` | `FrozenDictionary<string, SchemaCoordinate[]>` | Same as existing `SchemaIndexer` | Last-resort `FindPathsToRoot` if `CoordinateAnchors` misses |
| `ParsedDocument` | `Lazy<DocumentNode>` | `Utf8GraphQLParser.Parse(schema.ToString())` — initializer captures the snapshot's intended schema | Rewriter |

Snapshot also exposes one method:
```csharp
public List<SchemaCoordinatePath> FindPathsToRoot(SchemaCoordinate c, int maxPaths, CancellationToken ct);
```
Identical algorithm to the existing `SchemaIndexSnapshot` — used only when `CoordinateAnchors` is empty for a hit (defensive fallback).

The forward-BFS that computes anchors and the BFS that computes type closure walk the same graph in the same direction. Both go through a single `SchemaForwardWalker` helper to avoid drift — one visited-set policy, one set of edge rules (return types, arg input types, interface implementations, union members). Anchor BFS is one-per-root-field accumulating into maps; closure BFS is one-per-request seeded with chosen root fields.

Memory cost: single-digit MB at worst.

## 5. Request flow

### 5.1 Warmup (executor build + Fusion hot reload)

```
SchemaSliceWarmupTask.WarmupAsync(executor, ct)
    │
    ▼
SchemaSliceProvider.EnsureIndexAsync(schema, ct)
    │
    ├─ fingerprint = SchemaFingerprinter.ComputeFingerprint(schema)
    │
    ├─ if fingerprint == _snapshot?.Fingerprint: return                    [idempotent]
    │
    ├─ chunks       = SchemaSliceChunker.Build(schema)                     [uses SchemaChunkTextBuilder]
    ├─ parentMap, typeFields, reverseMap = same builder pass
    │
    ├─ collection   = vectorStore.GetCollection<string, SchemaSliceEmbeddingRecord>(
    │                     "hc_schema_slice__{dims}", definition)
    ├─ await collection.EnsureCollectionExistsAsync(ct)
    │
    ├─ // incremental: reuse records whose Id matches AND TextHash matches; re-embed only the rest
    ├─ Upsert(collection, chunks, fingerprint, ct)
    │     - batched embed via IEmbeddingGenerator (BatchSize, MaxConcurrency from existing options)
    │     - orphans (Fingerprint != current) → deleted
    │
    ├─ anchors      = ForwardBfsFromRoots(schema)                          [TypeAnchors + CoordinateAnchors]
    │
    ├─ parsedDoc    = new Lazy<DocumentNode>(
    │                     () => Utf8GraphQLParser.Parse(schema.ToString()))
    │
    ├─ newSnapshot  = new SchemaSliceIndexSnapshot(
    │                     fingerprint, collection, parsedDoc,
    │                     parentMap, typeFields, anchors.TypeAnchors,
    │                     anchors.CoordinateAnchors, reverseMap,
    │                     frozenOptions)
    │
    ├─ old          = Interlocked.Exchange(ref _snapshot, newSnapshot)
    └─ if old is not null: _ = DisposeAfterGraceAsync(old, gracePeriod: 30s)
```

Resumable across failures: if the embed step fails on batch 30 of 50, the first 29 are committed. On the next warmup the existing-record + TextHash reuse logic embeds only the gap.

Warmup-not-complete behavior at the endpoint: **return full SDL with `X-Schema-Slice-Mode: warming`**, not 503. The endpoint's contract is "give me schema relevant to `q` if possible, otherwise give me schema." A consumer that wanted to know we degraded reads the header.

`SchemaSliceWarmupTask` does **not** reuse `SemanticSchemaSearchOptions.WarmupFailureMode` because that option's existing default fails the executor and its fallback name is BM25-specific. `SchemaSliceOptions` owns slice-specific warmup knobs: `WarmupTimeout` and `FailExecutorOnWarmupError` (default `false`). With the default, warmup exceptions are logged and the previous snapshot (if any) remains active; host-shutdown cancellation still propagates.

### 5.2 Query path (`?q=<text>`)

```
SchemaSliceProvider.SliceAsync(schema, q, ct)
    │
    ▼
┌──────────────────────────────────────────────────────────────┐
│ Validate q                                                   │
│   - trim, normalize whitespace                               │
│   - if length > MaxQueryLength → throw SearchQueryTooLarge   │
│   - if empty after trim → return full SDL (Mode = "full")    │
└──────────────────────────────────────────────────────────────┘
    │
    ▼
┌──────────────────────────────────────────────────────────────┐
│ Snapshot check                                               │
│   currentFingerprint = SchemaFingerprinter.ComputeFingerprint(schema)
│   snapshot = _snapshot                                       │
│   if snapshot is null OR snapshot.Fingerprint != currentFingerprint
│       → return full SDL (Mode = "warming")                   │
└──────────────────────────────────────────────────────────────┘
    │
    ▼
┌──────────────────────────────────────────────────────────────┐
│ Embed q (one IEmbeddingGenerator call)                       │
└──────────────────────────────────────────────────────────────┘
    │
    ▼
┌──────────────────────────────────────────────────────────────┐
│ Vector search (Top-K = options.K, default 40)                │
│   filter: r.Fingerprint == snapshot.Fingerprint              │
└──────────────────────────────────────────────────────────────┘
    │
    ▼
┌──────────────────────────────────────────────────────────────┐
│ Fold hits → per-root-field score                             │
│   iterate hits in (Score desc, Coordinate asc) order         │
│   for each hit h with similarity s:                          │
│     if s < MinAbsoluteScore: break                           │
│     anchors = snapshot.CoordinateAnchors[h.Coordinate]       │
│              ?? FindPathsToRoot(h.Coordinate).Select(p=>p[0])│
│     skip if empty                                            │
│     for each rootField r in anchors (sorted ascending):      │
│       rootScore[r] = max(rootScore[r], s)                    │
│       rootHitCount[r] += 1                                   │
└──────────────────────────────────────────────────────────────┘
    │
    ▼
┌──────────────────────────────────────────────────────────────┐
│ Pick roots                                                   │
│   if rootScore is empty → return full SDL (Mode = "no-hits") │
│   sort by (rootScore desc, rootHitCount desc,                │
│            coordinate.ToString() asc — deterministic tie)    │
│   topScore = sorted[0].Score                                 │
│   take prefix where Score >= topScore * MinRelativeScore     │
│   cap at MaxRootFields                                       │
│   guarantee at least 1                                       │
└──────────────────────────────────────────────────────────────┘
    │
    ▼
┌──────────────────────────────────────────────────────────────┐
│ Build closure                                                │
│   seed = chosen root fields' return types + arg input types  │
│   BFS forward (visited-set, no depth cap):                   │
│     - output object/interface field return types             │
│     - argument input types on every kept output field         │
│     - interfaces implemented by any kept object type          │
│     - interface implementations of any in-closure interface  │
│     - union member types                                     │
│     - enum (leaf)                                            │
│     - input object field types                               │
│     - non-builtin scalars (leaf)                             │
│   collect usedDirectiveNames from kept nodes                 │
│   add directive-definition argument types to closure         │
│   final reachableTypeNames = closure after directive args    │
└──────────────────────────────────────────────────────────────┘
    │
    ▼
┌──────────────────────────────────────────────────────────────┐
│ Rewrite                                                      │
│   doc = snapshot.ParsedDocument.Value  (cached AST clone)    │
│   rewriter = new SchemaSliceRewriter(                        │
│       queryFieldsToKeep, reachableTypeNames,                 │
│       usedDirectiveNames, snapshot.RootTypeNames)            │
│   sliced = rewriter.Rewrite(doc)                             │
│   return new SliceResult(                                    │
│       Sdl: sliced.ToString(indented: true),                  │
│       Mode: "sliced",                                        │
│       Roots: chosen root field names,                        │
│       HitCount: hits.Length)                                 │
└──────────────────────────────────────────────────────────────┘
```

### 5.3 Aggregation rules — defended

- **Per-root score = max of hit similarities anchoring that root, hit count as deterministic tiebreaker, coordinate string as final tiebreaker.** "Max" because we trust cosine; sums/means bias toward broad subgraphs. The deterministic final tiebreaker matters — without it, two roots with identical (score, count) would resolve in dictionary iteration order, producing non-deterministic responses across processes and warmups (raised by minimal's reviewer §2). Hits are iterated in a deterministic order (score desc, coordinate asc) so that the `max` operation produces the same result regardless of vector-search return order.
- **`MinAbsoluteScore` (default 0.25) is the floor**, applied before any folding. Defends against the "off-topic q + one stray weak hit triggers a bad slice" failure mode raised by weighted-vote's reviewer §11. If no hit clears `MinAbsoluteScore`, fall through to `no-hits`.
- **`MinRelativeScore` (default 0.55) cuts the long tail** *after* `MinAbsoluteScore`. Defended for the same reason BM25's top-relative normalization (existing `ScoreNormalization.TopRelative`) does: absolute cosine thresholds are not portable across embedding models. Exposed as a config knob.
- **`MaxRootFields` (default 8) is a hard cap.** Defends against pathological queries that match a few hundred coordinates weakly. Exposed.
- **Always include at least 1 if anything matched.** Calibrated for the LLM use case: a slice with one root field is more useful than the full SDL when the q was specific.
- **`K=40`** for vector search. No pagination; this is one-shot. Larger K gives more hits to fold but adds noise. 40 is a defensible middle (~3× `MaxRootFields × averageAnchorsPerHit`). Exposed.

### 5.4 Edge cases enumerated (raised by minimal's reviewer §7)

| Case | Behavior |
|---|---|
| `q` empty after trim | Full SDL, `Mode: "full"` |
| `q` exceeds `MaxQueryLength` | 400 with `SearchQueryTooLarge` problem |
| Snapshot null (warming) | Full SDL, `Mode: "warming"` |
| Snapshot fingerprint does not match the request's live schema | Full SDL, `Mode: "warming"`; avoids slicing a hot-reloaded schema with stale topology. |
| Vector search returns 0 hits | Full SDL, `Mode: "no-hits"` |
| All hits have empty anchor set (only mutation/sub anchors) | Full SDL, `Mode: "no-query-anchors"` |
| Single hit with single anchor | Slice contains exactly one root field; closure may still be large — that's intended ("for now") |
| Embedding call fails | Catch, log, full SDL, `Mode: "embed-failed"` — never 5xx the endpoint |
| Snapshot swap mid-request | The request holds the snapshot captured after the fingerprint check. If the live schema had already changed, the mismatch path above would have returned full SDL; otherwise the old snapshot is coherent for that request and disposed after the grace period. |
| Schema with cycles (`User.followers: [User]`) | Closure BFS uses a visited-set on type names — natural cycle break. No depth cap needed because the visited-set bounds the walk to O(types). |
| Deep schemas (Relay connections: `Connection → edges → node → ...`) | The closure walk doesn't have a path-length cap (raised by weighted-vote's reviewer §3 against that approach's `MaxPathLength=6`). We're not enumerating paths; we're walking the type graph. No issue. |
| `q` with newlines/special chars | Trimmed and whitespace-normalized; passed verbatim to the embedder. |

## 6. SDL emission — the rewriter

```csharp
internal sealed class SchemaSliceRewriter : SyntaxRewriter
{
    public SchemaSliceRewriter(
        HashSet<string> queryFieldsToKeep,         // field names declared on Query
        HashSet<string> reachableTypes,            // type names to keep
        HashSet<string> usedDirectiveNames,        // populated in a first pass
        string queryTypeName);

    public DocumentNode Rewrite(DocumentNode document);
}
```

Rules:

| AST node | Rule |
|---|---|
| `ObjectTypeDefinitionNode` named `queryTypeName` | Keep; filter `.Fields` to those in `queryFieldsToKeep`. Drop if empty. |
| `ObjectTypeDefinitionNode` named Mutation/Subscription type | **Drop entirely in v1.** Future v2 knob: `?include=mutations`. |
| Other `ObjectTypeDefinitionNode` | Keep iff in `reachableTypes`. |
| `InterfaceTypeDefinitionNode` | Keep iff in `reachableTypes`. |
| `UnionTypeDefinitionNode` | Keep iff in `reachableTypes`. |
| `EnumTypeDefinitionNode` | Keep iff in `reachableTypes`. |
| `ScalarTypeDefinitionNode` | Keep iff in `reachableTypes` and not a built-in (`String`, `Int`, `Float`, `Boolean`, `ID`). |
| `InputObjectTypeDefinitionNode` | Keep iff in `reachableTypes`. |
| `DirectiveDefinitionNode` | Keep iff in `usedDirectiveNames`. |
| `SchemaDefinitionNode` | Rewrite operation types: only `query: Query`. |

Two-pass plus a closure expansion: first pass applies the root/type filters and collects `DirectiveNode.Name.Value`s from kept nodes. Then the provider adds argument/input/scalar types referenced by the corresponding kept `DirectiveDefinitionNode`s to the reachable-type closure. The final rewrite filters directive definitions by `usedDirectiveNames` and type definitions by the expanded closure. Correctness-over-cleverness.

The rewriter operates on a *clone* of `snapshot.ParsedDocument.Value` — the cached document is never mutated. `DocumentNode` is immutable in HC, so `Rewrite` returns a new tree by construction; the cache is safe to share.

## 7. Endpoint wiring

In `src/Gateway/Program.cs`, between `app.MapGraphQL()` and the OpenAPI handler:

```csharp
app.MapSemanticSchemaSlice("/graphql/schema");
```

The public endpoint extension lives in the `SemanticSearch` assembly so `SchemaSliceProvider` can remain `internal`. It resolves the provider manually from `HttpContext.RequestServices`; this is important because a nullable minimal-API parameter for an unregistered service can still fail binding before the handler runs.

```csharp
public static IEndpointRouteBuilder MapSemanticSchemaSlice(
    this IEndpointRouteBuilder endpoints,
    string pattern = "/graphql/schema")
{
    endpoints.MapGet(
        pattern,
        async (HttpContext ctx, IRequestExecutor executor, CancellationToken ct) =>
        {
            var q = ctx.Request.Query["q"].ToString();
            var slicer = ctx.RequestServices.GetService<SchemaSliceProvider>();

            if (string.IsNullOrWhiteSpace(q) || slicer is null)
            {
                ctx.Response.Headers["X-Schema-Slice-Mode"] = slicer is null ? "disabled" : "full";
                return Results.Text(executor.Schema.ToString(), "text/plain");
            }

            try
            {
                var result = await slicer.SliceAsync(executor.Schema, q, ct);
                ctx.Response.Headers["X-Schema-Slice-Mode"] = result.Mode;
                ctx.Response.Headers["X-Schema-Slice-Roots"] = string.Join(",", result.Roots);
                ctx.Response.Headers["X-Schema-Slice-Hits"] = result.HitCount.ToString();
                return Results.Text(result.Sdl, "text/plain");
            }
            catch (SearchQueryTooLargeException)
            {
                return Results.Problem(statusCode: 400, title: "Query too long");
            }
        });

    return endpoints;
}
```

DI extension in `src/SemanticSearch/SemanticSchemaSearchExtensions.cs` mirrors the existing factory-based `AddSemanticSchemaSearch` shape:

```csharp
public static IFusionGatewayBuilder AddSemanticSchemaSlice(
    this IFusionGatewayBuilder builder,
    Func<IServiceProvider, IEmbeddingGenerator<string, Embedding<float>>> embeddingFactory,
    Func<IServiceProvider, VectorStore> vectorStoreFactory,
    Action<SchemaSliceOptions>? configure = null);
```

`src/SemanticSearch.OpenAI/OpenAISemanticSearchExtensions.cs` adds the symmetric OpenAI overload:

```csharp
public static IFusionGatewayBuilder AddSemanticSchemaSlice(
    this IFusionGatewayBuilder builder,
    string openAiApiKey,
    Func<IServiceProvider, VectorStore> vectorStoreFactory,
    string model = "text-embedding-3-small",
    int dimensions = SchemaSliceDefaults.DefaultDimensions,
    Action<SchemaSliceOptions>? configure = null);
```

Registered from `Program.cs` next to `AddSemanticSchemaSearch`, only when `openAiKey` is present. The endpoint is registered unconditionally with `MapSemanticSchemaSlice`; missing registration becomes `X-Schema-Slice-Mode: disabled` inside the endpoint.

**Hot-reload + no-hits fallback note:** when the endpoint falls back to "full SDL" (no-hits, warming, embed-failed), it serves `executor.Schema.ToString()` directly — *not* a stringified version of the snapshot's cached `ParsedDocument`. The cached doc is for the rewriter; fallbacks should reflect the live schema even mid-swap.

## 8. Shared text builder — refactor not copy-paste

Minimal's reviewer §5 was right: copying `SchemaIndexer.cs`'s 593 lines wholesale duplicates ~80% shared formatting code that any indexer would want. We refactor it.

### Plan
1. Extract type/field/inputfield text-building helpers from `SchemaIndexer.cs` into a new `internal static class SchemaChunkTextBuilder` (same namespace).
2. Keep `SchemaIndexer.Index` as-is — it now calls `SchemaChunkTextBuilder` for the chunk text.
3. `SchemaSliceChunker` (new) — produces `SchemaSliceEmbeddingRecord` chunks using `SchemaChunkTextBuilder` for text + the `ParentTypeName`, `IsRootChild`, etc. for the slice-specific record fields. It owns slice-specific kind strings (`Type`, `Field`, `InputField`, `EnumValue`) instead of depending on the existing `ChunkKind` enum, so the existing semantic-introspection index can remain behavior-identical. Does NOT emit edge chunks.
4. Both `SchemaIndexer` and `SchemaSliceChunker` produce the parent map + reverse map by the same walk; lift that into a small `SchemaWalkResult` helper too.

The stray `Console.WriteLine` (constraint #4) lives in `BuildEdgeChunk` which we don't call. Filing a follow-up issue is appropriate; deleting it in this PR widens the blast radius.

## 9. Files

### New (in `src/SemanticSearch/`)

| File | Purpose |
|---|---|
| `SchemaSliceEmbeddingRecord.cs` | Vector record per §4.2. |
| `SchemaSliceChunker.cs` | Walks the schema, emits Type/Field/InputField/EnumValue records; produces parent map + reverse map. |
| `SchemaSliceIndexSnapshot.cs` | Frozen maps + collection handle + lazy parsed doc. |
| `SchemaSliceProvider.cs` | Orchestrator. `EnsureIndexAsync`, `SliceAsync`. Volatile snapshot. |
| `SchemaSliceRewriter.cs` | `SyntaxRewriter` subclass per §6. |
| `SchemaSliceWarmupTask.cs` | `IRequestExecutorWarmupTask`; calls `provider.EnsureIndexAsync`. |
| `SliceResult.cs` | `record SliceResult(string Sdl, string Mode, IReadOnlyList<string> Roots, int HitCount)`. |
| `SchemaSliceOptions.cs` | Per-feature options: `MinAbsoluteScore` (0.25), `MinRelativeScore` (0.55), `MaxRootFields` (8), `K` (40), `MaxQueryLength` (1024), `WarmupTimeout`, `FailExecutorOnWarmupError` (false), etc. Does NOT reuse `SemanticSchemaSearchOptions` — the slice endpoint has different knobs and a different fallback contract. |
| `SchemaSliceDefaults.cs` | Shared constants, including `DefaultDimensions = 1536`, so defaults are named in code instead of repeated magic numbers. |
| `SchemaChunkTextBuilder.cs` | Extracted shared text formatting from `SchemaIndexer.cs`. |
| `SchemaForwardWalker.cs` | Shared forward-traversal helper used by both the anchor BFS (warmup) and the closure BFS (per request). Single visited-set policy, single set of edge rules. |
| `SemanticSchemaSliceEndpointExtensions.cs` | Public `MapSemanticSchemaSlice` endpoint extension; keeps `SchemaSliceProvider` internal while letting Gateway wire the endpoint. |

### Modified

| File | Change |
|---|---|
| `src/SemanticSearch/SchemaIndexer.cs` | Delegate chunk text building to `SchemaChunkTextBuilder`. No behavior change. |
| `src/SemanticSearch/SemanticSchemaSearchExtensions.cs` | Add `AddSemanticSchemaSlice` extension. |
| `src/SemanticSearch.OpenAI/OpenAISemanticSearchExtensions.cs` | Mirror OpenAI helper for slice provider symmetric to existing `AddSemanticSchemaSearch(openAiKey, ...)`. |
| `src/Gateway/Program.cs` | Call `AddSemanticSchemaSlice(...)` under the OpenAI-key guard; call `app.MapSemanticSchemaSlice("/graphql/schema")` unconditionally. |

### New test project

| File/Project | Purpose |
|---|---|
| `src/SemanticSearch.Tests/` | Unit/snapshot tests for chunking, warmup idempotency, stale-snapshot fallback, closure completeness, and SDL rewrite validity. |

No changes required to: `SemanticSchemaSearchProvider.cs`, `SchemaIndexSnapshot.cs`, `SemanticSearchWarmupTask.cs`. Zero risk to existing semantic introspection.

## 10. Observability

Three response headers (raised by minimal's reviewer §8):

- `X-Schema-Slice-Mode`: `full` | `sliced` | `warming` | `no-hits` | `no-query-anchors` | `embed-failed` | `disabled`.
- `X-Schema-Slice-Roots`: comma-separated list of chosen root field names (empty when not `sliced`).
- `X-Schema-Slice-Hits`: total vector-search hits before folding (for diagnosing "why so few/many roots?").

The gateway already calls `UseCors(c => c.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin())` in `Program.cs:80`. Browser clients need `Access-Control-Expose-Headers` to *read* response headers cross-origin (raised by devil's advocate §8). The endpoint sets:

```csharp
ctx.Response.Headers["Access-Control-Expose-Headers"] =
    "X-Schema-Slice-Mode,X-Schema-Slice-Roots,X-Schema-Slice-Hits";
```

Logging at `LogLevel.Information`: per request the mode, hit count, chosen roots, elapsed ms. `q` itself logged at `Debug` only (no PII concern; the demo schema is public).

No metrics in v1. If this endpoint sees real traffic, the obvious adds are histogram of slice latency and counter of mode outcomes.

## 11. Why this and not the alternatives

**Vs. weighted vote** — weighted vote's worked example actually demotes the most lexically-relevant root (`Query.forecastFor` for q="psi forecast") because its depth-decay and pathRank arithmetic outweigh the lexical signal. Cosine alone, without per-path arithmetic, kept the right root in the minimal walkthrough. Aggregation can be added later as a `IRootAggregator` strategy — the snapshot's `CoordinateAnchors` and `ReverseMap` are sufficient inputs.

**Vs. two-stage with `IPruningStrategy`** — Stage 2 plumbing is YAGNI for v1: five abstractions for a feature that's off. The `ParentTypeName` indexed column (the one part of two-stage that's genuinely forward-compatible) we *kept*. Per-field pruning can be a v2 PR; it adds a `SchemaSliceRewriter` constructor parameter and a `Dictionary<string, HashSet<string>>` argument. The record shape doesn't change.

**Vs. reusing the existing index** — the existing `SemanticSchemaSearchProvider` indexes types, fields, AND edge chunks, against a contract (`ISchemaSearchProvider` with paginated cursored results) shaped for `__search` GraphQL introspection. The endpoint's job is *slice once, return SDL* — different contract, different ranking concerns. Sharing infrastructure (embedder + vector store host) covers the value of "reuse"; conflating the two indices would muddy diagnosis when one underperforms.

**Vs. runtime-schema-level slicing (no AST)** — `ISchemaDefinition` is immutable; reconstructing a subset via `SchemaBuilder` is verbose and slow. The AST rewrite is ~100 lines of `SyntaxRewriter` and produces correct SDL by construction.

**Vs. JSON response with structured metadata** — the user asked for SDL. JSON would force consumers (especially LLMs) to assemble SDL themselves, losing the "drop it into a `.graphqls` file" property. Diagnostic metadata is exposed via response headers; a future `?explain=1` could return JSON for tooling.

## 12. Honest weaknesses (kept from the reviews)

1. **`MinRelativeScore = 0.55` and `K = 40` are still hand-tuned defaults.** Exposed as options. Calibrating them against a real eval set is future work; for the demo schema they produce usable slices.
2. **Full type closure can be large** — e.g. picking `Query.areaByName` with type `Area` may transitively pull 30+ types. The user accepted this ("for now"). v2 per-field pruning is the answer; this plan keeps the closure walk in one method so v2 can hook in.
3. **Mutation/Subscription deliberately omitted.** Documented. v2 `?include=mutations` knob.
4. **`InMemoryVectorStore`'s lack of filter pushdown** means `Fingerprint`-filtered searches do a full scan. For a 700-record collection this is microseconds; not a v1 concern.
5. **Hot reload triggers a full anchor rebuild** every time. Sub-second on the demo schema; could grow on a huge schema. Acceptable for v1.
6. **`SchemaCoordinate` is used as a string key throughout** rather than as the struct. Dictionary semantics on the struct have not been verified in this plan; sticking to string keys removes that risk. Cost: a `.ToString()` per use, negligible.

7. **The whole feature might be over-engineered for a case-study demo** (devil's advocate §1, §9). A 50-line BM25 endpoint over schema text could plausibly produce the same case-study finding ("smaller schema slice → fewer LLM tokens → cheaper agent"). We are building this anyway because the user explicitly asked for embeddings + a new index + a parent map — not BM25. The case study will *include* the embedding-based slice as one strategy alongside `__search`/REST/full-SDL; comparing it to a BM25 slice would be a useful follow-up but not a blocker.

8. **`Lazy<DocumentNode>` caching has a narrow win window** (devil's advocate §5). Warmup doesn't force the lazy; first `?q=` request on a fresh snapshot pays the parse cost. On hot reload the new snapshot's lazy is reset. The win materializes only on the 2nd-through-Nth request of a snapshot. For a low-traffic demo endpoint this matters little; the cache is kept because (a) it makes the parse cost a known one-time event rather than a per-request tax, and (b) removing it later is one line. If demo profiling shows it's pointless we drop it.

## 13. Phases (implementation plan)

This isn't a task list — it's the work decomposed into commit-sized chunks the implementer can keep separate.

1. **Refactor**: extract `SchemaChunkTextBuilder` from `SchemaIndexer.cs`. No behavior change. Tests still pass.
2. **Skeleton**: `SchemaSliceEmbeddingRecord`, `SchemaSliceOptions`, `SchemaSliceIndexSnapshot`, `SliceResult`. No logic yet, just types.
3. **Chunker**: `SchemaSliceChunker` produces records + maps + reverse map. Unit-test against a fixture schema.
4. **Provider — warmup half**: `SchemaSliceProvider.EnsureIndexAsync` does the upsert + anchor BFS + snapshot swap. Unit-test that two calls with the same schema are idempotent.
5. **Provider — query half**: `SliceAsync` does embed + search + fold + closure + rewrite. Returns `SliceResult`.
6. **Rewriter**: `SchemaSliceRewriter`. Snapshot-test against the demo schema for a handful of queries.
7. **Tests**: Add `SemanticSearch.Tests` coverage for chunker output, warmup idempotency, stale-snapshot fallback, closure completeness, and rewriter snapshot validity.
8. **DI**: `AddSemanticSchemaSlice` extension. Warmup task registration.
9. **Endpoint**: `MapSemanticSchemaSlice("/graphql/schema")` in `Program.cs`. Manual curl against the running gateway.
10. **Observability**: response headers + structured logging.

Total: ~1000–1200 LOC of new product code, ~100 LOC of refactor, plus tests; no changes to existing semantic-search behavior.
