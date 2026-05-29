# Final-Stage Plan Review: `/graphql/schema` Endpoint

**Reviewer:** senior engineer, constructive
**Plan:** `plan.md` (synthesis of minimal + two-stage + weighted-vote)
**Verdict:** **ready after specific fixes** — listed at the bottom.

---

## Summary

The synthesis is structurally sound. It correctly absorbs minimal's shape, kills the `RootAnchors`-on-record footgun, preserves the cheap forward-compat columns from two-stage, ducks weighted-vote's magic-constant tax, refactors instead of copy-pasting, and caches the parsed `DocumentNode`. The aggregation rules, edge-case table, and rewriter pass are concrete enough to implement against.

There are however **two factual API errors**, a couple of consistency gaps with the existing code, and one cross-review concern that the plan acknowledges thinly. None block the design; all are local code-level fixes the implementer needs before they start typing, otherwise §7 will not type-check.

---

## 1. API surface accuracy

| Type / method named in plan | Verdict | Evidence |
|---|---|---|
| `Utf8GraphQLParser.Parse(string)` → `DocumentNode` | ✅ exists | `endpoint-scout-hc-schema.md` §2 |
| `SyntaxRewriter` with `Rewrite{ObjectTypeDefinition,InterfaceTypeDefinition,…}` | ✅ exists, but the plan must declare its `using HotChocolate.Language.Visitors;` | scout §4 |
| `IRequestExecutor.Schema` (returns `ISchemaDefinition`) | ✅ exists, already used in `SemanticSearchWarmupTask.cs:24` |
| `VectorStoreCollection<string, T>` | ✅ exists; existing `SchemaIndexSnapshot.cs:11` uses this exact shape |
| `IRequestExecutorBuilder` (plan §7's `AddSemanticSchemaSlice` extension) | ❌ **WRONG TYPE** — see below |
| `IFusionGatewayBuilder` | not named in plan, but is the actual host type |

### 1a. The `IRequestExecutorBuilder` claim is a factual error

Plan §7 declares:

```csharp
public static IRequestExecutorBuilder AddSemanticSchemaSlice(
    this IRequestExecutorBuilder builder, ...)
```

The existing `AddSemanticSchemaSearch` is on `IFusionGatewayBuilder`, not `IRequestExecutorBuilder`. Verified in:

- `src/SemanticSearch/SemanticSchemaSearchExtensions.cs:13` → `this IFusionGatewayBuilder builder`
- `src/SemanticSearch.OpenAI/OpenAISemanticSearchExtensions.cs:12` → same
- `src/Gateway/Program.cs:27` → `builder.Services.AddGraphQLGateway().AddSemanticSchemaSearch(...)` where `AddGraphQLGateway()` returns `IFusionGatewayBuilder`

The §2 constraint table (item 5) silently lifts terminology from the scout but the plan's signature is inconsistent. **Fix: change the extension to `IFusionGatewayBuilder AddSemanticSchemaSlice(this IFusionGatewayBuilder ...)`** and route warmup via `builder.AddWarmupTask(sp => sp.GetRootServiceProvider().GetRequiredService<SchemaSliceWarmupTask>())` — copying the existing pattern in `SemanticSchemaSearchExtensions.cs:36-39`. If this isn't fixed, `Program.cs` won't compile.

### 1b. Two overloads exist — the OpenAI shim

The plan's §7 signature takes `string openAiKey`, but the *base* `AddSemanticSchemaSearch` extension takes `Func<IServiceProvider, IEmbeddingGenerator<…>>`. The string-keyed variant lives in `SemanticSearch.OpenAI/OpenAISemanticSearchExtensions.cs` and delegates. §9's "Modified" table calls this out (`src/SemanticSearch.OpenAI/...`) but the §7 code block doesn't show the layering. Minor — implementer needs to mirror two extensions, one in each assembly.

### 1c. `MapGraphQLSchema()` is mentioned in the scout but not the plan

The gateway-wiring scout §9 raises a real question: subgraphs use `app.MapGraphQLSchema()` for SDL serving. The plan never addresses whether the gateway should use `MapGraphQLSchema()` for the no-`q` branch instead of inlining `executor.Schema.ToString()`. For this PR the difference is cosmetic (the response would be identical), but the question deserved one sentence in §11. **Not a blocker.**

---

## 2. DI consistency with existing code

Three small drifts from the working pattern in `SemanticSchemaSearchExtensions.cs`:

1. The existing extension does `services.TryAddSingleton(embeddingFactory)` so two providers sharing the same embedder don't double-register. Plan §7 doesn't mention this. **Add `TryAddSingleton` semantics in the new extension** so calling both `AddSemanticSchemaSearch` and `AddSemanticSchemaSlice` doesn't blow up.
2. Existing pattern uses `ConfigureSchemaServices` to register `ISchemaSearchProvider` against the per-schema container (lines 41-48). Plan doesn't say which container `SchemaSliceProvider` lives in. **It must be a root-service singleton** (because the minimal-API handler resolves it from the app's root provider, not a per-request one). That's fine — it just needs to be `services.AddSingleton<SchemaSliceProvider>()` at root, not via `ConfigureSchemaServices`. Worth a one-liner in §7.
3. Warmup task registration: existing code registers via `builder.AddWarmupTask(x => x.GetRootServiceProvider().GetRequiredService<SemanticSearchWarmupTask>())`. Plan §9 lists the warmup task file but the registration callsite is implicit. Spell it out.

