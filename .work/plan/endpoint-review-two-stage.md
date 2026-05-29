# Review: Two-Stage, Future-Ready Endpoint Approach

**Reviewer stance:** adversarial. I proposed the minimal approach and I believe the two-stage doc is plumbing-led: Stage 2 machinery is built before Stage 2 has been chosen, validated, or even spec'd. Where the design has merit I say so.

---

## 1. Where the doc is honest and useful

- **Index decoupling is right.** Both approaches agree: separate collection (`hc_schema_slice__{dims}`), reuse `IEmbeddingGenerator`, `VectorStore`, `SchemaFingerprinter`. Not contested.
- **AST rewrite is right.** Confirmed by `endpoint-scout-hc-schema.md`: `ISchemaDefinition` is immutable, no built-in filter API, `Utf8GraphQLParser` + `SyntaxRewriter` is the only sane path. Both approaches converge.
- **Atomic snapshot swap + fingerprint filter on every read** — copy of the existing pattern in `SemanticSchemaSearchProvider`. Correct and uncontroversial.
- **Fallback table (section 8)** is genuinely thorough — `X-Schema-Slice-Mode` header, OpenAI absent → full SDL, snapshot warming → full SDL, embedding fail → never 5xx. The minimal approach skipped some of these. **The two-stage doc wins on operational thinking.**
- **The "for now" acknowledgement.** Yes — the user did preview Stage 2. They are not wrong to plan for it. The question is whether *plumbing it dead* is cheaper than *adding it live later*.

That's the fair part. Now the adversarial part.

---

## 2. YAGNI: does Stage 2 plumbing-but-disabled save future work?

The doc justifies Stage 2 plumbing on four grounds (section 0). Examined one at a time:

1. **"Re-indexing — `ParentTypeName` later means a full re-embed."**
   Sort of. The record's *embedding* doesn't depend on `ParentTypeName` (that field is not in `Text`). Adding a column later requires recreating the collection, but `TextHash` reuse means embeddings are retrieved from the old store, not regenerated against OpenAI. The "expensive re-embed" framing overstates it. Cost of adding the column later: one warmup cycle that re-emits records reusing cached text. Not free, not catastrophic.

2. **"Filter pushdown vs post-filter."**
   This is the *only* genuinely valid argument — and it dies in section 3 below because the only configured store is `InMemoryVectorStore`, which does not benefit from indexed-column filter pushdown the way a SQL/vector DB does.

3. **"User's 'for now' is load-bearing."**
   Load-bearing for the *roadmap*, not for the *v1 contract*. "For now we just choose root fields" is a one-line behavioral spec. It does not require `IPruningStrategy`, keyed services, env var, or `Stage1Result.QueryVector` reuse. The minimal approach can grow into Stage 2 in ~150 LOC when Stage 2 is actually designed.

4. **"Testability via env var/query param."**
   You can A/B test by deploying the next commit. Or by feature-flagging the live thing. You don't need to bake A/B-ability into v1's DI graph.

**Verdict on YAGNI:** the only Stage-2-prep that earns its place in v1 is `ParentTypeName` as a record column. Everything else (`IPruningStrategy`, `NoPruning`, keyed services, dual toggle, `Stage1Result.QueryVector`, `PruneDecision.PerTypeKeptFields`, recursive `PruneTypeAsync`, `TypeIdentityFields`) is gold-plating. ~200–300 LOC, four new types, two new interfaces, all shipping disabled.

---

## 3. The `IPruningStrategy` + `NoPruning` + keyed services + toggle

Count the abstractions for a feature that's off by default:

1. `IPruningStrategy` interface
2. `NoPruning` implementation
3. `SemanticPruning` implementation
4. `PruneDecision` record (with optional `PerTypeKeptFields`)
5. `Stage1Result` carrying query vector for Stage 2 reuse
6. `StrategyKey.NoPruning` / `StrategyKey.Semantic` keyed-service keys
7. The endpoint's strategy-selection branch
8. The env-var + query-param toggle pair

