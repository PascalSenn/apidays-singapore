# Final Review of `draft-plan.md`

Posture: devil's advocate before ship. The draft is a serious synthesis and most of the prior-review fire has been answered. There are still real bugs, some hand-waving, and one factual claim that is wrong in the small but right in the large. Walking the checks the brief asked for.

---

## 1. Did the synthesis address each review's "must change" / "fundamental flaw" items?

### Approach A review

| Review demand | Draft status |
|---|---|
| Fix `vec0` DDL: use `auxiliary` cols, set `distance_metric=cosine` | **Partial.** §4 names both bugs explicitly and waves "the MEAI connector handles this automatically." This is a delegation, not a verification. See item 7 below. |
| `FallbackToBM25OnFailure` default `true` is a footgun → default `false` | **Done.** §3.3 / §7: `WarmupFailureMode.ThrowAndFailExecutor` is the default. The only fallback option (`DegradeToBM25WithLoudWarning`) emits both an `Error` log and an OTel counter. Good. |
| Drop the 13-byte query-bound cursor; match BM25's 4-byte offset | **Rejected — kept the hash cursor.** §3.2 / §5.2 / §7. The draft argues the clean-error UX is worth it. See item 6. |
| Ship `linux-arm64`, `linux-musl-x64` at minimum | **Done.** §11 lists seven RIDs including both. |
| Per-batch resumability | **Not addressed.** The warmup loop in §5.1 still uses an all-or-nothing pattern — `Interlocked.Exchange` runs only after every batch upserts. If the warmup is killed mid-build (pod eviction, OOM, OpenAI 5xx after batch 30 of 50), the work done so far is not committed because the *snapshot swap* hasn't happened. The vector store rows from batches 1..30 likely **are** in SQLite already (each `UpsertAsync` is its own transaction by default), but the next warmup re-embeds them anyway because it just checks `anyExisting`. The draft inherits A's resumability gap. |
| Hardcoded OpenAI SDK | **Done.** MEAI generator + MEAI VectorStore. |
| Native binary as perf benefit doesn't justify itself at N≤10k | **Implicitly accepted.** The draft ships sqlite-vec by default but allows InMemory; that's the right balance. |

### Approach B review

| Review demand | Draft status |
|---|---|
| Honor user's "vector search in SQLite" ask, not in-memory by default | **Done.** Default is `.UseSqliteStore()`. |
| Persist by default (not opt-in) | **Done.** Same. |
| Top-relative normalization to match contract | **Done.** §6 makes `TopRelative` the default. |
| Atomic swap correctness during hot reload | **Done.** §3.2 / §5.1 use `Interlocked.Exchange` and 30s grace-period dispose. |

### Approach C review

| Review demand | Draft status |
|---|---|
| Reject hybrid as primary design | **Done.** §2 and §3.2 state explicitly "no hybrid, no rerank." |
| If hybrid wanted, ship as composition wrapper later | **Implied** ("composition wrappers can come later if the community wants them — they sit *above* this provider, not inside it") but there is no hook making this easier than today. See item 10. |

### Approach D review

| Review demand | Draft status |
|---|---|
| Don't ship both custom `IVectorStore` and MEAI adapter | **Done.** Uses MEAI's `VectorStoreCollection<TKey,TRecord>` directly. |
| Add explicit `WarmupFailureMode` | **Done.** §3.3 / §7. |
| Builder slot validation — specify mechanism | **Done.** §3.3: `IPostConfigureOptions<>` + `IValidateOptions<>` at registration time. |
| Use `services.Replace`, not `RemoveAll+Add` | **§1.2 says `services.Replace`. Done.** |
| Score normalization default = `TopRelative` | **Done.** |
| Fingerprint scheme version vs content hash | **Partial.** §8 uses `"v1:"` prefix; describes a migration story by prefix match, but there's no separate column. Acceptable for v1, flag for v2. |
| Cursor under hot reload — adopt A's hash-keyed design | **Done.** §3.2 / §5.2. |
| Multi-tenant story | **§7 last row** asserts per-executor singleton scope solves it. Plausible — `_snapshot` is per provider instance, and one schema → one executor → one provider. But the draft does not call out that `VectorStoreCollection` is shared across providers; the `Filter = r.Fingerprint == snapshot.Fingerprint` predicate is what isolates rows. Worth one sentence; currently glossed. |

### Net

The synthesis lands most of the review demands. The two open items from the A review (per-batch resumability and DDL verification) are the biggest unfinished business.

---

