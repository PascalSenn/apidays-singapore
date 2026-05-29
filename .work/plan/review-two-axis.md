# Devil's-Advocate Review — Approach D (Two-Axis)

**Verdict up front: weak accept, with substantial rework required.** The decomposition is defensible and the API ergonomics are the best of the four proposals. But the document hand-waves over three load-bearing claims (warmup safety, slot validation, registration order), reinvents a primitive that already exists in MEAI without a hard technical reason, and is silent on cursor invalidation, multi-tenancy, and v1→v2 migration. As written, this proposal is not implementation-ready.

---

## 1. Reinventing `IVectorStore` — worst of both worlds

The proposal's justification (§1.4) does not survive scrutiny in 2026:

- **"Compile-time dimensions" via attributes.** True for MEAI's `[VectorStoreRecordVector(Dimensions = N)]`, but the proposal's *own* solution sidesteps this by passing `dimensions` as a runtime parameter on every call. That's the same workaround the MEAI bridge would need. Net advantage: zero.
- **"3-method surface vs. full CRUD + filtering."** Aesthetic argument, not technical. A user implementing `IVectorStore` against Qdrant must still write the same code — translate `(version, model, dims)` to a collection/namespace, upsert vectors, run KNN. The MEAI surface is wider but the additional methods are no-ops you don't have to implement well; Microsoft's connector packages handle them.
- **"Pre-1.0 churn."** `Microsoft.Extensions.VectorData` 1.0 GA shipped in mid-2025. By the time this provider ships, the interface is stable. This argument was already stale when written.
- **The killer: shipping *both* a custom interface *and* an adapter to MEAI.** That is precisely "neither standard nor minimal." Two surfaces to maintain, two sets of tests, two failure modes when a user's MEAI version drifts. If the team genuinely thinks MEAI is unstable, *don't* ship the adapter. If they think MEAI is stable enough to adapt to, *don't* ship the custom interface.

**Recommendation:** Pick one. Either (a) take a direct dependency on `Microsoft.Extensions.VectorData.IVectorStore<TKey, TRecord>` with a fixed `EmbeddingRecord` shape and accept the attribute mapping, or (b) ship the small HC interface and refuse to ship the adapter in v1, letting the community write it. Shipping both is the indecisive option.

---

## 2. Three packages — premature splitting

The proposal's three-package split (`.Embeddings`, `.Embeddings.OpenAI`, `.Embeddings.Sqlite`) is justified by transitive dep cost and AOT/trimming hygiene. Both arguments are weaker than they look:

- **OpenAI dep cost.** `Microsoft.Extensions.AI.OpenAI` is ~300KB managed. Splitting saves a transitive reference for the (rare) user who already wires Ollama via DI. That's a 1% audience getting a 300KB savings — not worth a separate package.
- **Sqlite dep cost.** Legitimate. `Microsoft.Data.Sqlite` + the `vec0` native binary (~5MB across RIDs) is real weight, and the AOT trim warnings are real. Splitting `.Sqlite` makes sense.
- **In-memory store in `.Embeddings` core.** Fine, this is the default for tests.

**Net verdict:** Approach B's split (two packages: core + Sqlite) is correct. Approach D's three-way split adds a package boundary for the OpenAI extension that does not pay for itself. Compare to Approach A's one-package design: that's wrong on the Sqlite axis but right on not over-fragmenting. D should be **two packages**, with `.UseOpenAI(...)` and `.UseAzureOpenAI(...)` shipped in the core package.

A subtler concern: the three-package layout makes the discoverability story for new users worse. They need to find and reference three NuGets, in the correct version-pinned set, with a builder chain that's only valid across all three. One missing reference = registration-time mystery. This compounds with §5.

---

## 3. Warmup blocks the executor — partial credit

**The claim is correct.** Verified against `FusionRequestExecutorManager.cs` line 159: `WarmupExecutorAsync` is awaited before the new executor is exposed; on hot reload (line 664), the *next* executor warms up before being swapped in, while the old one continues serving until the eviction timeout. Approach D got this right.