**Eight abstractions to ship NoPruning, which is one line: "return all fields."** In the minimal approach, "return all fields" is the absence of code.

The strongest defense in the doc is "none costs more than 20 lines." That's true per file. It's false in aggregate: every one of those eight is a thing a reader of the v1 code has to load into their head to follow what happens. v1 has no Stage 2. The code should not pretend otherwise.

---

## 4. `IsRootChild` filter pushdown — phantom optimization?

The doc's Stage 1 hot path is:

```csharp
where: r => r.IsRootChild && r.Kind == "Field" && r.Fingerprint == snap.Fingerprint
```

claimed as the *whole point* of Stage 1 (section 4). For this to be a win over post-filtering, the vector store must push predicates down into the ANN search. Let's see what the repo uses:

- `Program.cs` registers `new InMemoryVectorStore()` (confirmed in scout, line 30).
- `Microsoft.Extensions.VectorData.InMemoryVectorStore` evaluates filter expressions as a post-filter on the in-process collection. There is no pushdown — there is no index to push into. The "indexed" attribute is a hint that other providers (Azure AI Search, Qdrant, etc.) honor.

So in the only configured deployment, `IsRootChild` and `ParentTypeName` are **post-filter predicates over the in-memory list, identical to what the minimal approach would do client-side.** No latency win. The doc's section 4 ("filter-pushed-down") is aspirational, not actual.

This isn't fatal — it's free correctness — but it should not be sold as a Stage 1 hot-path optimization. It is bookkeeping.

Honest weakness #7 in the doc gestures at this ("filter expression support varies by provider"). The doc should lead with that, not bury it.

---

## 5. `ParentTypeName` as indexed column — needed in v1?

This is the strongest piece of Stage-2-prep, and I'll grant it qualified merit.

- **Minimal approach** uses `FrozenDictionary<string, string> CoordinateToParentType` — in-memory, O(1), no I/O.
- **Two-stage** uses `ParentTypeName` as a record column so Stage 2's per-type sweep can issue `SearchAsync(vec, where: r => r.ParentTypeName == typeName)`.

For *Stage 1*, the parent map suffices and is faster (RAM vs. vector store roundtrip).
For *Stage 2*, you do need the column — because Stage 2's primitive is *"vector-search within fields of type X"*, which the parent map alone cannot do.

**But:** Stage 2 isn't in v1. Adding the column later requires a collection recreate, which is one warmup cycle. The minimal approach pays that cost iff Stage 2 ever ships. The two-stage approach pays a small storage cost now to avoid that cost later — only worth it if Stage 2 ships with probability close to 1.

Reasonable bet, low cost. I'd keep this one column even in the minimal approach. **Conceded.**

---

## 6. `TypeIdentityFields` from `@key`/`@id` — does this exist?

The doc claims:

> `TypeIdentityFields` scans `@key` / `@id` directives (Fusion preserves these). Empty if none.

I checked the actual composed gateway schema at `src/Gateway/schema.graphqls`. **There are no `@key` or `@id` directives in the composed output.** The only directives present are `@specifiedBy` (scalar URLs).

Fusion's composition model uses `@lookup` and source-schema metadata that **does not surface as `@key`/`@id` in the composed/client-facing SDL** — those are Apollo Federation directives, not Fusion's. HotChocolate Fusion's identity is expressed through `@lookup` and source-schema config, but those are consumed by the gateway internals; the composed `ISchemaDefinition.Directives` does not republish them.

So `GetIdentityFields(typeName)` will return empty for every type in this repo. The whole "force-keep identity fields in Stage 2" mechanism is **inert against this codebase**. The doc's own weakness #6 admits "some schemas use `code` etc. without directives" but understates: in *this* codebase, *no* schemas use those directives. The mitigation (`AlwaysKeepFields` config) is the actual feature; `TypeIdentityFields` is decorative.

This is a factual error to fix or delete.

---

## 7. Is the primary Stage 1 sweep adding anything?

Section 4 defines Stage 1 as:

