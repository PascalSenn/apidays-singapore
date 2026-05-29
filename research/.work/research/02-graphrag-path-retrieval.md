# GraphRAG and Graph Path Retrieval — Research Findings

## TL;DR

- Across the last 3 years of GraphRAG/KG-RAG literature, the dominant retrieval pattern is **embed query → match seed nodes → expand neighborhood with some scoring → prune**. The "expansion" step is the design space — it ranges from flat community lookup (Microsoft GraphRAG) to LLM-guided beam search (ToG, ToG-2) to algorithmic graph walks (HippoRAG's PPR, PathRAG's flow propagation, PropRAG's embedding beam search).
- For a *schema* graph where edges are typed and traversal direction matters (query root → return type → fields), the most transferable techniques are: **(a) PathRAG's resource-flow pruning** (decay penalises long paths and high-degree noise), **(b) ToG-style two-phase beam** (score relations/edges first, then entities/types), and **(c) G-Retriever's PCST formulation** (find a connected subgraph maximising query relevance under a size budget).
- The "first hit isn't the entry point" problem is essentially solved in two ways in the literature: either (1) seed from **all** top-k embedded matches and connect them via paths/PPR/Steiner tree (PathRAG, HippoRAG, G-Retriever), or (2) start at *known* entry points and use embeddings only to *guide* expansion (ToG-2, GraphReader). For a GraphQL schema, option 2 is the natural fit because query/mutation/subscription roots are well-defined.
- LLM-in-the-loop scoring (ToG) is the strongest accuracy approach but is 1-2 orders of magnitude slower; embedding-only beam search (PropRAG, PathRAG) is 2-10× faster with comparable recall on multi-hop QA. For an interactive semantic-search endpoint, embedding-only is preferable.
- Beam width 3 and depth 3 are the *de facto* defaults across ToG, ToG-2, PathRAG; nobody seems to go wider than 5-10. Stopping is almost always either a fixed depth cap or an LLM "is this enough?" judgement.

## Per-system summaries

### Microsoft GraphRAG (Edge et al., 2024)
- **Paper:** "From Local to Global: A Graph RAG Approach to Query-Focused Summarization", arXiv:2404.16130 (https://arxiv.org/abs/2404.16130).
- **Retrieval approach:** This is a *global* QFS (query-focused summarisation) system, not a path retriever. At indexing time it extracts entities, builds an entity graph, runs **Leiden hierarchical community detection**, and pre-generates LLM-written summaries for every community at every level.
- **Expansion algorithm:** None at query time, really. *Global search* mode maps the query across all community summaries at a chosen level, generates partial answers, then reduces. *Local search* mode (added later in the official Microsoft repo) does an entity-anchored expansion: embed query → top-k entities → pull their neighbours, related text units, claims, and community summaries → feed to LLM.
- **Stopping condition:** Fixed by the community level you choose (root vs deep). No iterative exploration.
- **Beam width / multi-path:** N/A — community summaries are processed in parallel, not sequentially.
- **Transferable idea:** Not the algorithm itself, but the *insight* that pre-computing summaries at multiple granularities is cheap and avoids re-deciding scope at every query. For a schema, you could pre-summarise each type and each "neighbourhood" (type + its 1-hop fields). The community-detection idea probably doesn't transfer well — a GraphQL schema is not modular in the Leiden-friendly sense.
- **Note:** GraphRAG is largely about *building* the graph (LLM-extracted entities); only the query-time portion is what we care about.

### LightRAG (Guo et al., 2024)
- **Paper:** arXiv:2410.05779 (https://arxiv.org/abs/2410.05779), authors Zirui Guo, Lianghao Xia, Yanhua Yu, Tu Ao, Chao Huang. Repo: https://lightrag.github.io/.
- **Retrieval approach:** Dual-level. The LLM extracts both *low-level keys* (specific entities, e.g. "user", "email") and *high-level keys* (abstract concepts, e.g. "authentication") from the query. Each is matched separately against entity- and relation-level embeddings.
- **Expansion algorithm:** For each matched node, pull **all immediate neighbours** + their connecting edges (relations) + supporting text chunks. No multi-hop search. This is essentially "1-hop neighbourhood union" — explicitly contrasted with GraphRAG's "whole community" and PathRAG's "explicit paths".
- **Stopping condition:** Fixed at 1 hop.
- **Beam width / multi-path:** Multiple seeds processed in parallel; final candidate set is the union of all 1-hop neighbourhoods.
- **Transferable idea:** The **dual-key** trick (extract both concrete identifiers *and* abstract concepts from the NL query, then embed each against the appropriate part of the schema) maps cleanly to GraphQL: a query like "send notification to user" has the concrete `user`/`notification` (matches type names) and the abstract `send` (matches mutation/field names). Worth doing.

### PathRAG (Chen et al., 2025) — extra depth, this is the closest match
- **Paper:** "PathRAG: Pruning Graph-based Retrieval Augmented Generation with Relational Paths", arXiv:2502.14902 (https://arxiv.org/abs/2502.14902), HTML at https://arxiv.org/html/2502.14902v2.
- **Core insight (matches our problem exactly):** GraphRAG dumps whole communities, LightRAG dumps whole 1-hop neighbourhoods. Both are noisy. PathRAG instead **finds the explicit paths connecting query-relevant nodes** and only keeps the most "reliable" ones.
- **Seed selection:** LLM extracts keywords from the query → encode both keywords and graph nodes with a shared embedding model → top-N nodes by cosine similarity. **N = 40** in their experiments (this is large because they intend to *prune* aggressively afterwards).
- **Expansion algorithm — flow-based pruning:** For each pair (v_start, v_end) drawn from the 40 seed nodes, they run a **resource-propagation** walk between them:
  - v_start gets resource 1, others 0.
  - At each step, resource at v_i propagates to each neighbour v_j as `(α · S(v_i)) / |N(v_i)|` with **decay rate α = 0.7**.
  - Resource stops propagating once `S(v_i) / |N(v_i)| < θ` (early-stopping threshold).
  - This *implicitly* penalises (a) long paths (decay), (b) high-degree hub nodes (the `1/|N(v_i)|` term).
- **Path scoring:** Each discovered path P is scored as the **mean resource value along its edges**: `S(P) = (1/|E_P|) · Σ S(v_i)`. They keep top-K = 15 paths across all pairs.
- **Stopping condition:** Algorithmic — resource decay + threshold. No LLM in the loop.
- **Beam width / multi-path:** Effectively the cross-product of 40 seeds → up to 40² candidate pairs, each yielding multiple paths, then pruned to 15 globally.
- **Complexity:** O(N² / ((1−α)·θ)). With N ≈ 10-60 this is tractable.
- **Transferable ideas (multiple, this is the most directly applicable system):**
  1. The **degree penalty via `1/|N|`** is exactly what you want in a schema graph, where types like `User` or `String` are connected to everything and would otherwise dominate any random walk.
  2. The **decay-with-early-stop** is a graph-native way to bound exploration depth without hard-coding `max_depth`. Cleaner than ToG's depth cap.
  3. **Path-as-unit-of-retrieval** (instead of node-as-unit) is exactly the right granularity for SDL slicing: each path `Query.foo → Foo.bar → Bar.baz: String` is a self-contained answer fragment.
  4. **All-pairs seed connection** addresses "first hit isn't the entry point" — if the best embedding match is on a leaf, PathRAG will still try to connect it back to other seeds (which likely include the entry-point type because the query mentions it).

### HippoRAG / HippoRAG 2
- **Papers:** HippoRAG arXiv:2405.14831 (https://arxiv.org/abs/2405.14831), NeurIPS 2024. HippoRAG 2 ("From RAG to Memory") arXiv:2502.14802 (https://arxiv.org/abs/2502.14802). Repo: https://github.com/OSU-NLP-Group/HippoRAG.
- **Retrieval approach (HippoRAG 1):** Extract named entities from query → map each to the most-similar graph node by cosine similarity → these become **seeds for Personalized PageRank** (uniform restart distribution over the seeds; PPR damping = 0.5; synonymy edges added between phrases with cosine > 0.8 to handle paraphrases). Final scores = PPR distribution × passage-occurrence matrix → top passages.
- **HippoRAG 2 changes:**
  - Switches from **NER-to-node** (which loses query context) to **query-to-triple** matching: embed the full query and match against triple embeddings. +12.5% Recall@5.
  - Adds **passage nodes** in the graph, connected to phrases via `contains` edges → dense and sparse coding fused in a single PPR step.
  - Adds an LLM **"recognition memory"** filter that prunes top-k retrieved triples before they become PPR seeds.
- **Expansion algorithm:** Personalized PageRank — converges to a probability distribution, no discrete beam.
- **Stopping condition:** PPR convergence; no depth limit. The damping factor governs *effective* depth.
- **Beam width / multi-path:** PPR is inherently a soft, multi-path algorithm. Disconnected components are handled naturally (probability mass just doesn't spread there).
- **Transferable idea:** PPR is overkill for our problem — schema graphs are small (hundreds-to-thousands of nodes). But the **synonymy edge** idea is good: pre-compute embedding-similarity edges between fields/types that don't share names but share semantics ("createUser" ↔ "registerAccount"). Also, the **"recognition memory" LLM filter** — embedding shortlist, LLM yes/no — is a pattern worth borrowing if we can tolerate one LLM call.

### PathRAG vs HippoRAG — quick contrast
| | PathRAG | HippoRAG |
|---|---|---|
| Unit of retrieval | Path | Passage (via PPR over node distribution) |
| Expansion | Flow propagation between seed pairs | PPR from seed set |
| Pruning | Resource threshold + degree penalty | PPR damping |
| Output | Top-K paths | Top-K passages |
| Handles disconnected components | Each pair independent — fine | Each component gets its own mass — fine |

### G-Retriever (He et al., 2024)
- **Paper:** "G-Retriever: Retrieval-Augmented Generation for Textual Graph Understanding and Question Answering", arXiv:2402.07630 (https://arxiv.org/abs/2402.07630).
- **Retrieval approach:** Embed query with SentenceBERT; embed all nodes and edges. Top-k nodes V_k and top-k edges E_k by cosine.
- **Expansion algorithm:** Formulates retrieval as **Prize-Collecting Steiner Tree (PCST)**. Each of the top-k items gets a *prize* proportional to its rank (rank 1 gets prize k, rank k gets prize 1; everything else 0). Each edge has a fixed *cost* `C_e`. Find the connected subgraph maximising `Σ prize − cost`. Solved with a near-linear-time approximation (Hegde-Indyk-Schmidt 2014). Edge prizes are handled by inserting virtual nodes.
- **Stopping condition:** PCST returns the optimal-by-budget tree; the cost parameter `C_e` controls size.
- **Beam width / multi-path:** N/A — global optimisation problem; returns one connected subgraph.
- **Handling disconnected components:** PCST guarantees connectivity; if seeds are in different components it picks whichever cluster maximises score (the lone-seed components get dropped if low-prize). This is a real *limitation* for schema search if the query genuinely needs paths in two unrelated subtrees.
- **Transferable idea:** **PCST is an elegant alternative to ad-hoc beam search.** Set prizes from cosine similarity, set edge costs by inverse-frequency or hub penalty, solve. For a small schema graph (< 10k nodes) the approximation algorithm is essentially free. The output is a single coherent subgraph, which is exactly what an SDL slice should be.

### Think-on-Graph (ToG) and ToG-2 — extra depth, second-most relevant
- **Papers:** ToG v1 arXiv:2307.07697 (https://arxiv.org/abs/2307.07697), ICLR 2024. ToG-2 arXiv:2407.10805 (https://arxiv.org/abs/2407.10805).
- **Retrieval approach:** **LLM-guided beam search over the KG.** Beam width N = 3, max depth D = 3 by default.
- **Expansion algorithm (ToG v1):** Two-phase per step:
  1. **Relation search + prune.** From each entity currently in the beam, enumerate outgoing relations. Send all candidates to an LLM with the question and ask it to score and pick the top-N relations.
  2. **Entity search + prune.** Following the selected relations, enumerate tail entities. Send candidates back to the LLM to pick top-N entities. Beam state is the set of N paths ending in those entities.
  Step 3 (reasoning check): LLM is asked "are these N paths sufficient to answer?" If yes, stop. Otherwise iterate.
- **LLM call budget:** At most `2ND + D + 1` calls. With N=D=3 → 21 calls per query. (ToG-R variant skips the entity-prune LLM step and samples randomly → `ND + D + 1` = 13 calls.)
- **ToG-2 changes:**
  - **Dense Retrieval Model (DRM)** replaces the LLM for *entity* scoring → cheaper. The LLM only scores *relations*.
  - Maintains tight coupling with **document context retrieval** — uses the documents linked to each entity as context for the next round of graph retrieval, and vice versa.
  - Score formula: entity score is the *exponentially-decayed weighted sum* of its associated text-chunk scores. Relations below 0.2 are filtered.
- **Stopping condition:** LLM reasoning check ("is this enough?") or `D_max` reached.
- **Handling multi-path / disconnected components:** Beam is multi-entity by construction; entities can sit in different subgraphs.
- **Handling "first hit isn't the entry point":** ToG sidesteps this entirely by *starting from explicit topic entities* extracted from the question. It doesn't try to discover the entry point — it assumes the LLM can name it. **This is exactly the strategy we should adopt for a GraphQL schema**, because the entry points are Query/Mutation/Subscription roots and they're easy to enumerate.
- **Transferable ideas:**
  1. **Two-phase expansion (edge-prune first, then node-prune).** In our case: score outgoing fields (edges) of the current type first → keep top-N → look up their return types → score those → keep top-N. This is more efficient than scoring the cross-product.
  2. **LLM stop-check** is overkill if you have a confidence threshold from embeddings, but a useful fallback for "did we cover it?" before returning.
  3. **N=3, D=3 defaults** are surprisingly robust across the literature.

### KG-RAG variants and GraphReader
- **GraphReader paper:** arXiv:2406.14550 (https://arxiv.org/abs/2406.14550), EMNLP 2024 Findings.
- **GraphReader retrieval approach:** Designed for long-context QA. The "graph" is built from a long document (atomic facts → chunks → key elements). An **LLM agent** walks this graph with a tool palette: `read_chunk`, `stop_and_read_neighbor`, `search_more`, `read_previous_chunk`, `read_subsequent_chunk`, `read_neighbor_node`, `termination`. Pre-step: it writes a **"rational plan"** of what info it needs.
- **Expansion algorithm:** Pure LLM-as-agent. Each step the agent picks one of the tools above. No explicit beam.
- **Stopping condition:** Agent emits `termination()` when its "notebook" has sufficient facts.
- **Multi-path:** Multiple agents launched from different initial nodes; results merged by **majority voting**.
- **Transferable idea:** The **rational plan** (LLM plans expansion strategy *before* walking) is interesting. Probably not worth implementing for a small schema — overkill — but the "plan first, walk second" architecture could be valuable when queries are complex multi-intent.
- **KG-RAG family note:** KG-RAG is more of an umbrella term in 2024-2025 surveys than a single method. The Awesome-GraphRAG list (https://github.com/DEEP-PolyU/Awesome-GraphRAG) catalogues 100+ variants; almost all reduce to the same primitives we've covered (embed → seed → expand → prune). FRAG (arXiv:2501.09957) is a notable recent modular framework; GNN-RAG uses GNNs as the retriever — relevant only if we want to train.

### StructGPT (Jiang et al., 2023)
- **Paper:** arXiv:2305.09645 (https://arxiv.org/abs/2305.09645).
- **Retrieval approach:** **Iterative Reading-then-Reasoning (IRR)** over structured data (tables, KGs, DBs). Pre-defined interfaces (e.g. `extract_neighbour_relations`, `extract_triples`) collect evidence; the LLM linearises and reasons.
- **Expansion algorithm:** The LLM decides which interface to call next; loops until it commits to an answer. Effectively a degenerate beam (width 1) with LLM-chosen actions, similar in spirit to GraphReader.
- **Stopping condition:** LLM produces the final answer.
- **Transferable idea:** Not much beyond what ToG and GraphReader already cover. The clean *interface abstraction* (small set of named graph operations the LLM picks from) is a nice engineering pattern if we ever expose the schema explorer as a tool to an LLM directly.

### SR, NSM, EmbedKGQA (older, foundational)
- **SR paper:** "Subgraph Retrieval Enhanced Model for Multi-hop KGQA", arXiv:2202.13296 (https://arxiv.org/abs/2202.13296), ACL 2022.
- **SR approach:** A **trainable** subgraph retriever decoupled from the downstream reasoner. Path is extended by predicting at each step whether to follow each outgoing relation, using a query encoder. Outputs a relation-path-induced subgraph passed to a reasoner like NSM.
- **NSM (Neural State Machine):** GNN-based reasoner over the retrieved subgraph; iteratively updates a query state and aggregates from neighbouring entities.
- **EmbedKGQA:** Earlier baseline — uses KG embeddings to score (head, relation, ?) directly; no explicit subgraph retrieval — flat over the whole KG.
- **Transferable idea:** SR's **per-step relation classifier** is essentially a learned version of ToG's LLM-prune step. If we had training data (query → relevant SDL slice pairs), we could train such a scorer. For now, embeddings + heuristics are cheaper.

### Recent (2024-2026) path-exploration + embeddings work
- **PropRAG (Liu et al., 2025):** arXiv:2504.18070 (https://arxiv.org/abs/2504.18070), EMNLP 2025.
  - **LLM-free beam search** over a *proposition* graph (propositions are richer than triples).
  - Initialise beam with top-B propositions by query-similarity. At each iteration: extend paths via shared/synonymous entities + occasional "jump" propositions (top-3 query-relevant ones, to escape local optima). Score paths by *average embedding similarity* of constituent propositions for preliminary ranking, then re-rank top candidates by concatenated text similarity. Keep top **B = 4** paths. Stop at max length **3 hops** or no further expansions.
  - 2-10× faster than ToG; SOTA zero-shot Recall@5 on 2Wiki, HotpotQA, MuSiQue.
  - **Highly transferable**: replace "proposition" with "field/edge" and you have an off-the-shelf algorithm for our problem.
- **Path-Constrained Retrieval (PCR, Nov 2025):** arXiv:2511.18313 (https://arxiv.org/abs/2511.18313).
  - Restricts vector search to nodes **reachable from an anchor node** in the KG. Combines semantic and graph-reachability scores. ~42ms overhead per query over flat vector search.
  - "Anchor node" maps very naturally to our schema entry points (`Query`, `Mutation`, `Subscription`).
  - 78% reduction in average graph distance of retrieved context vs unconstrained vector search.
- **GraphSearch / agentic deep search (Sep 2025):** arXiv:2509.22009 — dual-channel (semantic + relational) iterative agentic workflow. Mostly relevant as a confirmation that the field is moving towards multi-turn agentic exploration.
- **Path Pooling (Mar 2025):** arXiv:2503.05203 — training-free structural enhancement; uses path-level aggregation as a re-ranking step.
- **S-Path-RAG (2025):** arXiv:2603.23512 (https://arxiv.org/abs/2603.23512) — semantic-aware *shortest-path* retrieval. Useful confirmation that "score per path" + "graph-shortest-path heuristic" is a legitimate combination, but the algorithm itself is simpler than PathRAG.

## Cross-cutting patterns

1. **Always: embed query, embed graph elements, cosine-rank for seeds.** Universal. Variations: embed full query (HippoRAG 2), LLM-extracted keywords (PathRAG, LightRAG), LLM-extracted named entities (HippoRAG 1, ToG).
2. **Dual representations matter.** LightRAG (low-/high-level), HippoRAG 2 (phrase + passage), ToG-2 (graph + context docs). Every system that does it well separates the abstract from the concrete. For a schema: type names vs descriptions vs field semantics.
3. **Per-edge / per-relation scoring before per-node scoring.** ToG, SR, and PathRAG (implicitly via flow) all score edges before committing to nodes. This is more efficient than enumerating all (source × edge × target) triples.
4. **Bound exploration by *one* of:** (a) hard depth cap (ToG D=3, PropRAG length=3), (b) decay + threshold (PathRAG), (c) PPR convergence (HippoRAG), (d) LLM "enough?" judgement (ToG, GraphReader, StructGPT). The decay approach is the only one that's both algorithmic and adaptive to graph structure.
5. **Path-as-unit is winning over node-as-unit.** Older systems (EmbedKGQA, HippoRAG 1) return ranked nodes. Newer ones (PathRAG, PropRAG, ToG) return ranked paths. For SDL slicing, paths are clearly the right unit.
6. **Hub/degree handling is mostly implicit.** Only PathRAG explicitly penalises high-degree nodes (via the `1/|N(v_j)|` division in flow propagation). Others rely on cosine similarity to naturally down-rank generic hubs. For a GraphQL schema, hubs (`String`, `ID`, `Node`, `User`) are a serious problem and an explicit penalty is worth it.
7. **Disconnected answer subgraphs.** PPR-based systems handle them naturally. PCST-based (G-Retriever) does *not* — picks one component. Beam-based systems (ToG, PropRAG) handle them by virtue of having multiple beam entries. PathRAG handles them because it works per seed-pair. If our schema queries can legitimately span unrelated subtrees, avoid PCST as primary algorithm.
8. **"First hit isn't the entry point" — three distinct solutions:**
   1. **Start from known entry points** (ToG, StructGPT). Best for our case because Query/Mutation/Subscription roots are canonical.
   2. **Seed broadly and connect** (PathRAG: top-40 then connect pairs; HippoRAG: PPR from multiple seeds; G-Retriever: PCST connects top-k).
   3. **Walk backwards from the hit** (not common — only PCR's reachability constraint does this implicitly).
   - The natural fit for GraphQL is a **hybrid**: enumerate root-field entry points as forced seeds, *plus* embedding-matched seeds anywhere in the schema; then run PathRAG-style path discovery between them. This way a leaf hit doesn't become the answer — it becomes a *target* whose path back to a root is the answer.

## Algorithm patterns observed

| Pattern | Used by | Key characteristic |
|---|---|---|
| Flat top-k + connect | LightRAG, G-Retriever | One-shot expansion or global optimisation |
| Beam search (LLM-scored) | ToG, ToG-2 | High accuracy, high cost (10-20+ LLM calls) |
| Beam search (embedding-scored) | PropRAG, partial ToG-2 | LLM-free, 2-10× faster |
| Personalized PageRank | HippoRAG, HippoRAG 2 | Soft, multi-path, no depth limit |
| Resource flow propagation | PathRAG | Algorithmic, depth-adaptive via decay |
| Prize-Collecting Steiner Tree | G-Retriever | Global optimisation, single connected output |
| LLM agent with tool palette | GraphReader, StructGPT | Most flexible, slowest, hardest to reason about |
| Trained step-wise relation predictor | SR | Needs training data; otherwise good fit |
| Best-first / A* with structured cost | (No clear example in the survey) | — |

Notably, **explicit A* search** is essentially absent from the GraphRAG literature. The closest analogue is PathRAG's flow propagation (which is best-first-ish — high-resource nodes propagate first) and PCST (which is structured global optimisation). PropRAG's beam search comes closest to a classical algorithmic graph search. There's an opening here: a proper A* with a learned-or-cosine heuristic over a schema graph is unexplored territory.

## Recommendations for our GraphQL schema problem

1. **Hybrid seeding: known entry points + embedding hits.** Always include `Query.*`, `Mutation.*`, `Subscription.*` root fields as forced seeds *in addition to* the top-k embedding matches. This solves "first hit isn't the entry point" with zero algorithmic complexity, and matches how ToG/StructGPT handle it. The embedding hits then become *targets* for path discovery rather than entry points.

2. **Adopt PathRAG's flow-propagation pruning with a degree penalty.** Specifically, do **best-first expansion** from each entry-point seed, with:
   - `score(neighbour) = α · score(current) · cos(query, neighbour) / |N(current)|`
   - α ≈ 0.7 (matches PathRAG's default; also a sensible "two hops away matters less than one")
   - Early-stop when `score < θ` (threshold).
   - The `1/|N(current)|` divisor is critical because `User`, `Node`, `String` will otherwise dominate. PathRAG figured this out — borrow it directly.
   - Score paths as the mean (or geometric mean) of node scores; return top-K paths.

3. **Two-phase scoring per hop (à la ToG): score fields first, then return types.** Don't score `(currentType, field, returnType)` triples — score `(currentType, field)` first (using field name + description embeddings), keep top-N fields per type, *then* materialise the return type. This halves the work and matches how ToG and SR both do it. Beam width 3-5 per type, max depth 3-4 hops, defaults from the literature.

4. **Don't put an LLM in the inner loop.** PropRAG demonstrates that embedding-only beam search matches LLM-guided beam search on multi-hop QA at 2-10× speed. For a *semantic search* endpoint that needs to be interactive, do everything with embeddings + heuristics, and reserve any LLM call for a final "did we cover this?" sanity check (à la ToG's reasoning step), or skip the LLM entirely. This is also more honest about what "semantic search" means.

5. **Two more cheap wins:**
   - **LightRAG-style dual extraction:** parse the NL query into (a) concrete identifiers — match against type/field *names* — and (b) abstract intents — match against type/field *descriptions and docstrings*. Combine the scores.
   - **HippoRAG-style synonymy edges:** precompute embedding-similarity edges between *fields* and between *types* that don't share names but have high cosine similarity (e.g. `email` ↔ `emailAddress`, `createUser` ↔ `registerAccount`). At expansion time, treat these as soft edges with a discount factor.

6. **Considered but rejected for the main algorithm:**
   - **PCST (G-Retriever):** elegant but breaks on legitimately disconnected answer regions, and the prize/cost parameters need tuning. Worth keeping in mind as an alternative if results are too fragmented.
   - **Personalized PageRank (HippoRAG):** overkill for a schema graph (which is tiny vs. an open-domain KG). Also doesn't naturally produce *paths*, which is what an SDL slice needs to be.
   - **LLM agent (GraphReader, StructGPT, ToG):** too slow and too non-deterministic for an interactive endpoint. Could be a "deep mode" fallback if the fast path returns low-confidence results.
   - **Microsoft GraphRAG community detection:** wrong primitive entirely — schema graphs aren't community-structured.

## Citations / links

- Microsoft GraphRAG: https://arxiv.org/abs/2404.16130
- LightRAG: https://arxiv.org/abs/2410.05779 — repo https://lightrag.github.io/
- PathRAG: https://arxiv.org/abs/2502.14902 — HTML https://arxiv.org/html/2502.14902v2
- HippoRAG: https://arxiv.org/abs/2405.14831 — repo https://github.com/OSU-NLP-Group/HippoRAG
- HippoRAG 2 ("From RAG to Memory"): https://arxiv.org/abs/2502.14802
- G-Retriever: https://arxiv.org/abs/2402.07630
- Think-on-Graph (ToG v1): https://arxiv.org/abs/2307.07697
- Think-on-Graph 2 (ToG-2): https://arxiv.org/abs/2407.10805
- GraphReader: https://arxiv.org/abs/2406.14550
- StructGPT: https://arxiv.org/abs/2305.09645
- SR (Subgraph Retrieval): https://arxiv.org/abs/2202.13296
- PropRAG: https://arxiv.org/abs/2504.18070
- Path-Constrained Retrieval (PCR): https://arxiv.org/abs/2511.18313
- S-Path-RAG: https://arxiv.org/abs/2603.23512
- Path Pooling: https://arxiv.org/abs/2503.05203
- GraphSearch (agentic deep search): https://arxiv.org/abs/2509.22009
- Awesome-GraphRAG curated list: https://github.com/DEEP-PolyU/Awesome-GraphRAG
- FRAG: https://arxiv.org/abs/2501.09957
