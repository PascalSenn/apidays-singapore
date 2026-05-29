# Adversarial Review: `endpoint-approach-minimal.md`

**Reviewer stance:** I argued for vote aggregation (or, failing that, a two-stage design with a stage-2 seam). The minimal approach pushed back. This review is the rebuttal: where it's right, where it's wrong, and where I think it ships us into a corner.

**TL;DR verdict:** *Ship with required fixes.* The minimal approach is correct in its big-picture instinct (one embed, one search, fold to root, AST rewrite) and is the right v1 footprint. But §13 is not a footnote — it's a latent bug the author already half-found and half-papered over. Several "defended" defaults (0.55, K=40, N≤8, max+count) are asserted rather than reasoned. And the choice to copy `SchemaIndexer.cs` "wholesale" plus the `RootAnchors`-on-record denormalization makes the index harder to evolve than the author lets on.

---

## What it gets right

1. **Right split from the existing index.** §2 / §11 are correct that the existing `SchemaEmbeddingRecord` + `SchemaIndexer` carry edge chunks and a paginated `ISchemaSearchProvider` contract designed for a different retrieval problem (semantic introspection). Sharing the *embedder* and *vector store* but not the *records* is the right tradeoff. Both alternatives (mine included) agree on this.

2. **Forward BFS from Query root fields is correct.** §3's "one BFS per Query root field, walking forward through return-type and input-type edges" is the right shape for anchor computation. It is provably bounded, deterministic, and avoids the reverse-map cycle hazards that bit my own design (weighted-vote §3 "branchVisited" gymnastics).

3. **Live-schema closure walk.** §5's "type closure on the live schema" is genuinely good defensive engineering: anchors come from a frozen snapshot, but the SDL we emit is built from `executor.Schema` at request time. No drift window. Both alternatives should adopt this.

4. **The Console.WriteLine call-out (§4).** Catching the stray `Console.WriteLine` in existing `SchemaIndexer.cs:229` while justifying the copy is exactly the kind of detail a senior reviewer wants to see. (Side note: the existing bug should be fixed regardless — see §6 below.)

5. **AST rewrite over runtime SchemaBuilder.** §6 + §11 are correct: `ISchemaDefinition` is immutable and there is no first-class subset-projection API in HC 16. The scout report (`endpoint-scout-hc-schema.md` §5) confirms this. AST rewrite is the canonical path and ~100 lines is realistic.

6. **Endpoint wiring & DI shape.** §7 is correct: optional `SchemaSliceIndexProvider?`, fall back to full SDL on null/empty, return 503 only on `InvalidOperationException` (warmup). The `text/plain` choice is consistent with `MapGraphQLSchema()` precedent (scout `endpoint-scout-gateway-wiring.md` §6).

---

## Where it's wrong or insufficient

### 1. §13 is not a "gotcha to flag loudly" — it's a structural defect in the design

The author writes (§13):

> Existing `SemanticSchemaSearchProvider.UpsertChunksAsync` decides reuse on `TextHash` alone. For the slice provider, `RootAnchors` is on the record but **not in the embedded text**. So if anchors change but text doesn't, naive reuse skips upsert and snapshot anchors go stale.

This is correct, and the proposed fix ("compare BOTH `TextHash` AND `RootAnchors` for reuse") works for the upsert path. But the deeper problem is not addressed:

- **Anchors are a *function of the live schema graph*, not of the chunk's text.** Storing them on the *vector record* means that every time graph topology changes — even when chunk text is unaffected — you must either re-index *or* update the record's `RootAnchors` column. The §13 fix handles "rewarm catches the change", but it does so by re-walking *every* record on every fingerprint change to compare anchor strings. That's most of the cost of re-indexing without the embedding charge.
- **Fingerprint isn't sufficient mitigation.** §12 says "mitigated by fingerprint invalidation" — but fingerprint is over `schema.ToString()`. Any schema edit invalidates it. So in practice, "anchors changed but text didn't" is *exactly* the steady state when only adding a new root field that exposes more anchors. The §13 fix handles this *if you remember to update both columns in lockstep*. That's a sharp pencil.
- **The vote-aggregation and two-stage variants avoid this entirely**: neither stores anchors on the record. Anchors are computed at warmup into a `FrozenDictionary` and live with the snapshot, alongside `ReverseMap`. The vector store stays a pure semantic index.