- Primary (K1=8): `where IsRootChild && Kind == "Field"` — only direct `Query.*` fields.
- Fallback rollup: if primary is sparse or low confidence, search all non-Type chunks (K=25), fold paths-to-root through `ReverseMap`.

Consider the user's actual demo query domain (Singapore data): "find dengue cases", "air quality near Marina Bay", "school enrolment by district". In a typical Fusion-composed schema, the strongest semantic match for "dengue cases" is going to be a deep field like `Cluster.cases` or `HealthDistrict.dengueIncidence`, **not** a `Query.dengueCases` root field (assuming the subgraphs expose `areaByName`, `clusters`, etc., rather than purpose-named root fields).

In that case:
- Primary sweep returns mediocre root-field matches.
- The "low-confidence" check (`primary[0].Score < MinConfidence`) triggers fallback.
- Fallback rollup runs — which is **exactly what the minimal approach does as its primary mechanism**.

So when the primary sweep is strong, the rollup is unnecessary (minimal would still work fine — root-field chunks dominate the top-K naturally). When the primary sweep is weak, the rollup takes over and Stage 1 *is* the minimal approach. **The primary sweep adds value only in the narrow case where it's right and the deep-field signal would have been misleading. The doc does not justify that the case is common, or that the rollup-only approach would be wrong on common queries.**

This is the most pointed critique: Stage 1's "primary then fallback" structure assumes a query distribution that wasn't measured. The minimal approach's "search everything, fold up, vote" is more robust to unknown query distributions.

---

## 8. Stage 2 cost ceiling — is the design ready to ship?

Doc's weakness #5: *"Stage 2 recursion has no global budget. Add `MaxTotalPruneCalls` before turning Stage 2 on in prod."*

This is a one-line admission of an order-of-magnitude problem. Stage 2 runs `PruneTypeAsync` recursively. For a request whose Stage 1 picks 6 root fields, each returning a complex type with ~5 nested complex return types each, you're looking at potentially 30–50 vector searches *per request*. Each is a roundtrip to `InMemoryVectorStore` (cheap) — but every roundtrip also has its own filter post-evaluation over all records (linear scan in the in-memory case). And the embedding-generation work is reused (good), but the *retrieval* fanout is unbounded.

The doc says "fix before turning on in prod." Fine. But the design ships the *toggle* before the *budget*. That means a single `?prune=1` in a live URL bar pegs the gateway. A v1 that ships an under-specified Stage 2 in DI but locks the toggle behind a build flag would be honest. Shipping the toggle without the budget is a footgun.

---

## 9. The dual toggle: env var AND query param

```csharp
var pruneOn = ctx.Request.Query["prune"] == "1"
           || Environment.GetEnvironmentVariable("HC_SCHEMA_SLICE_PRUNE") == "1";
```

Two ways to flip the same flag. No precedent in the rest of this gateway (the OpenAI key is single-sourced from config; YARP routes use single-sourced config). The env var alone would mean "operator decision." The query param alone would mean "caller decision." Both means "anyone in the call chain can flip it" — and the precedence (`OR`) means an operator can't *disable* what a caller can enable. That's the wrong default if `prune` ever has cost or correctness risk.

Pick one. Probably the env var (operator-controlled), since the cost is server-side. **Or just delete it for v1 — the strategy is `NoPruning` anyway.**

---

## 10. `SemanticSchemaSearchOptions` reuse is silently incomplete

`/src/SemanticSearch/SemanticSchemaSearchOptions.cs` exposes: `WarmupFailureMode`, `WarmupTimeout`, `MaxQueryLength`, `ScoreNormalization`, `BatchSize`, `MaxConcurrency`, `Dimensions`.

The two-stage Stage 2 design references `MinFieldScore`, `MaxPruneDepth`, `K2`, plus `K1`, `MinConfidence`, `MaxRootFields` for Stage 1. **None of those exist on the options class.** The doc reuses `SemanticSchemaSearchOptions` for Stage 1 hooks but is silent about where Stage 2's six new knobs live.

Options:
- Extend `SemanticSchemaSearchOptions` (cross-contaminates two providers).
- Add `SchemaSliceOptions` (cleaner — matches what the weighted-vote doc does explicitly).