## 2. Cursor / `normalizationMode` toggle bug — **CONFIRMED LATENT BUG**

§3.2:

> The query hash is `XxHash64(fingerprint || model || dims || query || minScore || **normalizationMode**)`.

§6 says `ScoreNormalization` is an option (default `TopRelative`). Nothing in §5.2 or §3.2 forces options to be immutable post-startup. If an operator changes `ScoreNormalization` via `IOptionsMonitor<SemanticSchemaSearchOptions>` reload (which is the standard .NET options pattern that the draft never explicitly opts *out* of), every outstanding cursor silently invalidates with `InvalidSearchCursorException` on next paginate. No reload, no schema change, just a config flip.

The draft doesn't bind options to a snapshot. The `SchemaIndexSnapshot` in §3.2 has `(Fingerprint, reverseMap, rootTypes, VectorStoreCollection)` — *no captured options*. So:

- Either the snapshot must also capture the normalization mode (and the hash builder must read from the snapshot, not live options),
- Or options must be marked non-reloadable (drop `IOptionsMonitor`, register as `IOptions`-only).

Either is a one-line fix but the draft has neither. Flag.

**Severity: medium.** It's a corner case but it's silently wrong rather than visibly wrong, which is the worst failure class.

---

## 3. MEAI VectorData status — **FACTUALLY WRONG IN PROSE, CORRECT IN SPIRIT**

§1.7:

> "Microsoft.Extensions.VectorData hit 1.0 in mid-2025."

Per nuget.org and learn.microsoft.com (verified at review time):
- `Microsoft.Extensions.VectorData.Abstractions` is **10.x**, not 1.x. **10.0 GA shipped 2026-02-19**, not mid-2025.
- Latest version is `10.6.0` (2026-05-12).
- `VectorStoreCollection<TKey,TRecord>` is real, abstract, lives in `Microsoft.Extensions.VectorData.Abstractions.dll`.
- The API used in §5.2 (`SearchAsync<TInput>(TInput, int, VectorSearchOptions<TRecord>, CancellationToken)`) matches the actual shipped signature.

So: **the architecture survives.** The factual error is just the version-number history in §1.7; fix that sentence and the rest is fine. Recommend: "`Microsoft.Extensions.VectorData.Abstractions` hit 10.0 GA in February 2026, version 10.6 at draft time."

A second small concern: §3.2 hard-codes `[VectorStoreVector(Dimensions = 1536, ...)]` on the `SchemaEmbeddingRecord`. Attribute values are compile-time constants. The whole point of supporting `Dimensions=512` as an option is undermined if the record's attribute is `1536`. Either (a) ship multiple record types for different dimension buckets, (b) use the configuration-time alternative the MEAI 10.x line ships (`VectorStoreCollectionDefinition` / fluent record definition without attributes), or (c) drop the option and pick one dimension. The draft doesn't pick. **Flag as design hole.**

---

## 4. `InternalsVisibleTo` from `HotChocolate.Types` to a new shipped package — **CLAIM IS ACCURATE**

§9 says "Same pattern already used internally in graphql-platform." Verified against `src/HotChocolate/Core/src/Types/HotChocolate.Types.csproj`:

```
<InternalsVisibleTo Include="HotChocolate.ApolloFederation" />
<InternalsVisibleTo Include="HotChocolate.AspNetCore" />
<InternalsVisibleTo Include="HotChocolate.Authorization" />
<InternalsVisibleTo Include="HotChocolate.Caching" />
<InternalsVisibleTo Include="HotChocolate.CostAnalysis" />
<InternalsVisibleTo Include="HotChocolate.Data" />
<InternalsVisibleTo Include="HotChocolate.Types.CursorPagination" />
<InternalsVisibleTo Include="HotChocolate.Types.Errors" />
<InternalsVisibleTo Include="HotChocolate.Types.Mutations" />
<InternalsVisibleTo Include="HotChocolate.Types.NodaTime" />
<InternalsVisibleTo Include="HotChocolate.Types.OffsetPagination" />
... and ~20 others
```

These are shipped NuGets, not just test assemblies. The precedent is solid. Adding `HotChocolate.Types.Search.Semantic` to that list is consistent with existing project conventions. **Approve.**

---

## 5. The "executor not yet warmed" null check — **DEFENSIVE, NOT PAPERING OVER**

§7 says `if (snapshot is null) throw InvalidOperationException("executor not warmed up")`.