**My recommendation:** Drop `RootAnchors` from the record. Keep `CoordinateToAnchoringRootFields` (already in §3's snapshot — line 67). The "O(1) lookup vs. dictionary lookup" benefit the author claims in §2 is illusory: both are O(1), and one of them isn't a footgun.

If you keep it, the §13 fix must be in the *implementation plan as a step*, not relegated to a "gotcha". And the document needs to commit to which value source wins when they disagree.

### 2. "max + count tiebreaker" is undermotivated

§5 says "trust cosine similarity, do not invent re-ranking math" and then invents a `(max, count)` lexicographic ordering. That *is* re-ranking math. It's just simple.

The problem isn't simplicity; it's that the rationale ("mean dilutes; sum biases to big subgraphs") is asserted without evidence and without worked examples. Compare to weighted-vote §5.4 which spells out a worked example: `q = "psi forecast"`, five hits, four root fields scored, threshold applied, three selected. The minimal doc has no worked example anywhere.

A few real failure modes for `(max, count)`:

- **Broad-anchor types.** `Area` is reachable from `Query.areaByName`, `Query.allAreas`, `Query.searchAreas`. One hit on `Area.psi` (score 0.91) votes `max=0.91, count=1` for *each* of those three roots → all tie. Tiebreaker on count helps zero. You then fall back to insertion order, which is `Dictionary` enumeration order, which is undefined. Result: nondeterministic top-N across processes.
- **Single deep hit vs. multiple shallow hits.** `(max=0.85, count=1)` beats `(max=0.84, count=4)`. That single 0.85 might be on a 5-hop-deep type whose closest root is `Query.somethingWeird`; the four 0.84 hits unanimously point at `Query.likelyAnswer`. Vote aggregation picks `likelyAnswer`. Max+count picks `somethingWeird`.
- **The 0.55*topScore threshold compounds.** After picking the wrong winner, threshold-relative-to-winner drops the right answers.

Vote aggregation isn't free, but ~80 lines of `decay + rootBoost + sum` is *not* "machinery hiding the diagnosis" (§11). It's standard IR.

**My recommendation:** Either (a) commit to `max + count` and stress it against a worked example from `psi-air-quality` or `weather` schemas in the demo, *with deterministic tie-break* (e.g. lexicographic on root-field name), or (b) adopt the weighted-vote formula. "Adversarial-but-fair" me would accept (a) for v1 if a test exists.

### 3. The defaults — 0.55, K=40, N≤8 — are pulled from a hat

§5 lists them; §12 only confesses the threshold:

- **K=40.** "40 gives enough redundancy for the count tiebreaker without too much noise" — citation needed. The two-stage doc uses K1=8 for the *filtered* root-only pass and K=25 for the rollup. Weighted-vote uses K=80. The fact that three approaches landed on three different K values, all unjustified, tells us this needs an empirical knob, not a constant.
- **N≤8.** Reasonable upper bound for an LLM context budget. Fine.
- **0.55 * topScore.** The author concedes (§12) it's magic. Good. But it's still hard-coded in §5 before being exposed as config. Move it to options *in the design*, not "as a follow-up".

**Defensible defaults need at least one of:** (a) measured against the actual demo schema, (b) sensitivity-tested (does the slice change between threshold=0.50 and 0.60?), or (c) sourced from prior work. None present.

**My recommendation:** Promote all three to `SemanticSchemaSearchOptions` (or a sibling `SchemaSliceOptions`) on day one. The two-stage doc gets this right in §7's options block.

### 4. The "type closure unbounded" corner

§12 weakness #2 ("Full type closure is sometimes huge. Accepted ('for now')") underplays the structural risk.

The user said "for v1 no field-level pruning inside chosen root return types". Fine. But the minimal record shape *makes adding pruning later expensive*:

- The record has `ParentTypeName` (§2 column). Good — that's the column needed for stage-2 `WHERE ParentTypeName = 'User'` per-type sweeps.
- But — and this is the gap — it's not marked `IsIndexed` anywhere in §2's table. Compare to two-stage doc §1 which has `[VectorStoreData(IsIndexed = true)] ParentTypeName`. Without index, you get a full collection scan on every per-type semantic prune, which scales as O(types × fields × K). On a 500-type schema that's a v2 performance cliff.
- `Kind` is also not marked indexed in the minimal doc.

So the *column* is there, but the *indexing* is missing. The minimal doc does enough to *enable* v2 in principle but not enough to *make v2 cheap*. That's the worst of both worlds — pays the column cost, doesn't get the filter pushdown.

**My recommendation:** If we keep `ParentTypeName` (we should — it's near-free), mark it `IsIndexed`. Same for `Kind` and `IsRootChild`. The two-stage doc's §1 is right on this.

### 5. Copy-paste of `SchemaIndexer.cs` is technical debt

§4 says "Chunker: copy `SchemaIndexer.cs`'s text templates wholesale, remove the EdgeChunk branch."

`SchemaIndexer.cs` is 593 lines. ~80% of it is shared text-formatting helpers (`AppendArguments`, `TruncateAtWordBoundary`, `NormalizeWhitespace`, `SynthesizeTypeOneLiner`, `BuildTypeChunk`, `BuildFieldChunk`, `BuildInputFieldChunk`). None of that is specific to edge chunks. Copying it produces two divergent maintenance points for chunk text templates — and the existing one has a known bug (`Console.WriteLine` at line 229) the author already noticed.

Either:
- **(a) Refactor:** extract a `SchemaChunkTextBuilder` with `BuildTypeChunk`, `BuildFieldChunk`, `BuildInputFieldChunk` as public statics. Slice indexer becomes ~80 lines (just the walk + ChildToParent emission). Existing indexer also slims down. The existing `Console.WriteLine` bug gets fixed once.
- **(b) Wholesale copy** as proposed. Locks both indexers to drift; the next person who improves the gloss heuristic in one place will not improve the other.

The doc treats (b) as obviously cheaper. It isn't, by senior-developer standards (CLAUDE.md "minimal impact", "no laziness, find root causes"). (a) is maybe 30 extra LOC and removes a duplication risk.

**My recommendation:** (a). Two-stage and weighted-vote docs are equally guilty here (both also propose copying); the critique applies to all three. The author of *this* doc should be the one to fix it because they noticed the underlying bug.

### 6. AST rewrite cost — §12 weakness #6 is half right

§12: "50–200ms on big schemas. Mitigation: cache parsed `DocumentNode` by fingerprint."

The "cache by fingerprint" is the right answer but should not be punted. The cache is:

```csharp
private DocumentNode? _cachedDoc;
private string? _cachedFingerprint;
```

Six lines of code. It's not premature. With cold cache the user pays 50–200ms *per request*, even on cache hits at the model layer. It's a measurable demo regression for one of the demo's selling points (sub-second LLM-context delivery).

**My recommendation:** Cache `DocumentNode` keyed by fingerprint in v1. The `SchemaSliceIndexProvider` already holds the snapshot; the parsed doc lives next to it.

### 7. Edge cases the doc doesn't address

The §5 query flow handwaves "fold-to-root using RootAnchors per hit (fallback: CoordinateToAnchoringRootFields)". What about:

- **Empty hits.** Covered (§6 "Empty match case" → full SDL + header). Good.
- **Single hit, no anchor.** A `q` matches an orphan input type or a scalar with no incoming Query path. `RootAnchors` is empty. `CoordinateToAnchoringRootFields` is empty. What happens? The doc doesn't say. The natural fallback is `FindPathsToRoot(coord, …)`, which the snapshot supports (§3 `ReverseMap` + `FindPathsToRoot`). Document that path.
- **Mutation/Subscription-only hits.** §6 "Drop entirely in v1" means a hit on `Mutation.subscribeToAlerts` produces zero anchors → empty match → full SDL. Probably surprising. Document the intent: in v1, only Query is sliceable; mutation-heavy queries get full SDL.
- **Schema with deep nesting (depth > 6 or so).** Forward BFS doesn't have a depth cap. Weighted-vote bounds at `MaxPathLength=6`. Minimal §3 says "Cap at 8" — but that's the *anchor list cap*, not BFS depth. On a cyclic schema like Fusion compositions with shared identity types, the BFS could traverse a lot of nodes per root field. Bound the BFS step count.
- **`q` with special characters.** No mention of URL decoding, whitespace normalization, or maximum length beyond the existing `MaxQueryLength` from `SemanticSchemaSearchOptions`. The endpoint reads `ctx.Request.Query["q"].ToString()` (§7) which gives you the URL-decoded value already, but `q=" "`-style payloads should be rejected, not embedded. `q` length should be enforced before the embedding call.

### 8. Fallback semantics: full SDL on empty match is a defensible default but should be observable

§6: "Empty match case — return the full SDL with HTTP 200 + header `X-Schema-Slice: full`. An LLM benefits more from 'here's everything' than from an error."

I agree with the choice. But:

- The two-stage doc's `X-Schema-Slice-Mode: full|sliced` header is finer-grained than `X-Schema-Slice: full`.
- Add `X-Schema-Slice-Roots: Query.areaByName,Query.psiReadings` (which §12 mentions as "mitigation for no JSON variant") so a client can see *why* the slice came out the way it did.
- Add `X-Schema-Slice-Reason: empty-match|no-anchors|warming|disabled|sliced` so the no-anchors case is distinguishable from the empty-hits case.

For demo purposes, a JSON `?explain=1` variant (cf. weighted-vote §9 weakness #8) is a small lift and would help debugging during the live demo.

### 9. Observability is entirely absent

The doc has nothing about:

- Metrics: hits per query, anchor fan-out, slice size in bytes, AST-rewrite duration, embedding latency.
- Tracing: an `ActivitySource` span around `SliceAsync` with tags for `hits`, `selected-roots`, `mode`.
- Logging: at minimum, a debug log of (q, selectedRoots, mode) per request.

For a demo endpoint this is forgivable but should be explicit ("v1 has no metrics; v2 adds OTel"). Right now it's a silent omission.

### 10. Minor: §10 service signatures are inconsistent

`internal sealed class SchemaSliceIndexProvider` is `internal`, but `SliceAsync` is `public` on an internal class. Either make the class public or both internal. The two-stage doc uses an `ISchemaSliceSearchProvider` interface which is cleaner for testing and DI.

---

## Comparison summary

| Concern | Minimal | Weighted-vote | Two-stage |
|---|---|---|---|
| `RootAnchors` on record (denormalization) | **Yes — bug-prone (§13)** | No | No |
| `ParentTypeName` indexed | Column exists, **not indexed** | Not present | Indexed |
| Aggregation strategy | `(max, count)` lex order | `sum(s × decay × rootBoost × pathRank)` | Filtered top-K root-only + rollup |
| Worked example | None | Yes (§5.4) | None |
| Per-field pruning later | Possible but cheap-only with re-indexing for filter pushdown | Plumbing not designed | First-class via `IPruningStrategy` |
| Config knobs surfaced | Hard-coded, "promote later" | All options in §7 | All options in §7 |
| AST cache | Mentioned as future | Mentioned as future | Mentioned as future |
| Observability | None | None | None |
| LOC estimate | ~600–800 | ~1100 | ~900–1100 |

The minimal approach is the *smallest* v1, which is its job. But "smallest" should mean "smallest correct", not "smallest if you also accept §13 + un-indexed columns + magic numbers".

---

## Verdict: ship with these required fixes

Adopt the minimal approach as the v1 skeleton. Required (not nice-to-have) before implementation starts:

1. **Drop `RootAnchors` from the record.** Keep `CoordinateToAnchoringRootFields` on the snapshot. Removes the §13 footgun entirely.
2. **Mark `ParentTypeName`, `Kind`, `IsRootChild` as `[VectorStoreData(IsIndexed = true)]`.** Costs nothing now, unblocks v2 without re-indexing.
3. **Promote `Threshold`, `K`, `MaxRootFields` into `SchemaSliceOptions` from day one.** No hardcoded `0.55` or `40` in source.
4. **Refactor shared chunk-text helpers out of `SchemaIndexer.cs`** instead of copying. Also fixes the existing `Console.WriteLine` debug leak (line 229) along the way.
5. **Cache parsed `DocumentNode` keyed by fingerprint.** Six lines, removes a per-request 50–200ms hit.
6. **Document edge-case behavior:** single-hit no-anchor, mutation-only hits, deep-nesting BFS bound, `q` length/encoding validation. Header taxonomy: `X-Schema-Slice-Mode`, `X-Schema-Slice-Roots`, `X-Schema-Slice-Reason`.
7. **Add one worked example** in §5 against the demo schema (`psi`, `air quality`, `area`). If `(max, count)` doesn't pick the obvious winner, switch to vote aggregation. This is a one-day experiment, not a design debate.
8. **Deterministic tie-break** (lex on root-field name) so two processes serving the same `q` return the same slice.

With those, ship. Without them — especially #1 and #7 — I'd hold for the weighted-vote design, because the failure mode of "wrong root picked because of nondeterministic dict order" is the kind of thing that bites mid-demo and makes the semantic story look broken when the index is fine.

---

**Reviewed sections:** §2 (record shape), §3 (snapshot/maps), §4 (warmup), §5 (query flow + aggregation + defaults), §6 (SDL emission, fallbacks), §7 (wiring), §10 (signatures), §12 (weaknesses), §13 (gotcha).

**Not reviewed in depth:** §8 (v1/v2 split — fine), §9 (file layout — fine), §11 (alternatives discussion — covered above).