**What the proposal handles poorly is the failure semantic.** "If warmup throws, the executor never goes live → request fails fast" sounds reasonable until you walk the scenarios:

- **Cold boot, OpenAI 5-minute incident.** The proposal says "need a circuit-breaker / timeout on warmup" but does not specify the contract. If warmup times out, does the executor refuse to come online (entire GraphQL endpoint dead) or does it fall back? Approach A specifies this concretely with `FallbackToBM25OnFailure`. Approach D defers the question.
- **Hot reload, OpenAI down.** The old executor keeps serving via the eviction-timeout grace, but the *new* executor never comes online. After grace, the gateway is dead. This is arguably worse than cold-boot failure because the user thought they had a working system.
- **Kubernetes startup probes.** A 30s warmup timeout combined with a 60s OpenAI hiccup means crashlooping pods. Documented behavior matters here; "bubble up" is not a design.

**Required fix:** add explicit `WarmupFailureMode = { Strict, FallbackToBm25, ServeEmpty }` to `EmbeddingSearchOptions`. Approach A and B both handle this; D's silence is a regression.

---

## 4. Per-bucket virtual tables — naming hazards

The proposal switches mid-§3.1 from a sidecar-join design to per-bucket virtual tables named `embeddings__text_embedding_3_small__512`, and admits this isn't fully thought through.

Problems:

- **Arbitrary model strings.** `text-embedding-3-small` is safe. `Azure:my-deployment-name@eastus2.openai.azure.com` is not. Ollama users can register custom model tags with colons, slashes, even dots. The proposal does not specify a sanitization scheme. SQL injection isn't the risk (these are not user-supplied at runtime), but identifier validity is — SQLite identifiers can contain almost anything if quoted, but `CREATE VIRTUAL TABLE "..." USING vec0(...)` with weird characters in the quoted name then has to be referenced consistently everywhere. The proposal says nothing.
- **A/B testing two models simultaneously.** Two `IEmbeddingGenerator` registrations? The proposal's DI surface assumes one generator. Two stores, two warmup tasks, two providers? Not addressed. This is a real scenario (Approach D's own §11 says "A/B test"). The "two virtual tables coexisting" claim works at the SQL layer; at the .NET layer, the orchestrator only has one generator and one store.
- **Bucket proliferation.** "1-2 buckets in practice" is optimistic. Migration from `dimensions=1536` → `512` while keeping rollback capability needs two buckets. Add Ollama dev + OpenAI prod = four. Add an A/B test = six. Each bucket is a virtual table that survives across deploys. Cleanup is documented vaguely as "delete rows where schema_version not in the most-recent N versions" but versions ≠ buckets.

**Required fix:** specify identifier hashing (e.g., `embeddings_<xxhash64-of-model>_<dims>`), specify bucket TTL/cleanup separately from version TTL, and either commit to single-generator-single-store-per-process or design for multiple.

---

## 5. Builder API ergonomics — when does the missing slot blow up?

`.AddEmbeddingSearch().UseOpenAI(...).UseSqliteStore(...)` is chainable. What if the user forgets `.UseSqliteStore()`?

The proposal says "validate *both* slots filled at `BuildServiceProvider` time." This is hand-waving. There is no general DI hook that runs at `BuildServiceProvider()` time and inspects the container. You can:

1. **Eagerly resolve at first DI lookup.** The provider's constructor demands `IVectorStore`; missing registration = `InvalidOperationException` on first request resolution. That is *not* `BuildServiceProvider` time — it's first-use time, which can be minutes into the process lifetime.
2. **Use `IValidateOptions<T>` / startup filter.** Real mechanism, but the proposal doesn't reference it. Without one, the user gets a runtime DI error when warmup kicks off, which is hideous.
3. **Make the builder itself fail.** Have `.AddEmbeddingSearch()` return a builder that *must* call both slots before some terminator method (`.Build()`). This is the cleanest but the proposal's API doesn't show a terminator.

**Required fix:** specify the validation mechanism. The most pragmatic option is a `HostedService` registered by `.AddEmbeddingSearch()` that runs at startup, resolves the two services, throws if either is missing or is the default sentinel. Approach A sidesteps this by having a single registration call with full options.