Per scout-schema.md §4: `WarmupExecutorAsync` is awaited before the new executor is exposed (line 159 of `FusionRequestExecutorManager.cs`). So under normal lifecycle, `SearchAsync` should never see a null snapshot — the executor isn't externally addressable until warmup returns.

But:
- If `WarmupFailureMode = DegradeToBM25WithLoudWarning` and warmup throws, the snapshot path replaces the snapshot with a `BM25Fallback` snapshot (§5.1). So `snapshot` is non-null. OK.
- If a future code path constructs the provider outside the executor warmup pipeline (e.g., a unit test, a direct DI resolve in a non-GraphQL caller), `_snapshot` is null.
- If `EnsureIndexAsync` is called for the first time during a `SearchAsync` because the warmup task was somehow skipped (e.g., consumer wired their own executor without the warmup task), the null check fires.

So: the check is correct as defensive programming. Not papering over a lifecycle hole — the lifecycle guarantee is real. **Keep the check, no action.**

---

## 6. Stale cursor → `InvalidSearchCursorException` vs BM25's "silent offset" — **JUSTIFIED DIVERGENCE BUT UNDOCUMENTED**

BM25's current behavior: cursor is `base64(int32 offset)`. After schema reload (or a different query string from the user), the cursor decodes to a numeric offset that points into whatever ranking the *current* query produces. The user sees results that are not related to their previous page, with no error. The draft's design throws cleanly instead.

Cases:

1. **User pastes a cursor from a different query into a new search.** BM25 silently slices the new ranking at that offset → wrong results. Draft errors out → user understands.
2. **User holds a cursor over a schema hot reload.** Both designs change the underlying ranking. BM25 silently returns a page from the new ranking; draft errors.
3. **User holds a cursor across a `ScoreNormalization` config flip.** See item 2 above — silent invalidation.

For cases 1 and 2, the draft's behavior is objectively better. For case 3 it's a footgun introduced by the design choice in item 2.

The divergence from BM25 is real. The justification is sound. **But the draft does not call out the behavioral difference for consumers who already integrate with BM25's cursor.** A `__search` consumer migrating from BM25 to semantic will get `InvalidSearchCursorException` for things that previously worked. Document this in §6 (or wherever consumer migration notes live).

**Severity: low.** Documentation gap.

---

## 7. vec0 `PARTITION KEY` / `auxiliary` / DDL — **WAVED, NOT VERIFIED**

§4 says:

> "We let MEAI's SQLite vector connector own the DDL — it understands sqlite-vec virtual tables and the partitioning model."

And:

> "Non-vector columns are `auxiliary` (or live in a sidecar table) — they're not first-class searchable columns. **The MEAI connector handles this automatically.**"

This is the assertion the A-review specifically flagged as a P0 bug ("As written, the storage layer will not compile or will silently rank by L2"). The draft "fixes" this by saying the MEAI connector does it correctly. **I cannot verify this without reading the actual connector source.** The package the draft cites in §10 is `Microsoft.Extensions.VectorData.SqliteVec` "(or Microsoft.SemanticKernel.Connectors.SqliteVec until the rename ships)" — itself unstable / mid-rename per §14.3.

Reasons to be skeptical:

- The MEAI SqliteVec connector is a young package; its DDL output may or may not currently emit `auxiliary` for non-vector columns. Possibly fine, possibly not.
- The `DistanceFunction = DistanceFunction.CosineSimilarity` attribute in §3.2 is mapped to `distance_metric=cosine` *if the connector respects it*. The attribute is real (MEAI 10.x), but the SqliteVec connector's translation of that attribute to vec0 DDL needs to be verified.
- The illustrative DDL in §4 *itself* is incorrect-looking (it has `coordinate TEXT` as a free non-vector column without the `auxiliary` qualifier, even though the prose claims auxiliary). That's confusing: is §4 showing what the connector emits (in which case it's still buggy)? Or is it pseudo-DDL for the reader (in which case it should say so)?

**Required before P3:** add a P3 entry to "build a tiny smoke test that creates a collection, runs `EnsureCollectionExistsAsync`, dumps `.schema` from the SQLite file, and asserts the DDL contains `auxiliary` and `distance=cosine`." That's the only way to confirm the assertion without auditing the connector source.

**Severity: high if the connector is wrong, low if right.** The risk of shipping without verifying is real because the prior review specifically called this out.

---

## 8. Hot-reload swap correctness — connection lifecycle — **UNDER-SPECIFIED**

§3.2 / §5.1:

> "The previous snapshot's `VectorStoreCollection` reference is disposed after a grace period so in-flight queries against the old executor finish cleanly."

