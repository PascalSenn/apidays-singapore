# Semantic GraphQL Schema Slicing — Algorithm Research

**Project:** `apidays-singapore` — new `/graphql/schema?q=...` endpoint that returns a *sliced SDL* relevant to a natural-language query.

**Goal of this document:** synthesize prior art across four bodies of literature plus a survey of the HotChocolate codebase into a concrete algorithm design for the path-exploration stage. Designed to be turned into `plan.md` afterwards.

**Source streams** (full per-stream findings in `.work/research/`):
1. `01-text2sql-schema-linking.md` — Text2SQL / schema-linking literature (RESDSQL, CodeS, CHESS, PURPLE, CRUSH4SQL, RSL-SQL, LinkAlign, …)
2. `02-graphrag-path-retrieval.md` — Graph-RAG and KG path retrieval (PathRAG, ToG, HippoRAG, G-Retriever, PropRAG, …)
3. `03-api-tool-discovery.md` — API/tool retrieval + iterative RAG (ToolLLM/DFSDT, AnyTool, RestGPT, IRCoT, Self-RAG, FLARE, Adaptive-RAG, CRAG)
4. `04-search-algorithms-heuristics.md` — search algorithms, heuristics, budgets, decomposition
5. `05-hotchocolate-codebase-context.md` — what HotChocolate gives us to build on

---

## 1. Executive summary

The literature has converged on a recipe for "given a natural-language query and a large schema/API/graph, retrieve the relevant subset". Across all four research streams, the same shape recurs:

```
NL query
   │
   ├─► (1) Decompose into aspects / sub-questions / hallucinated sketch
   │
   ├─► (2) Cheap, generous recall (embeddings + BM25 + classifier) over a multi-signal index
   │
   ├─► (3) Iterative, bounded expansion that combines semantic similarity with structural/graph signal
   │
   ├─► (4) Graph completion to make the answer set connected/valid
   │
   └─► (5) Final rerank/critic before emitting
```

The choices for our GraphQL-schema-slicing problem, condensed:

| Step | Choice | Why |
|---|---|---|
| Decompose | LLM extracts 2–6 aspects + CRUSH4SQL-style schema sketch | Closes the "first cosine match isn't the right entry point" gap; handles multi-root |
| Index | Multi-field embedding text per coordinate (name + parent + return + description + arg names + enum members) | CodeS/CHESS/MCP-discovery all converge here; pure-name embeddings under-recall |
| Seed | Forced root fields ∪ aspect-cosine top-k ∪ sketch-cosine top-k | ToG/StructGPT pattern; eliminates the entry-point problem for free |
| Expand | Best-first with lazy expansion, two-phase per hop (edges, then nodes), PathRAG-style decay + degree penalty | Drop A* (no admissible heuristic); drop MCTS (cost not justified) |
| Score | Hand-tuned `w_sem·cos − w_depth·d − w_fanout·log(1+|N|) + w_path·coherence + w_args·known − w_decay^depth` | Hand-tuned within 1–2% of learned; fan-out penalty *non-negotiable* |
| Coverage | Submodular facility-location over aspects, greedy 0.632 guarantee | Right objective; right stopping rule; gives per-aspect coverage map for free |
| Stop | Two-sided: `next < α·best` AND `marginal_gain < ε·|aspects|` + hop & token budgets | Beam Retrieval-style ratio + Nemhauser–Wolsey–Fisher marginal-gain |
| Complete | Steiner forest over the type graph to roots; always keep `id` / interface bridges | PURPLE/SchemaGraphSQL/G-Retriever — connectivity is mandatory for valid SDL |
| Slice | `SyntaxRewriter<T>` returning `null` for dropped definitions | Canonical seam in HotChocolate, already-planned in `plan.md` |
| (Optional) Rerank | Single cross-encoder pass on ≤50 final paths | +5–10 nDCG for ~150ms; never inside the expansion loop |
| (Optional) Adapt | Adaptive-RAG-style complexity classifier on the front door | Skim-mode for trivial queries |

The single most load-bearing ideas, ranked:

1. **Hybrid seeding from canonical roots + embedding hits.** Solves the `allTaxis`-vs-`regionByName` problem with zero algorithmic novelty.
2. **Submodular facility-location coverage over query aspects.** Unifies expansion ordering, diversity, and stopping in one mathematically clean framework with a proven approximation guarantee.
3. **PathRAG-style degree-penalized flow with decay.** The only thing that keeps `String`, `Node`, `User` and other hub types from dominating any random walk over a schema.
4. **CRUSH4SQL-style schema hallucination.** A single LLM call that converts user vocabulary into schema vocabulary; the cheapest single boost we can apply.
5. **Steiner-forest completion.** SDL requires connected types; this isn't optional, it's a constraint on the output.

Everything else is supporting machinery.

---

## 2. The four bodies of literature, distilled

### 2.1 Text2SQL schema linking (stream 01)

The most directly comparable problem: given an NL question and a database with hundreds of tables × thousands of columns, pick the relevant tables/columns/FKs. The recipe is now stable across 2023–2025 papers.

**Universal findings:**

- *Two-stage retrieval is universal.* Cheap recall (cross-encoder, embedding, BM25, LSH) → expensive judgment (LLM, learned ranker, graph completion). Nobody trusts a single cosine ranking.
- *Recall ≫ precision at the linking step.* RSL-SQL: 94% recall + 83% pruning. "Death of Schema Linking?" (Maamari et al. 2024) goes further: when the schema fits in context, *full* schema beats aggressive filtering. For us, schemas don't fit in context, so we still filter — but the lesson is unambiguous: missing an element is unrecoverable, including an extra one is not.
- *Multi-signal encoding.* CodeS / CHESS show that adding column descriptions and 1–2 sample values materially boosts retrieval. The GraphQL analogue: embed `name + parent type + return type + description + arg names + enum members`, not just `name`.
- *FK / graph completion is mandatory* for any multi-table answer. PURPLE uses a **Steiner tree** over the FK graph. CHESS unconditionally keeps PK/FK columns. SchemaGraphSQL does explicit pathfinding. The GraphQL analogue is a Steiner *forest* (because we can have multiple disconnected roots).
- *Bidirectional retrieval beats single-shot.* RSL-SQL's union of forward LLM linking ∪ backward SQL-parse extraction is the simplest version: cosine top-k → LLM drafts a candidate query → parse → union references. Maps to our problem with `SQL` → `GraphQL query AST`.