The doc should pick. As written it implies free reuse and ducks the question.

---

## 11. The branching AST rewriter

```csharp
// SliceRewriter rules branch on `decision.PerTypeKeptFields == null`
```

A single rewriter that handles both v1 ("keep all fields of in-closure types") and v2 ("keep only fields named in `PerTypeKeptFields[typeName]`") sounds elegant. In practice it means:

- v1 test cases exercise only one branch.
- v2 test cases (when v2 ships) exercise the other branch.
- The shared code path has to special-case both — and the v2 code is **untested in v1 CI** because no test calls it.

Either:
- Keep two rewriters and pick by strategy. Each tested in isolation. v1 ships one. v2 ships the other.
- Or write the v2 branch under `#if FALSE` until v2 exists. (Don't actually do this.)

The "one rewriter, branches inside" choice maximizes complexity per shipped feature.

---

## 12. Net assessment

Strengths over minimal:
- Better fallback discipline (`X-Schema-Slice-Mode` header, full table of degradation paths).
- `ParentTypeName` column is a defensible v1 inclusion for future Stage 2.
- Filter-by-Fingerprint as the universal predicate is correctly identified.

Real weaknesses:
- Stage 2 plumbing is gold-plated: ~8 new abstractions for a disabled feature, with at least three (`TypeIdentityFields`, dual toggle, `IsRootChild` "pushdown") not earning their place even in the future-ready framing.
- Identity-field heuristic does nothing on the actual repo's composed schema (no `@key`/`@id` directives in `src/Gateway/schema.graphqls`).
- Stage 2's cost ceiling is one line in section 10 of the weaknesses; the design ships the toggle before the budget.
- Stage 2 options aren't on the options class. Doc is silent.
- Primary Stage 1 sweep is a bet on a query distribution that wasn't measured; when it loses, it falls back to (essentially) the minimal approach anyway.

---

## Verdict

**Ship-with-fixes, but only after stripping Stage 2 plumbing.**

Concretely, ship:
- New collection `hc_schema_slice__{dims}` with separate warmup.
- Record fields: `Id`, `Fingerprint`, `Kind`, `Coordinate`, `ParentTypeName` (keep — defensible Stage-2 prep), `Text`, `TextHash`, `Embedding`. **Drop** `IsRootChild` until a real pushdown-capable store is configured.
- In-memory parent map + `ReverseMap` + `FindPathsToRoot` (mirrors existing snapshot).
- Single-shot vector search → fold-up via parent map → root-field selection → closure → AST rewrite. **This is the minimal approach.**
- Operational discipline from the two-stage doc: `X-Schema-Slice-Mode`, the fallback table in section 8, the 503 during warmup window.
- **Do not ship:** `IPruningStrategy`, `NoPruning`, `SemanticPruning`, `PruneDecision`, `Stage1Result.QueryVector`, keyed services, dual toggle, `TypeIdentityFields`, recursive `PruneTypeAsync`, branching rewriter.

When Stage 2 is actually designed (post-demo, with real query data), it adds: one extra options object, one new strategy class, one new rewriter, ~150 LOC. The two-stage doc's own claim — "adding it later touches one class" — is roughly right; the doc just front-loads work that doesn't need front-loading.

If forced to ship the two-stage doc as written, fix order before merge:
1. Delete `TypeIdentityFields` or replace with the `AlwaysKeepFields` config it admits is the real mechanism.
2. Pick one toggle (env var) or delete both.
3. Add Stage 2 options to `SemanticSchemaSearchOptions` or introduce `SchemaSliceOptions` and migrate.
4. Add `MaxTotalPruneCalls` budget before the `?prune=1` toggle becomes reachable.
5. Either remove `IsRootChild` or document that it's a no-op against `InMemoryVectorStore` and is there for future providers.
6. Split the rewriter into v1 and v2 rewriters; ship only v1.

After all that, you have the minimal approach in heavier clothes. The simpler path is to ship the minimal approach and revisit when Stage 2 has a use case.