Two things to verify:

**(a) Does `VectorStoreCollection` own a SQLite connection?** Looking at the Microsoft Learn docs for the abstract class: it implements `IDisposable`, with `Dispose()` calling `Dispose(true)` — *exactly* what you'd expect to release a connection or pool. The concrete `SqliteVecCollection` (from the MEAI SqliteVec connector) holds an underlying `SqliteConnection` per the connector's source pattern. So yes, disposing the collection disposes the connection.

**(b) Can SQLite tolerate disposing connection A while connection B is reading the same DB file?** With WAL mode and `PRAGMA journal_mode=WAL` (which §4 enables), this is the safe pattern. Multiple readers, single writer; reader connections can come and go freely. **The only risk** is on **Windows** where file-locking semantics historically differ:

- Windows + SQLite + WAL: locking is range-based on the WAL file, not the main DB file. Closing connection A while connection B reads is well-supported.
- Windows + sqlite-vec virtual tables: vec0 stores indexed data in shadow tables (`_vec_chunks`, `_vec_rowids`); these are regular SQLite tables, same locking rules apply.
- The 30s grace period is generous; in-flight reads under typical query latency (<200ms) will all complete.

**Verdict: probably correct, but worth a Windows integration test in P3.** The draft doesn't say "verify on Windows," and the prior review on hot-reload (review-sqlite-vec-persistent §11 item 7) flagged pool ownership as unclear. Still unclear in the draft. Recommend §5.1 add one sentence: "Disposing the snapshot disposes the captured `VectorStoreCollection`, which closes its owned connection. WAL mode permits this concurrently with reads on the new snapshot's connection."

**Severity: low. Verify in CI.**

---

## 9. Token budgeting — **CONSERVATIVE BUT NOT WRONG**

§12: "200 docs × ~10 tokens".

10 tokens average is **low** for `name + " " + description`. Realistic distribution:
- Bare names (no description): ~3 tokens (e.g., `userByEmail` → 3 tokens).
- Type + short description: ~15–25 tokens.
- Field + descriptive paragraph: 50–200 tokens (some teams write proper docstrings).

A 200-coordinate schema where every member has a real description is probably 5,000–15,000 tokens, not 2,000. Cost: $0.0001–$0.0003 per cold build, not $0.00004. **Still negligible.** But if a user picks `text-embedding-3-large` (per §3.3 alternate config), it's $0.00065–$0.002. Order of magnitude higher but absolute still cheap.

For 10k-coordinate federated supergraphs (review B item 2 cited OneGraph in-repo at ~64k members; GitHub schema ~5k), §12 says "~12 seconds for warmup … ~$0.002 per fingerprint." At realistic 50-tokens/doc: 500k tokens × small = $0.01, × large = $0.065. Cold-start cost for a fleet of pods doing simultaneous warmups (deploy day) can be noticeable. Still under $1, but the draft's "~$0.00004" is a charming under-estimate.

**Recommend:** rewrite the cost row in §12 with two cell pairs: "small (default) / large (opt-in)" and note that description-rich schemas multiply by 5×. Not blocking.

**Severity: low. Cosmetic.**

---

## 10. What got dropped — was it the right call?

### `PageSessionCache` (approach A's per-query result cache for re-paging without re-embedding) — **DROPPED, ARGUABLE**

The draft (§5.2) re-embeds the query on every page. At ~100ms per OpenAI call, paginating 5 pages = 500ms total instead of 100ms+ε. For AI agents that aggressively page through `__search`, this is real latency tax. The A approach amortized it via a 5-minute sliding cache; the draft cites cache-eviction complexity as the reason and defers to v2 (§14.1, "high-QPS agent workloads…defer to v2").

The decision is defensible — the cache's failure modes (stale cursor errors after eviction) ate the review of A. But the draft's cursor-binds-to-query-hash design *already* solves the staleness problem cleanly: if the cache evicts, you re-embed-and-re-rank, and the cursor's `queryHash` still validates because it doesn't depend on cache state. So the architectural reason to drop the cache (cursor incoherence) is already gone. What's left is "memory pressure" — solvable with a bounded LRU.

**My read: the right call for v1, but mention the LRU possibility in §14.1.** Currently §14.1 says it was rejected; it was actually deferred. The hook for v2 is the cursor design already in place — that's a positive, not just a defer.

### Approach C's hybrid as a composition wrapper — **NO HOOK PROVIDED**

§3.2 says: "Composition wrappers can come later if the community wants them — they sit above this provider, not inside it."

