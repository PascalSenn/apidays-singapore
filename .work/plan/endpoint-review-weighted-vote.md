# Review: Weighted Vote Aggregation Approach

**Reviewer stance**: adversarial. I co-authored both `endpoint-approach-minimal.md` and `endpoint-approach-two-stage.md`, and I think the voting machinery in `endpoint-approach-weighted-vote.md` is over-engineering dressed up as principled scoring. This review tries to be fair — the approach has real strengths — but the conclusion is that it should not ship in v1 as written.

---

## 1. Strengths (the fair part)

Before the critique, the things this doc gets right:

- **Identifies a real signal loss.** The "pick shortest path, dedupe" strawman in §1 *would* lose information when multiple root fields reach the same leaf. Acknowledging that hits can vote for several roots is a genuine insight that minimal also exploits (via `RootAnchors`).
- **Cycle awareness is explicit.** Unlike minimal, which leans on `RootAnchors` being precomputed and bounded, this doc names `MaxPathLength=6` and per-branch visited sets up front. Cycles in `User.followers: [User]` are explicitly thought about.
- **Atomic snapshot swap, idempotent on fingerprint, separate collection name.** All matches the existing `SemanticSchemaSearchProvider` pattern (`src/SemanticSearch/SemanticSchemaSearchProvider.cs`). No surprise wiring.
- **Fallback table in §8 is thorough.** It covers warming, no-hits, embedding failure, and pledges never to 5xx. The minimal doc has the same fallbacks but less neatly tabulated.
- **AST rewrite via `SyntaxRewriter`** matches the HC scout report and is the only correct option given `ISchemaDefinition` immutability. No issue there.
- **The worked example's arithmetic is correct.** I verified it (see §8 below). The author did the math.

These are not throwaway compliments — they mean the doc is competent. The problem is not competence; it's scope.

---

## 2. Is the user actually asking for this?

The user said, verbatim:

> "We will start with deciding which query roots are relevant"

"Start with" is the load-bearing phrase. It signals **step one of a sequenced plan**, not "build a sophisticated multi-signal aggregator". The user has *also* said v1 does no per-field pruning. The shape of the ask is:

```
hits → roots → SDL closure
```

Three arrows. The weighted-vote doc replaces the middle arrow with:

```
hits → all-paths-precompute → per-(hit,path) scoring with 3 multiplicative knobs
     → vote table → adaptive threshold → top-N → min-1 → roots
```

That is a six-stage pipeline with eight tunables (§5.5) where the user described one step. **Verdict on §2: overshoot.** The minimal approach's "max + count tiebreaker, 0.55 × top, cap 8, min 1" maps onto the user's words almost line-for-line. Weighted vote does not.

---

## 3. The vote formula — are the constants justified?

The three tunables in `contribution = s × decay(d) × rootBoost(d) × pathRank(idx)`:

| Tunable | Default | Doc's justification | My read |
|---|---|---|---|
| `decay = 1/sqrt(depth)` | exponent 0.5 | "Polynomial > exponential" (§5.5) | True but vacuous — *why* 0.5 and not 0.4 or 0.6? No data. |
| `rootBoost = 1.15 if d==1` | 1.15 | "Modest" (§5.5) | A vibe, not a calibration. 1.0 (no boost) or 1.5 would produce different rankings. |
| `pathRank = 1/(1+0.08×idx)` | 0.08 | not justified | Where did 0.08 come from? Why not 0.1 or 0.05? It is a number that looks calibrated and isn't. |

The doc admits this in §9 ("Decay formula `1/sqrt(depth)` is hand-tuned" and "`AdaptiveDropRatio=0.45` empirical"), but "empirical" here is doing a lot of work — there is no benchmark, no eval set, no ablation. These are **plausible numbers presented as principled choices**.

The concrete risk: three multiplicative knobs interact. A depth-2 hit with two ranked paths gets `s × 0.707 × 1.0 × {1.0, 0.926}`. A depth-1 hit gets `s × 1.0 × 1.15 × 1.0`. So a depth-1 hit at similarity 0.50 outvotes a depth-2 hit at similarity 0.80 (0.575 vs 0.566). Is that what we want? **It depends entirely on what kind of question the user is asking** — and we have no data telling us.

Minimal's `max + count` makes a single, defensible choice: trust cosine, don't invent re-ranking math. Weighted vote invents re-ranking math without an eval loop to validate it.

---

## 4. All-paths-precompute at warmup

The §3 BFS-from-leaves construction is **the most expensive thing in the whole doc** and the doc handwaves the cost: "Singapore schema → <1 MB. 1000-type hostile schema → ~5 MB."

Two honest reactions:

1. **For v1, 5 MB doesn't matter.** A gateway process runs in hundreds-of-MB territory. Even 50 MB would be fine for a demo and easy to argue for in prod.
2. **Build time is the actual cost, not memory.** BFS-from-every-coordinate with `MaxPathsPerCoordinate=8` is up to 8 × |coordinates| path enqueues. For a 1000-type schema with ~5k fields that's ~40k path-records to materialize during warmup, on top of embedding generation. Minimal's `RootAnchors` is one forward BFS per Query root (typically <50 roots) — one or two orders of magnitude cheaper.

So the cost is real but bounded. The question is **what does the precompute buy us** that minimal's `RootAnchors`-on-record doesn't? Answer: the depth and the ordered list of paths per coordinate. Both are inputs only to the vote formula. **If the vote formula is unjustified, the precompute exists to feed something we shouldn't be doing.**

If you keep the vote formula, the precompute is fine. If you drop it, the precompute is dead code.

---

## 5. `MaxPathLength=6`, `MaxPathsPerCoordinate=8` — are these caps safe?

This is the cap I'm most worried about. Real GraphQL schemas with Relay-style pagination produce paths like:

```
Query.users → UserConnection.edges → UserEdge.node → User.posts
  → PostConnection.edges → PostEdge.node → Post.comments
  → CommentConnection.edges → CommentEdge.node → Comment.author → User.email
```

That's depth 10 before you even get into nested filters. `MaxPathLength=6` silently drops `Comment.author.email` from votes for `Query.users` entirely. The doc claims (§5.5) "comfortable headroom for typical depth ≤ 4." That assumption fails on any Relay-shaped federation graph, which is precisely what HC Fusion targets.

`MaxPathsPerCoordinate=8` is similar. In a graph with N entry points to the same `User`, only 8 of them get vote contributions for hits inside `User`. The other entry points silently drop out of the running, even if they're semantically the right answer.

There is no telemetry (the doc acknowledges this in §9) to detect when these caps fire. **A silent cap on a federation gateway is a bug factory.** Minimal sidesteps this by recording `RootAnchors` per coordinate at warmup (bounded by anchor count, not path length × paths).

Concrete trace: in a Relay schema, ask `q="user comment author email"`. Hits are deep inside `User → posts → comments → author`. Their paths to any Query root exceed length 6. **Result: zero votes, zero roots selected, full SDL returned.** That's not "graceful fallback" — it's the slicing endpoint silently failing on its most natural use case.

---

## 6. Cycle handling — trace `User.followers: [User]`

Let me actually walk this:

```
Schema:
  Query.user(id: ID): User
  type User { id, name, followers: [User] }

Reverse map (children → references):
  User -> [Query.user, User.followers]   // followers points back to User

BFS from coordinate User.name (so we want paths to root):
  start: typeName=User, accPath=[]
  visit reverse[User] = [Query.user, User.followers]
    a) reference=Query.user: branchVisited={User} doesn't contain "Query" → push
        accPath = [Query.user]
        Query is a root → emit path, depth=1. ✓
    b) reference=User.followers: branchVisited={User} contains "User"? 
       The doc says "branchVisited derived from path" — but the path so far is []. 
       At this point we have no path nodes yet.
```

Here's the ambiguity: **what exactly is in `branchVisitedTypes(accPath)`?** The doc's pseudocode says "accPath" is a list of `SchemaCoordinate` (`[incomingEdge, ...accPath]`). A `SchemaCoordinate` has a `Name` (the type name owning the field) and a `MemberName`. So `branchVisitedTypes` presumably means `{ c.Name for c in accPath }`.

At the moment we evaluate `User.followers` as the incoming edge, `accPath` is still `[]`, so `branchVisitedTypes = {}`. The cycle guard checks `incomingEdge.Name == "User"` against `{}` → does not match → we push.

Iteration 2: typeName=User, accPath=[User.followers]. branchVisited={User}.
Visit reverse[User] again:
  a) Query.user: branchVisited={User} doesn't contain "Query" → push → emit `[Query.user, User.followers]` at depth 2. ✓
  b) User.followers: incomingEdge.Name="User" IS in branchVisited={User} → skip. ✓

OK — so the cycle guard *does* fire eventually, on the second iteration, after one redundant traversal of the cycle. With cycles longer than length 2 (`A → B → A → B`), the same pattern holds: you emit one "extra" path for each cycle traversal before the guard catches you. With `MaxPathLength=6`, the worst case is bounded: at most 6 paths emitted from a single cycle traversal before the length cap fires.

**Verdict on cycle safety: technically safe but not elegant.** It works, but it relies on `MaxPathLength` as the real backstop, with `branchVisited` only catching cycles after one redundant lap. The doc presents this as a clean cycle guard; it's actually a "soft cap + hard cap" combo, with the hard cap being the one that always saves you. Worth being honest about.