Also unspecified: what does `.UseOpenAI()` called twice do? `.UseSqliteStore()` then `.UseInMemoryStore()`? Last-wins, first-wins, throws? Not stated.

---

## 6. Provider replacement collision — registration order matters

The proposal says "use `services.RemoveAll<ISchemaSearchProvider>()` then `AddSingleton`." This is **order-dependent and the proposal does not acknowledge it.**

Scout-provider confirms:
- Core registers BM25 in `SchemaBuilder.Setup.cs:608` via `TryAddSingleton`.
- Fusion registers in `FusionRequestExecutorManager.cs:411` via `TryAddSingleton`, *gated on `EnableSemanticIntrospection`*.

The execution order in Fusion is: user calls `.AddGraphQLGateway().AddEmbeddingSearch()` → user's `AddEmbeddingSearch` removes existing `ISchemaSearchProvider` (probably none yet) and adds the embedding provider → Fusion's internal `AddCoreServices` runs later during executor build and `TryAddSingleton`'s BM25, but since the slot is now filled, `TryAdd` is a no-op. **OK — embedding wins.**

But: in Core, `SchemaBuilder.Setup` registration also happens during executor build, after user configuration. Same outcome: TryAdd no-ops because slot is filled. Should be safe.

**But what if a user does `.AddEmbeddingSearch()` and then later calls something that internally does `services.AddSingleton<ISchemaSearchProvider>(...)` unconditionally?** Then the user's order matters: last registration wins via `AddSingleton`. The proposal's `RemoveAll + AddSingleton` is *not* idempotent — calling `.AddEmbeddingSearch()` twice removes the first registration and adds a new one, which is benign, but interleaving with other registrations is a hazard the proposal doesn't think through.

**Required fix:** specify `services.Replace(ServiceDescriptor.Singleton<ISchemaSearchProvider, EmbeddingSearchProvider>(...))`. `Replace` is the documented MS idiom for "I want this slot, regardless of what's there." `RemoveAll + Add` is not.

Also: the proposal doesn't say where the warmup task is registered. It must be `services.AddSingleton<IRequestExecutorWarmupTask, EmbeddingIndexWarmupTask>()` *and* it must not duplicate if `.AddEmbeddingSearch()` is called twice. Use `TryAddEnumerable` or guard.

---

## 7. Score normalization — Option B, inconsistent with BM25

The proposal picks raw cosine similarity (clipped to `[0,1]`), arguing cross-query comparability. The argument is sound *in isolation*. The problem is consistency:

- BM25 normalizes per-query: top result is always 1.0. The `SchemaSearchResult.Score` contract documented in `research.md` does not explicitly mandate "1.0 = top," but the BM25 tests assert it, and every example in `research.md` §5 shows score=1.0 for the top hit. Users have been trained that score=1.0 means "best for this query."
- Approach D's choice means a user swapping from BM25 to embeddings will see top scores like 0.78. Their dashboards, their `minScore` thresholds, their snapshot tests — all break.
- Approach C (Hybrid) explicitly preserves the BM25 normalization by normalizing the *fused* list. That's a more honest answer for "this should be a drop-in replacement."

**The deeper issue:** the proposal's `ScoreNormalization` option is mentioned in passing ("ScoreNormalization.TopRelative | ScoreNormalization.Cosine, default Cosine"). This is a behavior switch the proposal should *lead* with, not bury at the end of §7. And the default should probably be `TopRelative` for compatibility, with `Cosine` opt-in for users who want stable thresholds. The proposal has it backwards.

---

## 8. MEAI lock-in — handwave

§12 Risk 2 says "Pin to a minor version range." That's not a mitigation; that's a deferral.

The real exposure: `Microsoft.Extensions.AI.IEmbeddingGenerator<TInput, TEmbedding>` was renamed and reshaped between preview versions in 2024. The 1.0 surface (mid-2025) is stable, but the *generic shape* and the `Embedding<float>` type can still be impacted by minor revisions. If MEAI breaks shape in 11.0:

- Every user who has `.UseEmbeddingGenerator(sp => sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>())` gets a compile break.
- HC has to ship a major version bump.
- The `.Embeddings.OpenAI` package's `.UseOpenAI()` wrapper has to be re-released.

Approach A's mitigation (depend directly on the OpenAI SDK) trades MEAI-shape risk for OpenAI-SDK-shape risk. That's not necessarily a win, but it removes one indirection. Approach D should at minimum:

1. Re-export a typed alias `HotChocolate.Search.Embeddings.IEmbeddingGenerator` that today is a `using` for the MEAI type, so a future shim is possible.
2. Document the version pin policy in the package README, not the design doc.

Neither is mentioned.

---

## 9. "Two genuinely orthogonal moving parts" — leaks in practice

The orthogonality claim is **mostly correct for the chosen defaults** (OpenAI + SQLite + in-memory) and **leaks for the interesting cases the proposal uses to justify the design**:

- **Qdrant (the MEAI adapter motivation).** Qdrant stores embeddings keyed by collection-name and uses its own quantization (int8, binary). The MEAI adapter has to translate `(version, model, dims)` to Qdrant collection names. If two providers want to share Qdrant infrastructure, the naming convention has to be specified — by HC, not by Qdrant. The orthogonality is leaking: the store needs to understand the version key the orchestrator generates.
- **Embedded-store generators.** Some providers (Cohere reranker, Voyage embedding-with-quantization) tie the embedding API to specific store characteristics. The proposal can't compose these.
- **Batching.** `IEmbeddingGenerator.GenerateAsync` accepts a batch. `IVectorStore.UpsertAsync` accepts a batch. The orchestrator must choose batch size. The optimal value depends on *both* — generator's request-token cap (OpenAI: 8191/input, 300K/batch) and store's transaction size (SQLite: typically 1000 rows/tx works fine, but BLOB sizes can OOM). The proposal hardcodes 64 in §5.3 with no rationale. The "axes" aren't independent.

**Net assessment:** the decomposition is *correct as a refactoring* of "embed then store" but the proposal oversells it. It is **less** orthogonal than "model+dims+text → vector" and "vector → top-K." The version/model/dims plumbing leaks through every method signature, which is the design smell.

---

## 10. Schema fingerprint `v1:` prefix — migration path missing

The proposal prefixes the hash with `"v1:"`. There is no v2 plan. Concrete questions the proposal does not answer:

- When the orchestrator computes a v2 fingerprint, does the store auto-evict v1 rows? Or do they sit on disk forever?
- Is the prefix included in the store's primary key? If so, queries from a v1 orchestrator against a v2-populated store get zero hits, which silently triggers re-embedding. Wasted OpenAI calls.
- The §3.4 cleanup is "delete rows where schema_version not in most-recent N versions." That deletes *old schema versions* of the same fingerprint scheme, not old fingerprint schemes. A v1→v2 transition leaks N v1 entries forever.
- The fingerprint scheme version is conceptually different from the SDL-content hash. Mixing them in the same string field is a smell.

**Required fix:** split `fingerprint_scheme_version` and `content_hash` into separate columns. Cleanup policy must specify scheme version eviction.

---

## 11. Things missing — substantive gaps

### 11.1 Cursor design under hot reload

The proposal §12.3 admits: "user receives cursor, schema reloads, vectors change, user paginates with the stale cursor. Accept it."

"Accept it" means *what*?

- Approach A explicitly designs a hash-keyed cursor (`fingerprint + queryHash + offset`) so stale cursors throw `InvalidSearchCursorException` cleanly.
- Approach C inherits BM25's behavior and documents the limitation.
- Approach D says "Base64(int32 offset) inherited from BM25" and stops there. So a stale cursor will: decode to offset=N, return whatever K-th rows are now at offset N in the new ranking, which may be wildly different. The client sees "page 2 of my search" but the contents are unrelated to page 1. **This is a worse experience than throwing.**

**Required:** either match Approach A's hash-keyed cursor design or explicitly document the "results are silently wrong after hot reload" behavior. The proposal can't pretend the issue doesn't exist.

### 11.2 Multi-tenant scenarios