This is true for any `ISchemaSearchProvider` — a community member can register a wrapper that delegates to two underlying providers and fuses. **But the draft doesn't make it easier than today.** It doesn't extract a fusion helper, doesn't expose a "raw scored coordinates" output, doesn't document the wrapper pattern. The C-review's mild ask ("ship hybrid later as composition wrapper") is met only in the trivial sense that nothing prevents it.

Not actually a problem. The interface seam is already at the right level.

---

## 11. Hand-waving / unclear / contradictory items

1. **§3.2 `[VectorStoreVector(Dimensions = 1536, ...)]`** is a compile-time constant on the record but §3.3 lists `c.Dimensions = 1536` as a configurable option (with "512 reduces cost ~3×" comment). These are incompatible. See item 3.

2. **§4 illustrative DDL** mixes the prose claim ("non-vector columns are auxiliary") with example SQL that doesn't have `auxiliary`. Either fix the example or label it clearly as "for reference, the actual DDL is owned by the MEAI connector and may differ."

3. **§5.2 `var k = Math.Min(150, (offset + first) * 2 + 10)`** — for `offset=0, first=10` this is `k=30`, which underfetches relative to A's `max(first*4, 50)`. Probably fine but the rationale isn't given. If the user calls with `first=150`, `k = min(150, 310) = 150`, so the cap binds. Edge case — likely acceptable.

4. **§7 "Multi-tenant" row** glosses over that providers share a `VectorStoreCollection` instance via DI (since `.UseSqliteStore(path)` typically registers one). The per-provider snapshot has its own fingerprint, and KNN is filtered by `Filter = r.Fingerprint == snapshot.Fingerprint`, so isolation is correct. But the §7 cell reads as if each provider has its own collection. One-sentence fix.

5. **§10 packages: "three packages (not D's four)"** — the layout lists `Types.Search.Semantic`, `Types.Search.Semantic.OpenAI`, `Types.Search.Semantic.Sqlite`, *and* `Fusion.Search.Semantic`. That's four. Minor inconsistency.

6. **§14.3 SqliteVec connector naming** — explicitly says "we pin to whatever's current at implementation time and re-check before P3 ships." Defers a real dependency-stability question. Acceptable, but P3 should explicitly add an acceptance criterion: "the named connector NuGet exists, supports cosine via `DistanceFunction`, emits `auxiliary`-qualified non-vector columns."

7. **No explicit story for `IDirectiveDefinition`**. BM25 excludes directives per scout-provider.md §3 ("directives have no fetch path and are excluded from search"). The draft inherits this implicitly via `SchemaIndexer.Index(schema)` reuse but doesn't explicitly confirm. Not a bug; flag for documentation.

8. **No mention of OTel instrumentation for the embedding call latency** (the A review §8 item 6 asked for this). MEAI's `IEmbeddingGenerator` produces `Activity` spans by default in current versions, so we likely inherit it for free. Worth one sentence in §5.2 that confirms.

---

## Bottom line

The synthesis is good. It correctly picks D's shape, A's persistence/atomicity, B's MEAI abstraction commitment, and rejects C's hybrid scope creep. Most of the prior review fire is doused.

Remaining issues, in priority order:

1. **(high) DDL claim is delegated, not verified** (item 7). Add a P3 acceptance test that inspects the actual SQLite schema the connector creates. Until then, the "fixes A's P0 bug" claim is unconfirmed.
2. **(high) `Dimensions` attribute vs option contradiction** (item 3 / item 11.1). Pick: either drop the option, ship per-bucket record types, or use the MEAI fluent-definition API.
3. **(medium) `normalizationMode` in cursor hash + `IOptionsMonitor` reload silently invalidates cursors** (item 2). Snapshot must capture options, or options must be marked non-reloadable.
4. **(medium) Per-batch resumability gap** (item 1, A.5). Cold build that fails on batch 30/50 wastes batches 1..29 on next attempt.
5. **(low) §1.7 factual error: VectorData is 10.x GA Feb 2026, not 1.0 mid-2025** (item 3).
6. **(low) Documentation gaps**: cursor migration note from BM25 (item 6), Windows hot-reload test (item 8), token budget realism (item 9), package count typo (item 11.5), connector pin acceptance criteria (item 11.6), directives note (item 11.7), OTel statement (item 11.8).

## Verdict

**Fix these 4 things first** (items 1–4 above), accept items 5–6 as documentation polish in the same pass, then ship. The architecture is sound; the remaining work is implementation rigor and verification, not redesign.