These are 5-line clarifications; none changes the design.

---

## 3. Lifecycle of the cached `DocumentNode`

Plan §4.3 and §5.1 specify:

```csharp
parsedDoc = new Lazy<DocumentNode>(() => Utf8GraphQLParser.Parse(schema.ToString()));
```

> "If `schema.ToString()` is called inside the Lazy initializer, what schema does it see?"

The closure captures the `schema` parameter passed into `EnsureIndexAsync`. Because `EnsureIndexAsync` is called from `WarmupAsync(IRequestExecutor executor, …)` with `executor.Schema`, and a new executor is built per hot-reload, **the captured `schema` is the same `ISchemaDefinition` instance the fingerprint was computed against.** When the snapshot is replaced 30 seconds later, the old snapshot still holds a closure over the old schema instance — that's fine, `ISchemaDefinition` is immutable in HC 16 (constraint #1).

**Verdict: correct, but document the invariant.** Add to §4.1: "the `Lazy<DocumentNode>` captures the `ISchemaDefinition` argument so the parsed AST always corresponds to the snapshot's fingerprint, even if a new executor is built before the Lazy is first observed."

One subtle concern: if the slice endpoint is hit *during* warmup with the snapshot already swapped but `Lazy<DocumentNode>` not yet realized, the very first request pays the 50–200ms parse. Plan §4.1 names this ("First request pays") but doesn't note that this happens on *every* hot reload, not just startup. For Fusion gateways with frequent subgraph reloads, that's user-visible latency periodically. **Acceptable for v1; worth mentioning in §12.**

---

## 4. Anchor BFS correctness

§4.3 says `CoordinateAnchors` and `TypeAnchors` are built by **forward BFS from each `Query.X`**, walking through return-type *and arg* types.

Walk through the semantic:

- Start at root coord `Query.foo`. Push `Query.foo` into `CoordinateAnchors["Query.foo"] = {Query.foo}`.
- Visit return type `R(foo)`. Push `TypeAnchors[R] += {Query.foo}` and for each field `R.x` push `CoordinateAnchors["R.x"] += {Query.foo}`.
- Visit arg input types `I(foo)`. Push `TypeAnchors[I] += {Query.foo}` and for each input field `I.k` push `CoordinateAnchors["I.k"] += {Query.foo}`.

This correctly produces "every coordinate whose closure includes `Query.X` is anchored on `Query.X`". The semantic is union-over-roots; a coord can have multiple anchors. ✅

**Edge case raised in the prompt: input types reachable only through args.** The plan's BFS step "walking forward through return-type *and arg* types" covers this. But the rewriter rule for `InputObjectTypeDefinitionNode` is "keep iff in `reachableTypes`" (§6), and `reachableTypes` is built by a separate **closure walk** at request time (§5.2 "Build closure" — seeded from "chosen root fields' return types + arg input types"). The two walks are *consistent* but *not the same walk*. Worth verifying in code review that both walks treat arg input closures identically; the bullet "input object field types" is present in both but in v1 a subtle mismatch (e.g. anchors walk doesn't recurse into nested input objects, but closure walk does) would manifest as "field hit on a deeply-nested input coord has no anchor". The plan should either explicitly share the walk implementation or assert the invariant.