A common HC pattern is one host process serving multiple schemas (e.g., per-tenant gateways, dynamic schema generation). The proposal assumes one `ISchemaDefinition` per process, one fingerprint, one provider singleton. None of this is true under multi-schema hosts.

- Per-schema services? Then there are N orchestrators, N warmup tasks, but only one `IVectorStore` registration. Does the store's `(version, model, dims)` key handle this cleanly? Yes, in theory, because the version differs per schema. But the SQLite connection is shared, the bucket table proliferates, and the in-memory store would mix vectors across schemas catastrophically.
- The proposal doesn't mention `IServiceProvider` scoping. The orchestrator is a singleton; if it captures `_version` as a field (§2.1 shows it does), that field is wrong for multi-schema.

**Required:** spec the multi-schema story or explicitly scope the design to "one schema per process" in v1.

### 11.3 Tests

The proposal §10 lists three test projects but **provides no scenarios.** Compare:

- Approach A lists 7 test files with named scenarios (FakeEmbeddingClient, HotReloadSwapTests, OpenAIEmbeddingCursorTests).
- Approach B specifies the `FakeEmbeddingGenerator` deterministic-hash trick and explicitly excludes network calls in CI.
- Approach C lists scenario-named tests (exact-match wins, intent queries, agreement queries, OpenAI-down fallback).
- Approach D lists three file names and nothing else.

A 600-line proposal that doesn't think about test conventions is signaling that test design is an afterthought. For a provider that has to coexist with BM25 in the same repo's snapshot test suite (`SemanticIntrospectionTests.cs` per scout-provider §6), with deterministic-result expectations, this is a real gap.

**Required:** specify the `FakeEmbeddingGenerator` strategy, the live-vs-CI test split, and how the embedding provider gets integrated into the existing `Core/test/Execution.Tests/SemanticIntrospectionTests.cs` shape.

---

## Summary table

| # | Issue | Severity | Required fix |
|---|---|---|---|
| 1 | `IVectorStore` + MEAI adapter both | High | Pick one |
| 2 | Three packages | Medium | Collapse to two |
| 3 | Warmup failure semantics | High | Add `WarmupFailureMode` option |
| 4 | Per-bucket table naming/cleanup | Medium | Hash identifiers, spec bucket TTL |
| 5 | Builder slot validation | High | Specify `IStartupValidator` mechanism |
| 6 | Provider replacement order | Medium | Use `services.Replace`, not RemoveAll+Add |
| 7 | Score normalization default | Medium | Default to `TopRelative` for compat |
| 8 | MEAI shape risk | Low | Document version pin policy |
| 9 | Orthogonality leakage | Low | Soften the claim in §11 |
| 10 | Fingerprint `v1:` migration | Medium | Split scheme version from content hash |
| 11a | Cursor under hot reload | High | Adopt hash-keyed cursor (Approach A) |
| 11b | Multi-tenant | Medium | Spec or scope-out |
| 11c | Test conventions | Medium | Add scenario-named test plan |

---

## Verdict

The two-axis decomposition is the **right shape** for this provider. The proposal correctly identifies that `IEmbeddingGenerator` and storage are separately swappable, correctly chooses MEAI for the generator side, correctly defaults to OpenAI + SQLite, and correctly identifies warmup as the integration point.

But the document reads like a strong sketch that has not been pressure-tested. It hand-waves on five critical mechanisms (slot validation, registration order, warmup failure, cursor invalidation, multi-schema), reinvents an interface to avoid a dependency it then introduces an adapter for, and over-fragments packaging.

**As an architectural direction: yes. As an implementation spec: not yet.** If you ship D as written, three of the issues above (cursor under hot reload, warmup failure, slot validation) will land as production bugs within the first month. The rest are migration / DX friction. Fix items 1, 3, 5, 7, 10, 11a before calling this done.

Approach D's natural competitor here is **Approach C (hybrid)**, not A or B. C accepts the same two-axis decomposition but adds RRF fusion to never regress below BM25 — which directly addresses the "schemas with no descriptions" risk D's §12.4 admits but doesn't mitigate. The strongest possible v1 is D's API surface + C's fusion behavior. Worth considering before final selection.