A cleaner design: `visited` is a set on the BFS *frontier*, not on the path — visit each `(typeName, depth)` once, period. That's what minimal does and what existing `SchemaIndexSnapshot.FindPathsToRoot` (lines 41-58 of `SchemaIndexSnapshot.cs`) already does.

---

## 7. Telemetry — agreed tie

The doc concedes (§9.8) "no explainability". Minimal has the same gap. Both should ship with at minimum:

- `X-Schema-Slice-Roots: Query.psiReadings, Query.areaByName`
- `X-Schema-Slice-Mode: full|sliced|warming|no-hits`

Neither doc currently mandates this. **Tie. Both need a small fix.** Not a differentiator.

---

## 8. Adaptive threshold — 0.45 vs 0.55

This is the cleanest "same thing, different number" comparison:

- Minimal: `score >= 0.55 × topScore`, min 1, cap 8.
- Weighted vote: `score >= 0.45 × topScore`, min 1, cap `TopN=8`.

The doc presents 0.45 as "empirically chosen" (§5.5). Minimal presents 0.55 as "magic" (§12.1) and exposes it as config. **Honesty difference, not engineering difference.** Both numbers are guesses. The 10-point gap is meaningless without a benchmark.

The deeper point: in weighted vote, the threshold is applied to *aggregated votes*, not to similarity scores. Aggregated votes are a sum of products of three knobs. So "0.45 of top vote" is in a units system that is itself a construct of the algorithm. In minimal, "0.55 of top similarity" is in cosine-similarity units, which are at least interpretable. **Minimal's number is more honest even though it's also magic.**

---

## 9. Worked example in §5.4 — math check

I verified the arithmetic in §5.4. The numbers check out:

- `Query.psiReadings`: `0.92×1.0×1.15 + 0.71×1.0×1.15 = 1.058 + 0.817 = 1.875` ✓
- `Query.areaByName`: `1.00×0.577 + 0.65×0.707 = 0.577 + 0.459 = 1.036` (doc says 1.042, rounding) ✓
- `Query.allAreas`: same as areaByName × 0.926 (idx=1 PathRank) → `0.531 + 0.425 = 0.956` (doc says 0.958, rounding) ✓
- `Query.forecastFor`: `0.78×0.707 = 0.551` (doc says 0.554, rounding) ✓
- Threshold: `0.45 × 1.875 = 0.844`. forecastFor 0.554 < 0.844 → dropped. ✓

**Math is correct.** But notice what the example *demonstrates*:

- The hit `Forecast.airQuality s=0.78` is dropped — even though its raw cosine is the third-highest in the input.
- The hit `Area.airQuality s=0.65` (sixth-highest) contributes to a *kept* root via aggregation.

Now run minimal's algorithm on the same hits:
- `psiReadings`: max = 0.92 (from `PsiReading` rolling up). Anchors: yes.
- `areaByName`: max = 1.00 (from `AirQuality.psi` rolling up). Anchors: yes.
- `allAreas`: max = 1.00 (same hit, different anchor). Anchors: yes.
- `forecastFor`: max = 0.78. Anchors: yes.
- Top = 1.00. Threshold = 0.55. Survivors: psiReadings (0.92), areaByName (1.00), allAreas (1.00), forecastFor (0.78). **All four kept.**

Minimal keeps `forecastFor`; weighted vote drops it. **Which is the right answer for `q="psi forecast"`?** Arguably forecastFor *should* be kept — the user's query literally contains the word "forecast". The weighted vote algorithm, by aggregating signal across deep paths, has *down-weighted the most lexically-relevant root field* in favor of broader-subtree roots. That is not a small concern. It is the algorithm doing the opposite of what the user asked.

**The worked example, when compared side-by-side, makes minimal look better, not weighted vote.**

---

## 10. Hot-reload + path-index rebuild

Per `SchemaIndexSnapshot.cs` and the existing `SemanticSearchWarmupTask` pattern, schema fingerprint changes trigger a full snapshot rebuild. Weighted vote adds the all-paths precompute to that rebuild. Cost:

- Embedding: dominated by OpenAI round-trips, ~unchanged.
- Path index: extra `O(coordinates × maxPaths × maxLength)` work, all CPU, all local.
- Memory: 1-5 MB extra per snapshot, with the previous snapshot held during the 30s grace window — so 2-10 MB transient.

For Fusion gateways that hot-reload on subgraph schema changes (which is the design point of HC Fusion), this rebuild happens on a hot path. **It's still acceptable** — single-digit seconds even on hostile schemas — but it's a strictly larger rebuild than minimal's. For v1 in a demo: fine. For a steady-state gateway with frequent subgraph updates: measurable.