**Recommendation:** factor the walk into a single `SchemaForwardWalk(seed, visitor)` helper called by both `BuildAnchors` and `BuildClosure`. Otherwise drift is inevitable.

---

## 5. The "no per-field pruning in v1" claim

User's constraint: "for now we will just choose which query fields should be included".

Plan §6 rewriter rule:
- `ObjectTypeDefinitionNode` named `queryTypeName` → filter `.Fields` to those in `queryFieldsToKeep`.
- Other `ObjectTypeDefinitionNode` → keep iff in `reachableTypes` (no field filtering).

So the rewriter prunes Query fields but **does not prune fields on non-Query object/interface/input types**. ✅ Honors the constraint.

One latent issue: `InterfaceTypeDefinitionNode` and `InputObjectTypeDefinitionNode` are similarly kept-or-dropped wholesale. That's consistent with the constraint, but if a non-Query type `User` is in closure and has a deprecated field `oldPasswordHash`, that field appears in the slice unfiltered. The user accepted "for now the closure may still be large" in §12.2. Honest, defensible.

---

## 6. Closure walk edge cases — interface fan-out

Prompt: "if `Query.foo` returns interface `Animal` and only `Dog` is used by other root fields, do we pull in `Cat`, `Bird`?"

Plan §5.2: *"interface implementations of any in-closure interface"* — so yes, pulling in `Animal` pulls all of `{Dog, Cat, Bird}`. The plan explicitly endorses this.