**The single most transferable trick: CRUSH4SQL schema hallucination.** Ask the LLM to imagine a minimal schema fragment that could answer `q` — table and column names it expects. Embed each *hallucinated* element separately. For each, retrieve top-k from the *real* schema's embedding index. Union. This is directly the fix for our worked example: when the user asks "weather and taxis in San Francisco", the literal top cosine match is `allTaxis`, but the LLM-imagined sketch will name `regionByName(name:)` *and* `Region.weather` *and* `Region.taxis` — three separate retrieval seeds, each hitting a different real element.

References: [CRUSH4SQL](https://arxiv.org/abs/2311.01173), [PURPLE](https://arxiv.org/abs/2403.20014), [RSL-SQL](https://arxiv.org/abs/2411.00073), [CHESS](https://arxiv.org/abs/2405.16755), [CodeS](https://arxiv.org/abs/2402.16347), [SchemaGraphSQL](https://arxiv.org/abs/2505.18363), [The Death of Schema Linking?](https://arxiv.org/abs/2408.07702).

### 2.2 Graph-RAG and KG path retrieval (stream 02)

The schema *is* a graph (types are nodes, fields with object/interface return are edges, with edge metadata for cardinality and required args), so graph-RAG techniques apply directly.

**The closest match is [PathRAG (Chen et al. 2025)](https://arxiv.org/abs/2502.14902)** — and it's worth understanding in detail because we're going to borrow its core idea wholesale:

- Embed query keywords + graph nodes with a shared model. Pick top-N=40 seeds (large because they intend to prune aggressively).
- For each pair `(v_start, v_end)` of seeds, run a **resource-propagation walk**: `v_start` gets resource 1; at each step resource at `v_i` propagates to each neighbour `v_j` as `(α · S(v_i)) / |N(v_i)|`, with **decay α = 0.7**. Propagation stops once `S(v_i)/|N(v_i)| < θ`.
- The `1/|N(v_i)|` term *implicitly penalises high-degree hub nodes*. The decay implicitly bounds depth without a hard cap.
- Each discovered path is scored as the *mean resource value* of its edges. Keep top-K=15 paths globally.

Why this matters for us: a schema graph has obvious hubs (`String`, `ID`, `Node`, `User`) that are reachable from almost everything. A naive random walk or even greedy best-first will drift into them. PathRAG's `1/|N|` divisor is the cheapest, most principled fix. The decay + threshold is a graph-native, adaptive depth bound — cleaner than ToG's hard `D_max=3`.

**ToG / [ToG-2](https://arxiv.org/abs/2407.10805) provides the loop structure.** Beam width 3, depth 3, two-phase per hop: (1) score outgoing relations/edges from the current beam, keep top-N, (2) score tail entities reached, keep top-N. Stop when an LLM step says "enough" or `D_max` reached. The defaults — N=3, D=3 — are remarkably robust across the GraphRAG literature.

**[PropRAG (2025)](https://arxiv.org/abs/2504.18070) shows we don't need an LLM in the loop.** Embedding-only beam over proposition paths matches LLM-guided beam search at 2–10× speed on multi-hop QA. For an interactive `/graphql/schema` endpoint, this is decisive.

**"First hit isn't the entry point" has three classes of solution** in the literature:

1. *Start from known entry points* (ToG, StructGPT, GraphReader). Best for us — `Query`, `Mutation`, `Subscription` are canonical.
2. *Seed broadly and connect* (PathRAG pair-connection, HippoRAG PPR, G-Retriever PCST).
3. *Walk backwards from the hit* (rare; PCR's reachability constraint).

**The natural fit for GraphQL is a hybrid of 1 and 2:** enumerate root-field entry points as forced seeds, *plus* embedding-matched seeds anywhere in the schema. Then run PathRAG-style path discovery between them — a leaf hit doesn't become the answer, it becomes a *target* whose path back to a root *is* the answer.

**Disconnected answer subgraphs** ("closest school AND closest car park") must be supported.
- PPR-based (HippoRAG) handles them naturally.
- PCST-based (G-Retriever) picks ONE component — *bad* for us.
- Beam-based and PathRAG (per seed-pair) handle them by construction.
- **Decision: avoid PCST as the primary connectivity algorithm; use Steiner *forest* (per-root tree, then union).**

**Personalised PageRank (HippoRAG)** is overkill for our scale — schema graphs are hundreds-to-low-thousands of nodes — but its **synonymy edges** (precompute embedding-similarity edges between elements that don't share names) are a cheap upgrade: `email` ↔ `emailAddress`, `createUser` ↔ `registerAccount`.

**[LightRAG (2024)](https://arxiv.org/abs/2410.05779)'s dual-key extraction** is another cheap win: split the query into *concrete identifiers* (match against names) and *abstract intents* (match against descriptions). For "send notification to user", `user`/`notification` hit type names; `send` hits mutation field names/descriptions.

**A* is essentially absent from this literature.** The closest analogues are PathRAG's flow propagation (which is best-first-ish) and PCST (global optimisation). PropRAG comes closest to a classical algorithmic graph search.

### 2.3 API/tool discovery + iterative RAG (stream 03)

Structurally identical to our problem: given a query and 10K+ APIs, retrieve the relevant subset. The literature's most-transferable patterns:

**[AnyTool (2024)](https://arxiv.org/abs/2402.04253)** uses a three-tier hierarchy: meta-agent (sees 49 categories) → category agents (see tools in their category) → tool agents (see APIs in their tool). Trains nothing — pure GPT-4 function calling. Five primitives per level: `get_tools_in_category`, `get_API_detail`, `add_API_into_API_pool`, `check_if_request_solvable`, `finish_search`. Average final candidate pool: 14.1 APIs out of 16K+. Self-reflection over 4–6 iterations gives +20% pass-rate.

The hierarchy maps directly to GraphQL: **namespace → type → field**. We can expose this loop to a coordinating LLM if we want — but the stream-04 finding ("no LLM in the inner loop") suggests doing it without the LLM in v1 and treating the AnyTool hierarchy as inspiration for a *staged* expansion rather than literal LLM-driven walking. The primitives are still valuable for a future "deep mode."

**[ToolLLM / DFSDT (2023)](https://arxiv.org/abs/2307.16789)** is the right shape for backtracking on failure. Tree of `(thought, action, observation)` triples, pre-order DFS, no value function (empirically the first generated child is usually best), explicit "Finish: Give Up" / "try a distinct sibling" mechanic. Used both at annotation time (to find any valid trajectory) and inference time. For us: when a slice fails a critic, don't restart — backtrack one step, mark the failed branch as tried, expand a sibling. The "encourage a distinct node" prompt trick (telling the LLM which siblings already failed) is cheap and effective.

**Index schema is richer than name+description.** ToolLLM indexes name + NL description + HTTP method + required params + optional params + request body + *executable code snippet* + *example response*. Semantic MCP Discovery (arXiv:2603.20313) embeds tools + parameters + return types *separately* and aggregates, hitting 97.1% Recall@K=3 / MRR 0.91 / sub-100ms on 121 tools. The GraphQL analogue: per-coordinate embedding text should include name + parent type + return type + description + argument names+descriptions + (for enums) member names + (optionally) an LLM-generated synthetic example query.

**Iterative RAG converges on the same trigger pattern.** [FLARE (token-level confidence)](https://arxiv.org/abs/2305.06983), [Self-RAG (learned `[Retrieve]` token)](https://arxiv.org/abs/2310.11511), [CRAG (retrieval evaluator)](https://arxiv.org/abs/2401.15884), [Adaptive-RAG (complexity classifier)](https://arxiv.org/abs/2403.14403) all share: *generate something, judge it, retrieve more if low-confidence; stop when confident or `Finish` token*.

**[Self-Ask](https://arxiv.org/abs/2210.03350) measured the "compositionality gap":** even when models can answer all sub-questions correctly, they fail to *compose*. Explicit decomposition closes the gap. This is the empirical justification for our up-front aspect decomposition.

**[Adaptive-RAG](https://arxiv.org/abs/2403.14403)** is the front-door optimisation we want: classify queries into {A: parametric/no-retrieval, B: 1-shot, C: multi-step iterative}. Train labels by trying each strategy on a held-out set and labelling by which worked. Massive cost savings on easy queries.

**[CRAG](https://arxiv.org/abs/2401.15884)** gives the cheapest critic shape: small evaluator scoring `(question, candidate-slice)` into {Correct, Incorrect, Ambiguous}. On Incorrect/Ambiguous, trigger one more expansion round with the evaluator's reasoning fed back. Cap at 3–4 iterations. Use *only* at the end of the pipeline, not inside the per-hop loop.

### 2.4 Search algorithms, heuristics, budgets (stream 04)

Stream 04 is opinionated and worth quoting directly: *"best-first search with lazy expansion, scored by a hand-tuned semantic+structural mix, organized into diverse beams per query aspect, stopped by a two-sided ratio + marginal-gain rule grounded in a monotone submodular facility-location coverage objective, and reranked once at the end with a cross-encoder."*

Key findings:

**A* is the wrong frame.** A*'s correctness requires an *admissible* heuristic — a lower-bound on remaining cost. Cosine similarity is not a metric ([Schubert 2021](https://arxiv.org/abs/2107.04071); cosine doesn't satisfy the triangle inequality), and even where it did, "distance to a satisfactory answer" isn't well-defined here. The honest framing is **best-first search with lazy expansion**: priority queue keyed on a heuristic `f(node)`; score children only when popped. Drop the A* label.

**MCTS isn't worth it at our scale.** MCTS earns its keep when each action's value depends on a long, costly-to-evaluate downstream outcome (a rollout). For schema slicing, the "outcome" is "the LLM produces a correct query" — which would require an LLM call per rollout. Beam + good heuristic gives 95% of the benefit at 5% of the latency. Reserve MCTS-style branching for an escalation path when beam disagrees significantly.

**The diversity story has three layers.** [MMR](https://aclanthology.org/X98-1025.pdf) (myopic, greedy, λ ∈ [0.5, 0.7]) is the cheap baseline. [Diverse Beam Search](https://arxiv.org/abs/1610.02424) splits the beam into G groups with cross-group penalty — perfect for "expand for multiple aspects in parallel." [DPPs](https://arxiv.org/abs/1709.05135) are theoretically lovely but MAP is NP-hard and kernel tuning is harder than λ. **Recommendation: DBS-per-aspect, no DPP.**

**Submodular facility-location coverage is the single most important idea in this stream:**

```
f(S) = Σ_{a ∈ aspects} max_{s ∈ S} sim(s, a)
```

Monotone + submodular by construction. Nemhauser–Wolsey–Fisher (1978): greedy achieves `(1 − 1/e) ≈ 0.632` of optimal under a cardinality constraint, and Feige (1998) shows this is tight under P ≠ NP. The greedy algorithm = pick the element with largest marginal gain. The marginal gain *is* the stopping signal (stop when next gain < ε). The per-aspect `max` is a *coverage map* you can inspect directly. References: [DISCo](https://openreview.net/forum?id=cUdODCFjUM), [PRISM](https://arxiv.org/abs/2510.14278), [Krause's submodular survey](https://viterbi-web.usc.edu/~shanghua/teaching/Fall2023-670/krause12survey.pdf).

**The two-sided stopping rule:**
```
stop when:
   next_score < α · best_score_so_far                  (ratio cutoff)
   AND
   marginal_coverage_gain < ε · f_max                  (diminishing returns)
   OR
   hop_budget exhausted                                (depth safety net)
   OR
   token_budget exhausted                              (output safety net)
```
The conjunction matters. Score-ratio alone fires too early when high-cosine duplicates dominate. Marginal-gain alone fires too early when early candidates accidentally cover diverse aspects. Together, you get robust early termination.

**Scoring function (hand-tuned weighted sum):**

```
score(node | q, aspects, parent) =
    w_sem    · cos(emb(node), emb(q))                         # to original query
  + w_aspect · max_a cos(emb(node), emb(a))                   # best aspect match
  - w_depth  · depth(node)
  - w_fanout · log(1 + |outgoing_fields(node)|)               # hub penalty
  + w_path   · cos(emb(edge), emb(q))                         # path coherence
  + w_args   · args_satisfiable(node)                         # required args bonus
  · decay^depth                                                # PathRAG-style
  / |N(parent)|                                                # PathRAG-style hub divisor at the parent
```

Hand-tuned weights will be within 1–2% of learned for v1. The fan-out penalty is non-negotiable — `Query.node`-style fields are vocabularly close to everything and will dominate without it.

**Cross-encoder rerank** ([Reimers & Gurevych 2019](https://arxiv.org/abs/1908.10084)) buys 5–10 nDCG points for ~100–150ms on ≤50 items. Apply *once*, *at the end*, *only* if v1 metrics show the bi-encoder shortlist quality matters. Never inside the per-edge loop.

### 2.5 HotChocolate codebase (stream 05)

Constraints from what already exists in the repo:

- **Schemas are immutable.** Slicing happens at the *AST level* via `SyntaxRewriter<T>` — override `RewriteObjectTypeDefinition`, etc., return `null` to drop a node. `DocumentNode` is immutable and safe to cache.
- **No built-in schema walker.** Patterns are ad hoc: cast `ITypeDefinition` to `IComplexTypeDefinition` / `IEnumTypeDefinition` / `IInputObjectTypeDefinition`, iterate `.Fields` / `.Values`, unwrap via `field.Type.NamedType()`.
- **`SchemaIndexer` already produces** the indexing primitives we need: list of `BM25Document(coordinate, name+" "+description)` *and* a reverse adjacency map `Dictionary<string, List<SchemaCoordinate>>` ("which fields return type X"). The reverse map is the input to a path-to-root BFS — same primitive we want for connecting embedding hits back to roots.
- **`SemanticSchemaSearchProvider`** in `src/SemanticSearch/` already does the snapshot + warmup + atomic-swap pattern. Records have `Id`, `Fingerprint`, `Kind`, `Coordinate`, `Text`, `TextHash`, 1536-dim `Embedding`. We need to *add* `ParentTypeName` and `IsRootChild` for the slice endpoint (per `plan.md` constraint #2), and likely a richer `Text` builder.
- **Endpoint wiring**: `app.MapGet("/graphql/schema", ...)` next to `app.MapGraphQL()` in `src/Gateway/Program.cs`. Inject `IRequestExecutor`; `executor.Schema` is the live composed schema.
- **Slice rewriter**: the planned `SchemaSliceRewriter : SyntaxRewriter<object?>` keeps `_queryFieldsToKeep` on the Query type, drops types not in `_reachableTypes`, drops unused `_usedDirectiveNames`. We'll feed it from the algorithm output.
- **Separate `VectorStoreCollection`** in the shared store — don't reuse the existing collection (per `plan.md` constraint #8 and the user's explicit instruction).

What does *not* exist and we must build:
- Schema *subset* projection (we use `SyntaxRewriter`).
- A schema walker (we walk manually).
- Field-level field-pruning rewriter (the existing planned rewriter is type/field on the root only).
- Edge metadata snapshot (we'll need fan-out counts, required-arg flags, edge embeddings for path coherence).

---

## 3. Cross-cutting patterns observed across all four streams

Reading across all four streams, the same five ideas surface independently:

1. **Two-stage: recall first, then judge.** Text2SQL ("classifier + LLM filter"), Graph-RAG ("seed top-N=40, then prune to 15"), tool-routing ("retriever + DFSDT/AnyTool"), search algorithms ("bi-encoder + cross-encoder rerank"). Universal.
2. **Multi-signal indexing of items.** Text2SQL adds descriptions + sample values + PK/FK flags. ToolLLM adds method + params + example response. MCP discovery embeds parameters and return types separately. Pure-name embeddings universally under-recall.
3. **Decompose the query before retrieving.** Self-Ask, Decomp, IRCoT, MAC-SQL, RestGPT, HuggingGPT, LightRAG's dual-key, CRUSH4SQL's sketch. Even the systems that don't explicitly decompose (RESDSQL, CodeS) get implicit decomposition from the LLM doing in-context reasoning. The compositionality gap is real.
4. **Path / subgraph as the unit of retrieval, not node.** PathRAG, PropRAG, ToG, G-Retriever — all newer than node-as-unit systems (EmbedKGQA, HippoRAG 1) — return ranked paths. For SDL slicing, paths *are* the natural unit (each path = "root → intermediate type → leaf field" is a coherent SDL fragment).
5. **Bounded iteration.** Every iterative system caps rounds — LinkAlign T=2-3, AutoLink with confidence threshold, ToolLLM with budget, AnyTool with 4–6 reflection iterations, CRAG with retry caps. Nobody does open-ended search.

Two tensions to resolve:

**Tension 1: LLM in the inner loop?** Tool-routing (DFSDT, AnyTool) puts the LLM *inside* the expansion. Graph-RAG split — ToG yes, PropRAG no. Stream 04 is unambiguous: no LLM inside the expansion. Resolution: **LLM only at boundaries** — once for decomposition / hallucinated sketch up front, optionally once for a CRAG-style critic at the end. Expansion itself is embedding+heuristic only.

**Tension 2: Single connected output (PCST) vs disconnected forest?** G-Retriever's PCST is elegant but picks one component. ToG/PathRAG/HippoRAG handle disconnected answers naturally. Our worked example explicitly needs forest support ("closest school AND closest car park"). Resolution: **Steiner forest, not Steiner tree.** One tree per root field that participates, unioned.

---

## 4. The first-cut algorithm (concrete)

A reference implementation sketch in pseudocode. All hyperparameters are starting points to be tuned.

### Phase 0 — Index build (offline / at warmup)

For each schema coordinate (type, field, enum value, argument, input field):

```
text(coord) = join_nonempty([
    coord.name,
    f"on {coord.parent_type}"            if coord.parent_type else None,
    f"returns {coord.return_type}"       if coord.return_type else None,
    coord.description,
    f"args: {', '.join(coord.arg_names)}" if coord.args else None,
    f"members: {', '.join(coord.enum_members)}" if coord.is_enum else None,
])
embedding(coord) = embed(text(coord))
```

Build:
- **Vector index** over all coordinate embeddings.
- **Type graph** `G = (V, E)`: `V` = types, `E` = `(A → B)` for every field on `A` whose unwrapped return type is `B`. Edge metadata: field name, cardinality (single/list), required-args flag, edge embedding (= field's coordinate embedding).
- **Reverse adjacency map** (already built by `SchemaIndexer`) keyed by type name → list of incoming-edge coordinates. Used for path-to-root.
- **Per-node fan-out** `|N(v)|` = count of outgoing edges, for the hub penalty.
- **Synonymy edges** (optional, HippoRAG-style): pairs `(c_i, c_j)` with `cos(c_i, c_j) > 0.85` that don't share a token. Store as soft edges with a discount factor.

This runs once at executor warmup and is invalidated by schema fingerprint (existing pattern in `SemanticSchemaSearchProvider`).

### Phase 1 — Query understanding (one LLM call)

```
{aspects, sketch} = llm(q, prompt=DECOMPOSE_PROMPT)
```

Where the prompt asks for:
- **Aspects**: 2–6 short, complete-with-entity sub-queries (e.g., for our worked example: `["weather in San Francisco", "available taxis in San Francisco"]`).
- **Sketch**: a hallucinated minimal GraphQL fragment — type names and field names the LLM thinks would answer `q` (CRUSH4SQL).

Prepend the original entities to each aspect string to combat entity drift (well-documented in multi-hop QA literature).

```
emb_q       = embed(q)
emb_aspects = [embed(a) for a in aspects]
emb_sketch  = [embed(s) for s in sketch.elements]
```

This is the only LLM call in the hot path. If we later add Adaptive-RAG routing, this call can be skipped on "skim" queries.

### Phase 2 — Seed selection (recall)

```
S = set()

# Forced root seeds — solves the "first hit isn't an entry point" problem
for root in [schema.QueryType, schema.MutationType, schema.SubscriptionType]:
    if root is not None:
        for field in root.Fields:
            S.add(coord_of(field))

# Embedding seeds — top-k per signal
for e in [emb_q] + emb_aspects + emb_sketch:
    for hit in vector_index.top_k(e, k=10):
        S.add(hit.coord)

# Anchor seeds: for any non-root leaf hit, follow the reverse map BFS
# back to root, adding intermediate coordinates as candidate seeds.
for hit in S.copy():
    if not is_root_field(hit):
        for path in reverse_bfs_to_root(hit, max_paths=3):
            S.update(path.coordinates)
```

Typical `|S|` after this phase: 30–60. Recall over precision.

### Phase 3 — Path exploration (best-first + facility-location)

The core algorithm. A global priority queue + per-aspect diverse-beam groups + submodular coverage tracking.

```
selected_paths   = []
coverage         = {a: 0.0 for a in aspects}                # facility-location state
total_coverage   = 0.0
visited          = set()

# Seed the queue with one entry per root field in S
queue = min_heap()
for c in S:
    if is_root_field(c):
        path = [c]
        queue.push(-score(c, parent=None, path=path), path)

best_score = None
hop_budget = 6        # safety net

while queue and not stopping():
    neg_s, path = queue.pop()
    s = -neg_s
    leaf = path[-1]

    if leaf in visited:  continue
    visited.add(leaf)

    # Lazy expansion: only score children when popping the parent
    selected_paths.append(path)

    # Update facility-location coverage
    new_total = sum(max(c_a, max(cos(emb(c), emb(a)) for c in path)) for a, c_a in coverage.items())
    marginal_gain = new_total - total_coverage
    total_coverage = new_total
    update_coverage(coverage, path)

    # Two-sided stopping
    if best_score is None: best_score = s
    if s < α * best_score and marginal_gain < ε * len(aspects):
        break
    if depth(path) >= hop_budget:
        continue

    # Two-phase expansion à la ToG: edges first
    edge_candidates = []
    for field in fields_of(type_of(leaf)):
        e_score = edge_score(field, q, aspects)            # PathRAG: includes /|N(leaf)|
        edge_candidates.append((field, e_score))
    edge_candidates.sort(key=lambda x: -x[1])
    edge_top = edge_candidates[:N_EDGE]                    # N_EDGE = 5

    # Then nodes — materialise return types of selected edges
    for field, e_score in edge_top:
        child = field.return_type.named()
        if child in visited: continue
        child_score = node_score(child, parent=leaf, depth=depth(path)+1, q=q, aspects=aspects)
        f = α_decay * (e_score + child_score) / max(1, fanout(leaf))    # PathRAG decay + hub penalty
        new_path = path + [coord_of(field), coord_of(child)]
        # Diverse-beam-per-aspect: tag this candidate with its winning aspect
        winning_aspect = argmax_a cos(emb(child), emb(a))
        if beam_group[winning_aspect].size < B_per_aspect:
            queue.push(-f, new_path)
            beam_group[winning_aspect].add(new_path)

return selected_paths
```

Parameters (starting points):
- `α = 0.7` — ratio cutoff (next < 70% of best ends the search)
- `ε = 0.05` — marginal-coverage-gain cutoff (5% of `|aspects|`)
- `α_decay = 0.7` — PathRAG decay
- `N_EDGE = 5` per parent — edges retained per node expansion
- `B_per_aspect = 3` — diverse beam slots per aspect
- `hop_budget = 6`
- `token_budget = ~5000 tokens of SDL` — checked against current emit estimate

### Phase 4 — Bidirectional augment (optional, one LLM call)

Once Phase 3 returns, optionally:

```
draft = llm(q, candidate_slice=draft_sdl(selected_paths), prompt=DRAFT_QUERY_PROMPT)
draft_ast = parse_graphql(draft)
draft_coords = extract_referenced_coords(draft_ast)
selected_paths = union_paths(selected_paths, paths_for_coords(draft_coords))
```

This is the RSL-SQL pattern. It handles edge cases where the embedding/heuristic search missed something the LLM would write naturally. Skip in v1; enable if recall is observed to be insufficient on the eval set.

### Phase 5 — Graph completion (Steiner forest)

Selected paths are a set of root→leaf chains. To produce valid SDL:

```
included_coords = set(c for path in selected_paths for c in path)
included_types  = set(type_of(c) for c in included_coords) | set(named_type_of(c) for c in included_coords)

# Always keep: identity-equivalent fields (id, _key, _node)
# Always keep: connecting fields between two included types (the path through the type graph)
# Always keep: interface implementations of any included interface (per `schema.GetPossibleTypes`)
# Always keep: union member types of any included union
# Always keep: input types referenced by arguments of any included field

closure = transitive_close(included_types, edges={fields, args, interface_impls, union_members})
```

This is the Steiner-forest analogue: per root field that participates, compute the minimum sub-DAG containing its selected paths; union across roots. The closure step is what makes the SDL syntactically valid — without it, an emitted field would reference an undefined type.

### Phase 6 — SDL slicing (HotChocolate)

```csharp
var doc = SchemaFormatter.FormatAsDocument(schema);
var rewriter = new SchemaSliceRewriter(
    queryFieldsToKeep:    selectedQueryFields,
    mutationFieldsToKeep: selectedMutationFields,
    subscriptionFieldsToKeep: selectedSubscriptionFields,
    reachableTypes:       closure,
    usedDirectives:       usedDirectiveNames,
    rootTypeNames:        schema.RootTypeNames);
var sliced = (DocumentNode)rewriter.Rewrite(doc, null);
return sliced.ToString(indented: true);
```

The rewriter (already sketched in `plan.md`) returns `null` for each dropped definition; `RewriteDocument` filters nulls out of the top-level definition list.

### Optional: Front-door adaptive routing

```
complexity = classify(q)   # {Skim, Standard, Deep}
if complexity == Skim:
    return top_k_only(q, k=10)
elif complexity == Standard:
    return phases_1_through_6(q)
else:  # Deep
    return phases_1_through_6(q, with_bidirectional=True, with_crag_critic=True)
```

Train the classifier on a labelled set of `(q → required_iterations)`. Skip in v1.

### Optional: CRAG-style critic

After Phase 6, optionally:

```
verdict = llm(q, sliced_sdl, prompt=SUFFICIENCY_PROMPT)
if verdict == Insufficient:
    # DFSDT-style backtrack: re-run Phase 3 with the previously-included paths
    # explicitly excluded from the beam, so we explore a sibling.
    selected_paths = phase_3(excluded=selected_paths, hop_budget=hop_budget+1)
    goto Phase 5
```

Cap at 2 iterations.

---

## 5. Heuristics — what we're combining and why

Each term in the scoring function is justified by literature:

| Term | Justification |
|---|---|
| `w_sem · cos(node, q)` | Baseline semantic match. Universal. |
| `w_aspect · max_a cos(node, a)` | Facility-location coverage (Section 2.4); the *max* is what makes it submodular. |
| `−w_depth · depth` | Prevents arbitrarily long paths along shared vocabulary (entity drift). |
| `−w_fanout · log(1+|N|)` | Hub penalty. Non-negotiable. PathRAG `1/|N|` is the same idea expressed multiplicatively. |
| `w_path · cos(edge, q)` | Path coherence. Cheap; embed each field as its own coordinate (we already do). |
| `w_args · args_satisfiable` | Bonus when the field's required args have known values (entities mentioned in the query, defaults, etc.). Connects to NESTFUL's nested-API problem. |
| `× decay^depth` | PathRAG. Adaptive depth bound without a hard cap. α = 0.7. |
| `÷ \|N(parent)\|` | PathRAG hub divisor at the *parent*. Stops `String`/`Node`/`User` from dominating. |

Suggested starting weights (normalised so the cosine term dominates by default):
- `w_sem = 1.0, w_aspect = 0.8, w_depth = 0.2, w_fanout = 0.3, w_path = 0.3, w_args = 0.4`

These are starting points. The first eval should sweep `w_fanout` and `decay` — they're the two terms whose values most strongly determine whether hubs or long drift dominate.

---

## 6. Budgets — what stops the search and why

Three budgets in parallel, plus the two-sided stopping rule:

| Budget | Type | Default | Why |
|---|---|---|---|
| Ratio cutoff `α` | Soft | 0.7 | Beam Retrieval-style; scale-invariant. |
| Marginal-coverage `ε` | Soft | 0.05 | Submodular diminishing-returns; coupled with α. |
| Hop budget | Hard | 6 | Safety net for pathological queries. GraphQL queries rarely exceed 4–5 hops. |
| Token budget | Hard | ~5000 SDL tokens | Output safety. Knapsack-form constraint on submodular still has ≈0.31 guarantee (Sviridenko). |
| Node budget | Hard | 50 | Limit on `|selected_paths|`. |

Stopping criterion (full):
```
stop_now = (next_score < α · best_score AND marginal_gain < ε · |aspects|)
           OR depth_exceeded(hop_budget)
           OR token_budget_exhausted
           OR len(selected_paths) ≥ node_budget
```

**Avoid LLM-confidence stopping in v1.** Adding a per-round LLM call for "is this enough?" is expensive and the marginal-gain proxy is well-defined.

---

## 7. Risks and what to prototype first

### 7.1 Riskiest unknowns, ranked

1. **Phase 0 indexing recall.** If the multi-signal embedding text (name + parent + return + description + args + enum members) doesn't yield acceptable recall at top-k=10, none of the downstream cleverness can save us. *This is the first thing to prototype.* Build Phase 0 + Phase 2 (seed selection only) + a brute-force "include everything reachable from selected seeds" Phase 5, and measure recall on a small eval set (say 20 NL-query / ground-truth-slice pairs). If recall < 80%, iterate on the index text builder before going further.

2. **Hub explosion.** `String`, `ID`, `User`, and other widely-referenced types may still dominate even with the `/|N|` divisor — especially when a query mentions a generic word like "name" or "id". Mitigation: tune `w_fanout` and validate on synthetic queries with generic vocabulary. Watch for `Query.node`-style universal-resolver fields in real schemas.

3. **Aspect-decomposition quality.** If the LLM produces aspects that lose the entity context ("taxis available" instead of "available taxis in San Francisco"), per-aspect retrieval pulls noise. Mitigation: in the LLM prompt, mandate entity preservation; carry the original `q` embedding as a secondary signal in scoring.

4. **Hallucinated-sketch quality.** If the LLM's hallucinated sketch is wildly wrong, sketch-seeded retrieval pulls noise. Mitigation: keep it as an additive signal (union with real-q hits), not a replacement.

5. **Steiner-forest disconnection.** When the algorithm picks two leaves under the same root, we need to include the connecting path. The reverse-map BFS will find it. When the algorithm picks leaves under different roots, we need a separate tree per root — *not* a single tree. The current Phase 5 sketch handles this; needs explicit test cases.

6. **Latency budget.** Embedding `q` + aspects + sketch + scoring per popped node + final rendering must complete in interactive latency (<500ms target). The Phase 1 LLM call is the largest single chunk. Cache aggressively; consider streaming the LLM decomposition while Phase 2 starts on the original `q` embedding.

7. **No Fusion `@key`/`@id` directives.** Per `plan.md` constraint, we can't rely on `@key`/`@id` to identify "always keep" fields. Mitigation: a hand-coded list of name conventions (`id`, `_id`, `node`, `key`) for the "always-keep identity field" rule.

### 7.2 What we explicitly chose *not* to do (v1)

- **A* with admissible heuristic** — no admissible heuristic exists for embedding relevance.
- **MCTS** — cost not justified at our scale and without a verifier.
- **PCST as primary connector** — picks one component, breaks the multi-root case.
- **Personalised PageRank** — overkill for hundreds-of-nodes schemas.
- **LLM agent walker (GraphReader/StructGPT/ToG)** — too slow, too non-deterministic, no inner-loop LLM in v1.
- **DPP for diversity** — DBS-per-aspect is sufficient and tunes more cleanly.
- **Cross-encoder reranking** — defer until v1 metrics show the bi-encoder shortlist is the bottleneck.
- **CRAG critic loop** — defer; add if v1 has false-negative slices.
- **Adaptive-RAG routing** — defer; add after we have data on what fraction of queries are easy.

### 7.3 What to build first (suggested order)

1. **Phase 0 + Phase 2 + brute-force Phase 5.** Multi-signal embedding text, vector index, seed selection from `[q, aspects, sketch]`, brute-force include-everything-reachable for the slice. Measure recall on a 20-pair eval set.
2. **Phase 6 (slicing).** `SchemaSliceRewriter` already sketched in `plan.md`. Validates that the AST-rewrite path works end-to-end.
3. **Phase 1 (decomposition).** Add the LLM call for aspects + sketch.
4. **Phase 3 (path exploration with best-first + facility-location + degree penalty + decay).** This is the algorithmic core. Measure precision vs the brute-force baseline.
5. **Phase 4 (bidirectional augment), CRAG critic, Adaptive-RAG routing.** Only if v1 metrics motivate them.

---

## 8. Mapping to the worked example

Reapplying the algorithm to the user's stated example to validate the design.

**Query:** "What is the weather outside in San Francisco and are there any taxis available?"

**Schema (assumed):**
- `Query.allTaxis: [Taxi!]!`
- `Query.regionByName(name: String!): Region`
- `Region.weather: Weather`
- `Region.taxis: [Taxi!]!`
- `Region.schools: [School!]!`
- `Region.carParks: [CarPark!]!`

**Cosine ranking of `q`:** `Query.allTaxis` (top), `Query.regionByName` (2nd or 3rd), `Region.taxis`, `Region.weather`.

**Phase 1 — Decomposition:**
```
aspects: ["weather in San Francisco", "available taxis in San Francisco"]
sketch:
  - Region(name: "San Francisco")
  - Region.weather { ... }
  - Region.taxis { ... }
```

**Phase 2 — Seed selection:**
- Forced root seeds: `Query.allTaxis`, `Query.regionByName`, …
- Embedding hits on `q`: `Query.allTaxis`, `Region.taxis`, `Region.weather`.
- Embedding hits per aspect: `Region.weather`, `Region.taxis`.
- Embedding hits per sketch element: `Query.regionByName(name:)`, `Region.weather`, `Region.taxis`.
- Anchor BFS from non-root hits `Region.weather` and `Region.taxis`: finds `Query.regionByName` (incoming edge to `Region`) and `Query.allTaxis`.

`S = { Query.allTaxis, Query.regionByName, Region.weather, Region.taxis, Region.schools, Region.carParks, … }`

**Phase 3 — Path exploration:**

Initial queue, scored by `cos(c, q)`:
- `Query.regionByName` — high score (matches sketch hint + aspect entities)
- `Query.allTaxis` — high cosine to `q` but high fan-out, no path coverage of "weather" aspect → degraded by aspect coverage term
- Other root fields irrelevant — pruned by ratio cutoff

Popping `Query.regionByName`, two-phase expansion on `Region`:
- Edge candidates: `weather`, `taxis`, `schools`, `carParks`, `name`, …
- Edge scores by `max_a cos(edge, a)`: `weather` (max for aspect 1), `taxis` (max for aspect 2), rest low.
- Top-N_EDGE=5 retained: `weather`, `taxis`, plus three lower-scoring siblings.

Materialise return types of selected edges: `Weather`, `Taxi`. Push `(Query.regionByName → Region.weather → Weather)` and `(Query.regionByName → Region.taxis → Taxi)` onto the queue.

Popping `Query.allTaxis`:
- Adds `(Query.allTaxis → [Taxi])`.
- But `Taxi` is already reachable via `Region.taxis`, and the aspect "available taxis in San Francisco" is *better* covered by the `Region`-rooted path (entity context preserved).
- Marginal gain from including this is small if `Region.taxis` is already in.
- The diverse-beam-per-aspect mechanism gives both branches a chance — the user might want either.

Stopping: after both `Region.weather` and `Region.taxis` are in, marginal coverage gain drops below `ε`, score ratio drops below `α`, two-sided stop fires.

**Phase 5 — Closure:** include `Region`, `Weather`, `Taxi` (and their referenced scalars), plus the `name: String!` arg on `regionByName`, plus the `id` field on each (if present), plus String/Int scalars.

**Phase 6 — Sliced SDL:**
```graphql
type Query {
  regionByName(name: String!): Region
  allTaxis: [Taxi!]!
}
type Region {
  weather: Weather
  taxis: [Taxi!]!
}
type Weather { ... }
type Taxi { ... }
```

Multi-root example "closest school AND closest car park":

Same flow. Aspects = `["closest school", "closest car park"]`. Seeds include the relevant `Query.*` root fields and `Region.schools`, `Region.carParks`. Per-aspect diverse-beam groups expand independently. Steiner *forest* in Phase 5 produces two trees (one per root if the user phrasing implies two roots; one if both leaves share the same root). The output SDL has whichever roots and types each path requires, unioned.

---

## 9. Open questions for the user before we write `plan.md`

1. **Hard latency target?** Interactive endpoints typically aim for <500ms. The Phase 1 LLM call is the variance source. Are we OK with one LLM call per request, or do we want the LLM call optional / cached?

2. **Eval data?** Do we have or can we synthesize 20–50 `(q, ground-truth-slice)` pairs against a real schema? This is the single biggest unblocker for tuning weights.

3. **Multiple LLMs?** Phase 1 decomposition + sketch + (later) Phase 4 query draft + (later) CRAG critic could be 4 LLM calls. Is that acceptable for "deep mode," or do we want to merge them?

4. **Edge embeddings?** Do we embed each field's "edge text" separately (`fieldName from ParentType to ReturnType`) in addition to the field's full embedding? Adds index size but gives a cleaner path-coherence signal in scoring. Default: yes, the cost is small.

5. **`q`-free behavior?** The user's spec says the endpoint returns the *full* SDL when `q` is absent. Confirm: do we return `SchemaFormatter.FormatAsString(executor.Schema)` directly with no slicing? (`plan.md` already implies this.)

6. **Eval metric?** Recall over hand-annotated "required coordinates"? Token-count of slice vs full schema? End-to-end "would a downstream LLM produce a valid query from this slice?" The third is the truest but requires another LLM call per eval; the first is the easiest to iterate on.

---

## 10. Selected references (curated)

Full reference lists are in each sub-topic file. These are the highest-value reads in order of likely usefulness when implementing:

### Algorithm core
- **PathRAG** — Chen et al. 2025. https://arxiv.org/abs/2502.14902 — *the* primary inspiration; decay + degree penalty for path retrieval.
- **PropRAG** — Liu et al. 2025. https://arxiv.org/abs/2504.18070 — confirms embedding-only beam matches LLM beam; no inner-loop LLM needed.
- **ToG / ToG-2** — Sun et al. 2023/2024. https://arxiv.org/abs/2307.07697 · https://arxiv.org/abs/2407.10805 — two-phase expansion structure (edges then nodes).
- **G-Retriever (PCST)** — He et al. 2024. https://arxiv.org/abs/2402.07630 — Steiner-tree formulation; useful contrast for why we go forest.

### Decomposition + sketch
- **CRUSH4SQL** — Kothyari et al. EMNLP 2023. https://arxiv.org/abs/2311.01173 — schema hallucination, the single most transferable trick.
- **Self-Ask** — Press et al. 2022. https://arxiv.org/abs/2210.03350 — compositionality gap motivates decomposition.
- **RSL-SQL** — Cao et al. NAACL 2025. https://arxiv.org/abs/2411.00073 — bidirectional retrieval (forward LLM + backward draft-parse).
- **LightRAG** — Guo et al. 2024. https://arxiv.org/abs/2410.05779 — dual-key extraction.

### Coverage + stopping + scoring
- **Nemhauser–Wolsey–Fisher 1978** — submodular monotone maximisation, (1−1/e). Modern survey: [Krause](https://viterbi-web.usc.edu/~shanghua/teaching/Fall2023-670/krause12survey.pdf).
- **DISCo** — collective submodular coverage for retrieval. https://openreview.net/forum?id=cUdODCFjUM
- **Diverse Beam Search** — Vijayakumar et al. 2016. https://arxiv.org/abs/1610.02424
- **Beam Retrieval** — Zhang et al. 2023. https://arxiv.org/html/2308.08973v2 — score-ratio stopping.
- **Cross-encoders** — Reimers & Gurevych 2019. https://arxiv.org/abs/1908.10084 — for the final-pass rerank if we add it.

### Connectivity / completion
- **PURPLE (Steiner tree)** — Ren et al. ICDE 2024. https://arxiv.org/abs/2403.20014
- **SchemaGraphSQL** — Hossain et al. 2025. https://arxiv.org/abs/2505.18363
- **CHESS** — Talaei et al. 2024. https://arxiv.org/abs/2405.16755 — always-keep-PK/FK pattern.

### API/tool patterns (background for v2+ if we add agentic mode)
- **AnyTool** — Du et al. 2024. https://arxiv.org/abs/2402.04253 — hierarchical primitives.
- **ToolLLM (DFSDT)** — Qin et al. ICLR 2024. https://arxiv.org/abs/2307.16789 — backtracking.
- **CRAG** — Yan et al. 2024. https://arxiv.org/abs/2401.15884 — critic loop.
- **Adaptive-RAG** — Jeong et al. NAACL 2024. https://arxiv.org/abs/2403.14403 — complexity routing.

---

## Appendix A: Mapping the algorithm to existing HotChocolate seams

| Phase | HotChocolate primitive | Status |
|---|---|---|
| 0 — Index build | `SchemaIndexer.Index(schema)` + `VectorStoreCollection<string, SchemaEmbeddingRecord>` | **Exists**; needs richer text builder + new collection name + add `ParentTypeName`, `IsRootChild` |
| 0 — Reverse map | Already produced by `SchemaIndexer` | **Exists, reusable** |
| 0 — Type graph | Walk `schema.Types` manually | **Build new**; manual BFS, no built-in walker |
| 0 — Fingerprint / warmup | `SemanticSchemaSearchProvider` snapshot + warmup task | **Exists, reusable** |
| 1 — Decomposition | LLM call via `IChatClient` (Microsoft.Extensions.AI) | **Build new** |
| 2 — Seed selection | Vector top-k + `reverseMap` BFS | **Exists for BFS, need top-k helper** |
| 3 — Path exploration | New `SchemaPathExplorer` class | **Build new** |
| 4 — Bidirectional (opt) | LLM call + `Utf8GraphQLParser.Parse()` | Defer |
| 5 — Closure | Manual graph traversal | **Build new** |
| 6 — Slicing | `SchemaSliceRewriter : SyntaxRewriter<object?>` | **Designed in `plan.md`**, build new |
| Endpoint | `app.MapGet("/graphql/schema", ...)` | **Designed in `plan.md`**, build new |

The bulk of the new code lives in: a `SchemaSliceProvider` that orchestrates the phases, a `SchemaPathExplorer` that owns the best-first search, the existing `SchemaIndexSnapshot` augmented with edge metadata and fan-out counts, and the `SchemaSliceRewriter` AST pass.