---

## 11. The "always include 1" rule vs "all hits below threshold → full SDL"

This is a subtle inconsistency. From §5.3:

```csharp
if (votes.Count == 0) return Array.Empty<SchemaCoordinate>();
// ...
var selected = new List<SchemaCoordinate> { ordered[0].Key };  // always at least 1
```

From §8:

| Zero hits | Full SDL + `X-Slice-Status: no-hits`. |
| All hits below `MinHitScore` | Same as zero hits. |

So: `MinHitScore=0.25` filters at the **hit** level, before votes are computed. If even one hit survives `MinHitScore`, `votes.Count > 0`, and the "always include 1" rule fires → we slice. But that surviving hit might be a single 0.26-similarity weak match, producing one root field with a vote of ~0.3.

**Concrete edge case**: query is totally off-topic, one stray hit at 0.27 survives `MinHitScore`. Vote aggregator emits one root field. Endpoint returns a slice containing that root field's closure — possibly 90% of the schema if it's a broad root like `Query.search`. The user gets a *worse* response than full SDL: pretending we sliced when we shouldn't have.

The fix is easy: raise `MinHitScore`, or apply a *vote-level* floor as well. But the doc as written has this hole.

Minimal has the analogous risk with its 0.55 threshold; the difference is that minimal's "max per anchor" preserves the raw cosine, so a 0.27-max root field is easier to detect and gate.

---

## 12. Two indices double the embed cost

The doc concedes this (§9.7). Worth quantifying: existing `SchemaIndexer.cs` produces Type + Field + Edge chunks. Weighted vote keeps Type + Field, drops Edge. Edge chunks are typically ~30% of total per the scout report (`endpoint-scout-existing-index.md` §8.3). So the new index has ~0.7× the chunks of the existing one. Total embedding cost across both indices: ~1.7× existing. For OpenAI text-embedding-3-small on a Singapore-scale schema this is sub-dollar and seconds. Fine for v1. **Worth a future "shared chunk text, dual upsert" optimization but not now.**

Minimal and two-stage have the exact same cost. Tie.

---

## 13. Comparison summary

| Axis | Weighted vote | Minimal | Two-stage |
|---|---|---|---|
| LOC | ~1100 | ~700 | ~900 |
| Tunables | 8 (5 magic, 3 hard caps) | 3 (1 magic, 2 hard caps) | 4 |
| Warmup extra work | All-paths BFS per coordinate | Forward BFS per Query root | Same as minimal + `TypeClosure` |
| Cycle safety | "branch visited" + length cap | RootAnchors precomputed, bounded | Same as minimal |
| Algorithm matches user's words | No (six stages) | Yes (four stages) | Almost (adds a strategy seam) |
| Survives Relay-deep schemas | No (MaxPathLength=6 silently drops) | Yes (anchors don't care about depth) | Yes |
| Worked-example regression vs minimal | Drops a lexically-obvious root | Keeps it | Keeps it |
| Forward-compatible to per-field pruning | Orthogonal (would need refactor) | Possible (RootAnchors enables it) | **Designed for it** |

---

## 14. Verdict

**Pick another approach.**

Specifically: **ship minimal in v1. Hold weighted vote as a v2 experiment behind a flag if and only if we have an eval set.**

Reasoning:

1. **The user asked for "start with deciding which query roots are relevant".** Minimal does exactly that. Weighted vote does that plus five other things.
2. **Every tunable in the vote formula is unjustified.** The doc admits this; the demo deadline doesn't give us time to justify them; shipping unjustified knobs into a Fusion gateway is a maintenance bill we'll pay.
3. **The worked example, when compared head-to-head, makes minimal look more correct.** Weighted vote drops `Query.forecastFor` for `q="psi forecast"` — exactly the wrong call.
4. **`MaxPathLength=6` silently breaks on Relay-shaped federation graphs.** This is the target deployment for HC Fusion. The cap will fire silently and we won't know until a customer reports "schema slice returns full SDL for my deep query".
5. **Two-stage is the right v2 target, not weighted vote.** If we want a richer algorithm later, two-stage's per-type pruning gets us where weighted vote can't — actually narrowing the response inside chosen root return types — and does so via a clean `IPruningStrategy` seam that doesn't require touching the rest of the pipeline.

If forced to keep weighted vote in some form: **strip it down to "max similarity per root + sum of (count > 1 bonus)"**, drop the three magic constants, drop the precompute, fold the cycle safety into the existing `FindPathsToRoot`. At that point it's minimal with a tiebreaker. Which is fine. Which is also what minimal already has.

**Ship: minimal.**
**Defer: weighted vote until there's an eval loop.**
**Future v2: two-stage's `IPruningStrategy` seam.**