**Is that correct?** GraphQL requires that any interface in a schema have all its implementations defined for the schema to be valid (you can't omit `Cat` while keeping `Animal` if the original schema declared `Cat implements Animal`). So this isn't optional — it's a correctness requirement for the rewritten SDL to parse. ✅

But the plan undersells this: §12.2 says "Full type closure can be large" with `Query.areaByName: Area` as example. The interface fan-out can be a much sharper cliff than the field-walk: a single root field returning a `Node` interface (Relay-style) pulls **every implementation in the schema**. The plan should call out interface fan-out explicitly as a known v1 cost driver. **Minor — add one sentence to §12.2.**

There's no alternative for v1 that wouldn't break SDL validity, so the design is correct; just be honest about the size implication.

---

## 7. Snapshot collection lifetime

Plan §4.1: `Interlocked.Exchange` + `DisposeAfterGraceAsync(old, 30s)`. Mirrors existing `SemanticSchemaSearchProvider.cs:95-99`.

Existing `SchemaIndexSnapshot.Dispose()` is **empty** (`SchemaIndexSnapshot.cs:86`). So the grace-period dispose currently does nothing — it's a no-op safety net. The `VectorStoreCollection<string, T>` handle itself is just a reference into the shared `VectorStore` singleton; both snapshots share the same backing collection (same name), and records are differentiated by `Fingerprint`. **Reads on the old snapshot during the grace period still work** because:

1. The old snapshot's `Fingerprint` still matches records that *will be deleted as orphans* by the new warmup's "orphans → delete" pass. There's a race window here.
2. After orphans are deleted, the old snapshot's filtered search returns empty. The plan's edge-case table (§5.4: "Snapshot swap mid-request → Fingerprint filter naturally isolates: hits return empty, falls through to no-hits → full SDL") covers this.

**Verdict: correct, but the race is sharper than the existing search provider's because the slice provider also caches `Lazy<DocumentNode>` on the snapshot.** A request that started against the old snapshot, embedded `q`, did vector search, got 0 hits (because orphans were just deleted), then falls through to `Mode: "no-hits"` returns the full SDL... rendered from `snapshot.ParsedDocument.Value` — which is the OLD schema's AST. That's then printed and returned as if it were current. For a v1 demo, this is fine; the fingerprint-isolation behavior masks it. **Worth noting in §12** as an honest weakness: "the no-hits fallback returns SDL parsed from the snapshot at request entry, not the live schema; in a hot-reload window of ~50ms this can serve slightly-stale SDL."

If the implementer wants to be paranoid: the no-hits branch could fall back to `schema.ToString()` from the request's injected executor, bypassing the cached AST entirely. Three lines of code. Worth doing.

---

## 8. Concurrency / `volatile` pattern

Existing pattern (`SemanticSchemaSearchProvider.cs:22`): `private volatile SchemaIndexSnapshot? _snapshot;`

Plan §4 architecture box: `_snapshot : volatile SchemaSliceIndexSnapshot`

Match. ✅ The read path is intended to be lockless via volatile read; `Interlocked.Exchange` on write. The plan's diagrams and prose are consistent with the existing pattern. No issue.

One minor: the plan doesn't say whether `_snapshot` is `volatile SchemaSliceIndexSnapshot?` (nullable) — but it has to be, because the endpoint has to handle the warming case. §5.2's "Snapshot check: if `_snapshot` is null → return full SDL (Mode = "warming")" confirms this. Spell out the nullability in §4's box.

---

## 9. Cross-review issues not fully absorbed

Skimming the three review files, here's what made it in and what didn't.

**Absorbed (good):**
- Drop `RootAnchors` from record (minimal review §1) → ✅ §4.2 explicitly excludes it
- `ParentTypeName`, `Kind`, `IsRootChild` indexed (minimal §4) → ✅ §4.2 marks them `IsIndexed = true`
- Promote magic numbers to options (minimal §3) → ✅ §9 `SchemaSliceOptions.cs`
- Refactor `SchemaIndexer.cs` instead of copying (minimal §5) → ✅ §8
- Cache parsed `DocumentNode` (minimal §6) → ✅ §4.3 `Lazy<DocumentNode>`
- Edge-case enumeration (minimal §7) → ✅ §5.4 table
- Three-header observability (minimal §8) → ✅ §10
- Drop Stage-2 plumbing / `IPruningStrategy` (two-stage review verdict) → ✅ §3 table, §11
- Identity-fields heuristic inert (two-stage review §6) → ✅ §2 constraint #9 acknowledges this
- Drop `MaxPathLength=6` (weighted-vote review §5) → ✅ closure walk has no depth cap, only visited-set
- Worked-example showing weighted-vote drops the lex-obvious root (weighted-vote review §9) → ✅ §11 cites this

**Partially absorbed:**
- **Deterministic tie-break (minimal review §2).** Plan §5.3 does add the coordinate-string tertiary tiebreaker, *but* says nothing about whether `bestByCoordinate.Dictionary` iteration is deterministic across runs. Existing code (`SemanticSchemaSearchProvider.cs:271`) uses `Dictionary<string, float>` whose enumeration order is implementation-defined. The plan should mandate `OrderedDictionary` or an explicit sort after fold. The §5.2 pseudocode says "sort by (rootScore desc, rootHitCount desc, coordinate.ToString() asc)" so the *final* output is deterministic — good — but the intermediate aggregation is dictionary-order-sensitive only if there are ties. With the third-key tiebreaker, ties resolve. **Probably fine, but the implementer needs to actually apply that sort, not rely on insertion order.**
- **`MinHitScore` floor (weighted-vote review §11).** The plan adopts `MinRelativeScore = 0.55 × topScore` (relative). It does NOT have an absolute `MinHitScore` floor. So the edge case "totally off-topic query produces one stray hit at 0.27 → that becomes the top → slice contains one broad root" is *unaddressed*. The §5.4 row "Vector search returns 0 hits → full SDL, Mode: no-hits" doesn't help: vector search will always return *something* up to `k=40`. **Recommend: add `MinAbsoluteScore` (default 0.0, disabled) to `SchemaSliceOptions` and document the edge case in §12.**

**Not absorbed (worth flagging):**
- **Single-hit no-anchor path (minimal review §7).** Plan §5.2's fold says: `anchors = snapshot.CoordinateAnchors[h.Coordinate] ?? FindPathsToRoot(h.Coordinate).Select(p => p[0])`. The fallback to `FindPathsToRoot` is there, but the §4.3 maps table only lists `ReverseMap` as feeding `FindPathsToRoot`. Verify the snapshot actually carries `ReverseMap` (it's listed) and that `FindPathsToRoot` is reachable — yes, it's a method on the existing `SchemaIndexSnapshot`, but the *new* `SchemaSliceIndexSnapshot` needs its own copy. The plan does NOT explicitly say the new snapshot implements `FindPathsToRoot`. **Add to §4.3 / §9: the new snapshot exposes `FindPathsToRoot` with the same algorithm as the existing one.**
- **Single-source walk for anchors AND closure (my §4 above).** Not raised in any review but is the right factoring to prevent drift.

---

## 10. Smaller nits

- §4.2 record has `Embedding` declared as `ReadOnlyMemory<float>` with `[VectorStoreVector(1536)]`. The dimensions should come from `options.Dimensions`, not be hardcoded as the attribute argument. Existing code uses `VectorStoreCollectionDefinition` with `VectorStoreVectorProperty(... dims)` (see `SemanticSchemaSearchProvider.cs:43`) — the attribute and definition can both be set, but defining via collection definition is what the existing code does. Either be consistent or commit to one. The attribute as written hardcodes 1536; the plan elsewhere says "1536 (default), configurable". Pick one source of truth.
- §7 endpoint handler uses `ctx.Request.Query["q"].ToString()` — returns empty string when missing, not null. The `string.IsNullOrWhiteSpace` check handles this. ✅
- §7 `SchemaSliceProvider? slicer` nullable injection: this only works because `slicer` is registered as a `Singleton` and ASP.NET minimal APIs resolve from the root container, where `null` is delivered when unregistered. If the slice extension isn't called (no OpenAI key), there's nothing registered and `IServiceProvider.GetService<T>()` returns `null`. ✅
- §10 logs `q` only at Debug level — sensible default; PII risk on a public schema endpoint is low but non-zero.
- §13 phases are well-ordered. Phase 4 (warmup-half) being unit-testable in isolation before phase 5 (query-half) is the right cut.

---

## Verdict

**Ready after these specific fixes.** None of these requires re-synthesizing; all are local corrections.

### Must-fix before implementation starts

1. **§7: change `IRequestExecutorBuilder` to `IFusionGatewayBuilder`.** This is a factual error. The corresponding warmup registration uses `builder.AddWarmupTask(...)`, mirroring `SemanticSchemaSearchExtensions.cs:36-39`. Without this the gateway won't compile.
2. **§7: add `TryAddSingleton` semantics for the shared embedder/vector-store factories** so dual registration with `AddSemanticSchemaSearch` doesn't double-register.
3. **§4.3 / §9: the new snapshot must expose `FindPathsToRoot`** (the plan implies it via the fallback in §5.2 but doesn't list it on the snapshot's API surface).
4. **§5.2 fold step: explicitly sort the aggregation result** instead of relying on dictionary insertion order before the final tiebreaker pass.

### Should-fix before merge

5. **§4 / §6: factor the forward walk into one `SchemaForwardWalk` helper** used by both anchor BFS and closure walk. Otherwise the two walks drift and you get "field hit has anchor but its enclosing type isn't in closure" or vice-versa.
6. **§4.2: pick one source of truth for embedding dimensions** — either the attribute or the collection definition, not both.
7. **§5.4 / §12: document the orphan-delete race** in the no-hits fallback and either consciously accept the brief staleness or fall back to `schema.ToString()` from the live executor instead of the cached AST.
8. **§5.3 / `SchemaSliceOptions`: add an absolute `MinAbsoluteScore` floor** (default 0, disabled) to handle the "off-topic q → one stray weak hit → bad slice" failure mode.

### Nits

9. Mention `MapGraphQLSchema()` in §11 alternatives — the plan should explain why the custom `MapGet` was preferred over the built-in.
10. §12: add "interface fan-out can be a sharper closure cliff than field walk" as an honest weakness.
11. §4.1: document the `Lazy<DocumentNode>` schema-instance capture invariant.

With fixes 1–4 the plan is implementable as-is and the type-check will pass at the first `dotnet build`. Fixes 5–8 are quality bars I'd hold the PR to. Fixes 9–11 are documentation. There is no item that calls for re-synthesis.
