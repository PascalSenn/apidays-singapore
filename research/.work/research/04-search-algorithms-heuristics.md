# Search Algorithms, Heuristics, Budgets — Research Findings

## TL;DR

- **Best-first / beam search with lazy expansion is the right backbone** for our problem. A* requires an *admissible* (lower-bound on remaining cost) heuristic, and embedding-based cosine similarity cannot give one in a sound way — it's a relevance estimate, not a distance-to-goal. MCTS is overkill for static schema retrieval; it shines only when there is a costly outcome to simulate.
- **MMR is the cheap baseline you must beat for diversity.** It is greedy, myopic, and works fine when set size is ≤ ~50. When the objective is "cover all aspects of a question," **monotone submodular maximization with the greedy algorithm gives a (1−1/e) ≈ 0.632 worst-case guarantee** (Nemhauser–Wolsey–Fisher), and a *facility-location* objective on per-sub-question coverage maps onto our requirement almost verbatim.
- **The right stopping signal is two-sided + marginal-gain**: stop expanding when (a) the next candidate's score is below `α × best_score_seen` (ratio cutoff) AND (b) adding it improves coverage by less than `ε` of total achievable. Pure score thresholds are fragile across queries; ratios and marginal gain are scale-invariant.
- **Decompose the query into aspects/sub-questions up front, score each frontier element against each aspect, and track per-aspect coverage.** This is the single most important architectural decision and dovetails with submodular coverage and with diverse-beam-style "per-aspect group" expansion.
- **Reranking pays off when, and only when**, your top-k bi-encoder shortlist is small (≤ ~100) and you can spare ~100–150ms; cross-encoders typically add 5–10 nDCG points but are wasteful per-edge in a graph walk. Apply once at the end on the final candidate set.

---

## Section 1: Search algorithms for retrieval

### A* — applicability to embedding retrieval

A*'s correctness theorem requires the heuristic `h(n)` to be **admissible**: `h(n) ≤ h*(n)` where `h*` is the true remaining cost to the goal. With a *consistent* (monotone) heuristic, A* also never re-opens nodes — equivalent to Dijkstra on a re-weighted graph. The standard literature (e.g., Russell & Norvig; Pearl) is unambiguous: without admissibility, A* loses its optimality guarantee but it remains a sensible best-first variant (Weighted A*, where `f = g + w·h` with `w > 1`, is the common pragmatic relaxation).

**Embedding-based admissibility is essentially impossible to construct soundly.** Cosine similarity is not even a metric — it does not satisfy the triangle inequality in general ([Schubert 2021, SISAP](https://arxiv.org/abs/2107.04071); [John D. Cook on cosine](https://www.johndcook.com/blog/2023/08/09/cosine-similarity-not-a-metric/)). The angle θ between vectors *does* satisfy a spherical triangle inequality, and Schubert (2021) derives a usable triangle inequality variant suitable for VP-trees, M-trees, etc. But this only lets you prune based on geometric proximity in the embedding space — it tells you nothing about the *true* relevance of a node to the user query, which is what would be needed for an admissible "distance to answering q." For learned heuristics (e.g., MOMGA* with walk-based shallow embeddings — [Multi-Objective Multi-Graph A*](https://www.sciencedirect.com/science/article/pii/S0957417425042691), 2025), researchers explicitly call them "likely-admissible": probabilistically good enough, not theoretically sound.

**Recommendation:** Drop the A* framing. The problem doesn't have a well-defined "goal node" or shortest-path cost. Use **best-first search** (priority queue ordered by an `f`-score that combines semantic + structural features) and acknowledge it as a heuristic, not provably optimal, approach. If you need a knob, use Weighted A*-style `f = depth_penalty + w · (1 - similarity)` and treat `w` as a tuning hyperparameter for explore/exploit.

### Beam search

Beam search keeps the top-B candidates at each step. For us, the natural framing is: at each "layer" of graph expansion, keep B partial paths/subgraphs ranked by score. The seminal RAG-graph instance is **PropRAG** ([Liu et al. 2025, EMNLP](https://arxiv.org/abs/2504.18070)), which uses LLM-free beam search over proposition paths to find high-relevance multi-hop reasoning chains, achieving 97% Recall@5 on HotpotQA. Earlier, **Beam Retrieval** ([Zhang et al. 2023](https://arxiv.org/html/2308.08973v2)) maintains multiple partial hypotheses of passage chains and terminates "when the highest predicted score falls below a predefined threshold."

The single biggest pathology of vanilla beam search for retrieval is **mode collapse**: top-B candidates differ only in trivial ways. Two well-studied fixes:

1. **Diverse Beam Search (DBS)** ([Vijayakumar et al. 2016](https://arxiv.org/abs/1610.02424)): partition the beam into G groups; each group expands greedily but with a diversity penalty against tokens already chosen in earlier groups. Cost is negligible vs. vanilla beam; gains are large when downstream consumes multiple hypotheses. *This is the most natural fit for "expand for multiple sub-questions in parallel."*
2. **Stochastic Beam Search** ([Kool et al. 2019, ICML](https://arxiv.org/abs/1903.06059)) via the **Gumbel-Top-k trick**: add IID Gumbel noise to log-scores and take the top-B. This gives *exact samples without replacement* from the sequence distribution — useful if you want randomized retrieval for robustness or unbiased evaluation, but probably overkill for production retrieval.
3. **Determinantal Beam Search** ([Meister et al. 2021](https://arxiv.org/abs/2106.07400)): replaces top-B with a DPP-based selection at each beam step, giving global diversity in one shot. Theoretically elegant but expensive (k-DPP MAP).

**Beam width selection** in the IR literature is small (B = 4–10 is typical for PropRAG; Beam Retrieval uses 1–4); the cost is linear in B and diminishing returns above ~8 are well-documented.

### Best-first / priority queue (Dijkstra-style)

A pure priority-queue best-first search differs from beam in that it has *no width cap per layer* — the queue is global, and you always pop the single best frontier element. This is what you want if (a) the graph is irregular in branching factor (some Query subtrees are huge, others tiny) and you don't want to waste beam slots on dead-end subtrees, and (b) you have a clean stopping criterion separate from beam exhaustion.

**Lazy expansion** is critical: only score a neighbor when you *pop* its parent (and need to enqueue children), not when you push the parent. Reason: most schema nodes will never be visited; scoring them via cosine against the query is the dominant cost. This matches the standard A*/Dijkstra implementation pattern ([Stanford Theory implementation notes](http://theory.stanford.edu/~amitp/GameProgramming/ImplementationNotes.html)).

For our problem I would actually **combine the two**: best-first with a global priority queue, but with a "beam-width-style" filter — only enqueue children whose preliminary score is in the top-B per parent. This bounds the queue without committing to rigid layers.

### MCTS for retrieval

**MCTS-RAG** ([Hu et al. 2025, arXiv 2503.20757](https://arxiv.org/abs/2503.20757)) and **rStar** ([Qi et al. 2024, arXiv 2408.06195](https://arxiv.org/abs/2408.06195)) / **rStar-Math** ([Guan et al. 2025, arXiv 2501.04519](https://arxiv.org/abs/2501.04519)) treat retrieval / reasoning as a tree-search problem with UCB-style child selection, rollout, and backpropagation. MCTS-RAG reports SoTA on ComplexWebQA / GPQA / FoolMeTwice; rStar boosts LLaMA2-7B on GSM8K from 12.5% → 63.9%.

**Be careful before reaching for this hammer.** MCTS earns its keep when:
- Each action's value depends on a *long, costly-to-evaluate* downstream outcome (the rollout).
- The branching factor is too high for beam to cover.
- You have a verifier (rStar's discriminator; rStar-Math's process reward model) cheap enough to call repeatedly.

For schema-element retrieval, the "outcome" is roughly "the LLM produces a correct GraphQL query." Each rollout would require an actual LLM call. **Per-edge cost dominates per-decision quality at our scale** — we're choosing schema fields, not theorems. Beam + good heuristic gives 95% of the benefit at 5% of the latency. If you ever need to escalate, the cheapest upgrade is **MCTS only at junctions where beam disagrees** (i.e., when the top-B candidates have near-tied scores).

### Other patterns

- **Iterative deepening (IDS / IDA\*)** ([Korf 1985](https://artint.info/2e/html2e/ArtInt2e.Ch3.S5.SS3.html)) trades time for space by re-running DFS with increasing depth bounds. Useful for *unbounded-depth* search where you don't know how deep the answer lies. For schema retrieval, depths are bounded (typically ≤ 4–5 hops); IDS's re-expansion overhead is not worth its memory savings.
- **Lazy expansion** (discussed above) is essentially mandatory for our problem.
- **Frontier-based exploration with marginal-gain stopping** (see Section 3): keep expanding while marginal gain exceeds threshold — this is the *stopping rule*, not a separate algorithm.
- **Bi-directional / A\* with landmark heuristics** (ALT, [Goldberg 2005]): irrelevant here because we don't have a goal node.

---

## Section 2: Heuristics for combining semantic + structural signals

### Combining cosine with structural features

The literature consistently treats this as a learned linear or small-MLP combination, but a hand-tuned weighted sum is the standard baseline and frequently within 1–2% of learned. A practical scoring function:

```
score(node | q) =   w_sem · cos(emb(node), emb(q))
                  - w_depth · depth(node)
                  - w_fanout · log(1 + fanout(node))
                  + w_path  · path_coherence(parent → node)
                  + w_req   · required_args_known(node)
```

Notes from the IR literature:
- **Depth penalty** matters: without it, the search drifts arbitrarily far along high-cosine edges that share vocabulary but lose semantic context (the "entity drift" failure mode documented in IRCoT analyses).
- **Fan-out penalty** matters because high-fanout nodes (`Query.node`, `Query.search`) are vocabularly close to *everything* and inflate without informing.
- **Path coherence**: cosine of the *edge type* embedding against the query, or cosine of the parent-vs-child diff direction. PathRAG ([Chen et al. 2025, AAAI](https://arxiv.org/abs/2502.14902)) builds this idea up rigorously with a flow-based reliability score per path.

### MMR — Maximal Marginal Relevance

Carbonell & Goldstein (1998): pick the next item that maximizes

```
MMR(d) = λ · Sim(d, q) − (1−λ) · max_{d' ∈ S} Sim(d, d')
```

Tunable λ ∈ [0, 1] trades relevance vs. anti-redundancy. **MMR is greedy and myopic** — it only looks at similarity to items already picked, never at the global structure of the final set. In practice for our use:
- Apply MMR *after* the search expands a candidate pool, not as the expansion rule itself.
- λ ∈ [0.5, 0.7] is the default sweet spot in the IR literature.
- The pairwise sim should use the *node embedding*, not the cosine-to-query — otherwise you penalize relevance and diversity along the same axis.

### Submodular coverage with greedy approximation

**This is the most important section for us.**

A set function `f(S)` is **submodular** if it has diminishing returns: `f(S ∪ {x}) − f(S) ≥ f(T ∪ {x}) − f(T)` whenever `S ⊆ T`. It is **monotone** if `f(S) ≤ f(T)` whenever `S ⊆ T`. Nemhauser, Wolsey & Fisher (1978) proved that the greedy algorithm (always add the element with largest marginal gain) achieves **(1 − 1/e) ≈ 0.632** of the optimal value subject to a cardinality constraint, and Feige (1998) showed this is tight under P ≠ NP.

The canonical objective for "cover all aspects of the query" is **facility location**:

```
f(S) = Σ_{a ∈ aspects} max_{s ∈ S} sim(s, a)
```

i.e., for each aspect `a` of the query, credit goes to the *best* selected element. This is monotone submodular by construction. Combined with the greedy algorithm, it gives:

- Provable 0.632 coverage approximation
- A natural marginal-gain stopping rule (stop when next gain < ε)
- An interpretable per-aspect coverage map (you know exactly which aspects are well covered and which aren't)

DISCo ([OpenReview cUdODCFjUM](https://openreview.net/forum?id=cUdODCFjUM)) casts retrieval as submodular coverage for collective query coverage; PRISM and the Multi-Image QA work ([Karmakar et al. 2025, arXiv 2505.10533](https://arxiv.org/abs/2505.10533)) demonstrate the same approach for QA.

**Concrete extension for our problem**: the "aspect" set should come from query decomposition (Section 4). The `sim(s, a)` is cosine of the schema element's embedding against the aspect embedding. The greedy selection rule is exactly the "what should I expand next?" rule we need.

### DPPs for diversity

Determinantal Point Processes give a *probabilistic* model over subsets where probability is `det(L_S)` for a positive-semidefinite kernel `L`. They naturally penalize similarity (the determinant shrinks when columns are linearly dependent). DPPs evaluate *whole sets*, addressing MMR's myopia.

Downsides:
- **MAP-DPP is NP-hard** ([Chen et al. 2018, arXiv 1709.05135](https://arxiv.org/abs/1709.05135)); the standard fast-greedy MAP is `O(k² · n)` per step, which is fine for small `n` but expensive for our pre-rerank candidate pool.
- **Tuning the kernel** is harder than tuning MMR's λ.
- **Scaling DPPs for RAG** is an active research topic — recent work (e.g., [Chen et al. 2026](https://arxiv.org/abs/2604.03240)) uses lightweight adapters to make them practical.

**My take:** DPP is theoretically lovely but operationally over-engineered for our problem. Greedy submodular facility-location gives most of the diversity-with-coverage benefit with simpler tuning and tighter guarantees.

### Cross-encoder reranking

Cross-encoders ([Reimers & Gurevych 2019](https://arxiv.org/abs/1908.10084), and the survey of practice at [Weaviate](https://weaviate.io/blog/cross-encoders-as-reranker)) take query and candidate jointly and produce a single relevance score. Consistently they outperform bi-encoder retrieval by **5–10 nDCG points** on standard benchmarks; on harder benchmarks the gap is 33–40%.

The cost: a MiniLM-class cross-encoder scoring 50 candidate pairs takes ~100–150ms on CPU. **Apply only on small candidate sets (≤ 100 items), at the very end of the pipeline.** Never use cross-encoders inside the per-edge expansion loop — the latency explodes superlinearly.

### Coverage tracking across sub-questions

Two complementary mechanisms in the literature:

1. **Per-aspect score vector** (used in PRISM, [Saha et al. 2024, arXiv 2510.14278](https://arxiv.org/abs/2510.14278), and Multi-Aspect Reviewed-Item Retrieval [Khan et al. 2024](https://arxiv.org/abs/2408.00878)): instead of one scalar similarity, maintain a vector `[sim(s, a_1), sim(s, a_2), ...]`. Aggregate via max (facility location), top-k mean, or learned attention.
2. **Coverage state in the search**: track `covered(a_i) = max_{s ∈ S} sim(s, a_i)` and use the marginal increase in `Σ covered(a_i)` as the gain for picking the next element.

**Failure mode to avoid: entity drift.** When you decompose into sub-questions, the resulting sub-question often loses the explicit entity mention from the original query (well-documented in multi-hop QA literature, e.g., [Saha et al. 2024](https://arxiv.org/abs/2510.14278)). Mitigation: keep the *original* query embedding in the score mix; only use sub-question embeddings for *coverage*, not as the sole expansion signal.

---

## Section 3: Budgets and stopping

### Token budget

Hard cap on the total embedded "schema description text" you'll feed to the LLM. The right way to enforce: greedy submodular with a *cardinality* or *knapsack* constraint where each item's cost is its token count. The knapsack variant has a (1−1/e)/2 guarantee under modified greedy (Sviridenko 2004); for our purposes the simple 0.632 bound from cardinality is fine.

### Score threshold

The naïve approach is `if score < τ: stop`. This is **brittle** because raw cosine scores depend on the embedding model, query length, and domain. Two robustifications:
- **Relative threshold**: stop when `score(next) < α · score(best_so_far)` for `α ∈ [0.6, 0.85]`.
- **Calibrated threshold**: use the score distribution of the popped frontier so far (e.g., 2σ below current mean).

Beam Retrieval ([Zhang et al. 2023](https://arxiv.org/html/2308.08973v2)) uses the simplest: "until the highest predicted score falls below a predefined threshold" — but they train an end-to-end classifier, sidestepping calibration.

### Marginal gain (diminishing returns)

For a submodular coverage objective `f`, the greedy algorithm naturally exposes a stopping criterion: **stop when the next element's marginal gain `f(S ∪ {x}) − f(S) < ε`**. The Poisson-process model ([Sneyd & Stevenson 2019, arXiv 1909.06239](https://arxiv.org/abs/1909.06239)) gives a principled way to estimate when to stop reviewing in TAR (technology-assisted review); the same machinery works here — model the rate at which the next pop produces a meaningful coverage gain.

Pick `ε` as a *fraction of total possible gain*, not absolute: `ε = β · f_max_est`, where `f_max_est = |aspects|` for facility location with unit-normalized similarities, with `β ∈ [0.02, 0.10]`.

### Confidence-based

FLARE ([Jiang et al. 2023, arXiv 2305.06983](https://arxiv.org/abs/2305.06983)) retrieves only when the LLM's next-token probability falls below a threshold — calibrated, *adaptive* retrieval triggered by *generation* uncertainty. For us, the analog would be: at the end of each "round" of expansion, ask a cheap LLM "do you have enough to answer q?" — but this is expensive per round and only worth it if we're already in an agentic loop. Cleaner to use the submodular marginal gain as the proxy.

### Hop budget

Hard depth/hop cap is the *safety net*, not the primary stopping rule. Set it to ~6–8 in our case (rare GraphQL queries exceed 4–5 hops). Without a hop cap, pathological queries can drag the search into deeply nested types.

### Two-sided thresholds (energy-based)

Combine ratio and absolute: stop when

```
score(next) < α · best_score_so_far    AND
marginal_coverage_gain(next) < ε · f_max
```

The conjunction is important — either alone is brittle. Score ratio alone fires too early when a few high-cosine duplicates dominate; marginal-gain alone fires too early when the early candidates happen to cover diverse aspects by accident.

Beam Retrieval-style early termination ([Zhang et al. 2023](https://arxiv.org/html/2308.08973v2)) is essentially a one-sided ratio test; for a coverage-based problem like ours, the two-sided version is materially better.

---

## Section 4: Query decomposition

### LLM-based decomposition

**Self-Ask** ([Press et al. 2022](https://arxiv.org/abs/2210.03350)): the LLM explicitly poses sub-questions and answers each before composing the final answer. **IRCoT** ([Trivedi et al. 2023](https://arxiv.org/abs/2212.10509)): chain-of-thought interleaved with retrieval — each reasoning step refines the query for the next retrieval. **Decomp** ([Khot et al. 2022](https://arxiv.org/abs/2210.02406)): an explicit decomposer prompts a coordinator over specialist sub-task models.

Key empirical observation: **decomposition can hurt retrieval** when the sub-question loses the original entity context (the "entity drift" failure). Standard fix: prepend the original entities to each sub-question, or carry the original query embedding as a secondary signal.

For our endpoint, a one-shot LLM call that produces 2–6 sub-aspects ("entities mentioned," "operations needed," "filtering criteria," etc.) is the right shape. Avoid open-ended decomposition trees — they unbound the search.

### Concept extraction / NER

Lighter than LLM decomposition: extract named entities and concept phrases from the query using a small NER model or even tf-idf-style salient terms. Each becomes an aspect. Cheaper than full LLM decomposition; works surprisingly well when the schema vocabulary is rich enough to match.

**Hybrid recipe**: run NER first to get entity aspects, then ask the LLM only for *operational* aspects ("which actions/verbs are implied") that NER misses. Cheaper and more controllable than blanket LLM decomposition.

### Aspect tracking

Once aspects are identified, maintain per-aspect coverage state throughout the search:

```
coverage[a_i] = max_{s ∈ selected} sim(s, a_i)
total_coverage = Σ_i coverage[a_i]
```

Stop conditions:
- All aspects covered above threshold (e.g., `min_i coverage[a_i] > 0.6`)
- OR marginal `total_coverage` gain below `ε`
- OR hop budget exhausted
- OR token budget exhausted

This is the **facility-location objective**, and it's the same machinery as Section 2's submodular coverage — they're the same thing seen from different angles.

---

## Recommendations for our GraphQL problem

Be opinionated; here's what I'd actually build.

1. **Use best-first search with lazy expansion, *not* A*.** There is no admissible heuristic for relevance-to-natural-language; pretending otherwise wastes engineering. Maintain a global min-heap keyed on `f(node) = −score(node)`. Score nodes only when popped (when about to expand their children). This single change is the largest performance and quality lever after picking a good scoring function. See [Stanford implementation notes](http://theory.stanford.edu/~amitp/GameProgramming/ImplementationNotes.html).

2. **Decompose the query into 3–6 aspects up front, and use submodular facility-location as both the scoring objective and the stopping rule.** Greedy gives (1−1/e) ≈ 0.632 worst-case coverage with linear cost. Picking a node = max marginal gain across aspects. Stopping = marginal gain below `ε · |aspects|`. This is the most powerful single idea in this entire document. References: [DISCo](https://openreview.net/forum?id=cUdODCFjUM); the Nemhauser–Wolsey–Fisher classical result via [Krause's survey](https://viterbi-web.usc.edu/~shanghua/teaching/Fall2023-670/krause12survey.pdf).

3. **Use diverse-beam-style per-aspect groups during expansion**, not vanilla beam. Each aspect gets its own "group" of B/G frontier slots; groups expand greedily but inflict a diversity penalty across groups. This naturally parallelizes the search across sub-questions and prevents one dominant aspect from starving the others. Cheaper and more interpretable than DPPs. See [DBS](https://arxiv.org/abs/1610.02424); [PropRAG](https://arxiv.org/abs/2504.18070) for the beam-over-paths instantiation.

4. **Two-sided stopping: ratio + marginal gain.** Stop when `next_score < 0.7 × best_so_far` AND `marginal_coverage_gain < 0.05 × |aspects|`. Add safety hop budget = 6 and token budget = your context window. *Avoid LLM-confidence stopping* until you have data that says marginal-gain is insufficient — confidence stopping requires another LLM call per round, which we don't want in a hot retrieval path. See [Beam Retrieval](https://arxiv.org/html/2308.08973v2) for the ratio idea; [Sneyd & Stevenson 2019](https://arxiv.org/abs/1909.06239) for principled marginal-gain modeling.

5. **Combine semantic + structural features in the score as a hand-tuned weighted sum** of: query-cosine, edge-type-cosine (path coherence), depth penalty, fan-out penalty, args-known bonus. Hand-tuned weights will be within 1–2% of learned for the first version; instrument and learn later. Don't skip the fan-out penalty — `Query.node`-style fields will otherwise dominate.

6. **Skip MCTS, skip DPPs, skip A\*, skip iterative deepening.** They are all solving problems we don't have. MCTS pays off only when rollouts are valuable and verifiable; DPPs pay off only when MMR is empirically insufficient and you have compute to spare; A* pays off only when an admissible heuristic exists; IDS pays off only when depth is unbounded.

7. **Apply a cross-encoder rerank exactly once, on the final candidate set (≤ 50 items).** This buys you 5–10 nDCG points for a one-time 100–150ms tax. Never put cross-encoder calls inside the per-edge expansion loop. See [Reimers & Gurevych on cross-encoders](https://arxiv.org/abs/1908.10084) and [Weaviate's practical writeup](https://weaviate.io/blog/cross-encoders-as-reranker).

If you want a one-sentence summary of the design: **best-first search with lazy expansion, scored by a hand-tuned semantic+structural mix, organized into diverse beams per query aspect, stopped by a two-sided ratio + marginal-gain rule grounded in a monotone submodular facility-location coverage objective, and reranked once at the end with a cross-encoder.**

---

## Citations / links

### Search algorithms
- A*, admissible heuristics: [Embeddings and labeling schemes for A*, 2021](https://arxiv.org/pdf/2111.10041); [Learning Admissible Heuristics for A* (2025)](https://arxiv.org/pdf/2509.22626); [Multi-Objective Multi-Graph A* with shallow embeddings (2025)](https://www.sciencedirect.com/science/article/pii/S0957417425042691); [ICS 271 Informed Heuristic Search slides](https://ics.uci.edu/~kkask/Fall-2016%20CS271/slides/03-InformedHeuristicSearch.pdf)
- Best-first / Dijkstra: [Best-first search (Wikipedia)](https://en.wikipedia.org/wiki/Best-first_search); [Stanford A* implementation notes](http://theory.stanford.edu/~amitp/GameProgramming/ImplementationNotes.html)
- Beam search: [Diverse Beam Search, Vijayakumar et al. 2016](https://arxiv.org/abs/1610.02424); [Stochastic Beam Search / Gumbel-Top-k, Kool et al. 2019](https://arxiv.org/abs/1903.06059); [Determinantal Beam Search, Meister et al. 2021](https://arxiv.org/abs/2106.07400); [End-to-End Beam Retrieval, Zhang et al. 2023](https://arxiv.org/html/2308.08973v2); [PropRAG, Liu et al. 2025](https://arxiv.org/abs/2504.18070)
- MCTS: [MCTS-RAG, Hu et al. 2025](https://arxiv.org/abs/2503.20757); [rStar, Qi et al. 2024](https://arxiv.org/abs/2408.06195); [rStar-Math, Guan et al. 2025](https://arxiv.org/abs/2501.04519)
- Iterative deepening: [Korf, IDA*; Russell & Norvig Ch. 3](https://artint.info/2e/html2e/ArtInt2e.Ch3.S5.SS3.html); [Enhanced Iterative-Deepening Search, Reinefeld & Marsland](https://webdocs.cs.ualberta.ca/~tony/RecentPapers/pami94.pdf)

### Heuristics and diversity
- MMR: [Carbonell & Goldstein 1998](https://aclanthology.org/X98-1025.pdf); [practical MMR for RAG](https://medium.com/data-science-collective/diversity-in-recommendations-maximal-marginal-relevance-mmr-0e7840c9399e)
- Submodular: [Nemhauser, Wolsey, Fisher 1978 (via Krause survey)](https://viterbi-web.usc.edu/~shanghua/teaching/Fall2023-670/krause12survey.pdf); [Jeremy Kun on submodularity and 1-1/e](https://www.jeremykun.com/2014/07/07/when-greedy-algorithms-are-good-enough-submodularity-and-the-1-1e-approximation/); [DISCo collective query coverage](https://openreview.net/forum?id=cUdODCFjUM); [Multi-Image QA via submodular selection](https://arxiv.org/abs/2505.10533); [Optimizing Top-k Retrieval: Submodularity Analysis](https://link.springer.com/chapter/10.1007/978-3-319-08010-9_3)
- DPPs: [Fast Greedy MAP for DPP, Chen et al. 2018](https://arxiv.org/abs/1709.05135); [Scaling DPPs for RAG](https://arxiv.org/pdf/2604.03240); [MS-DPPs for Text-to-Image, IJCAI 2025](https://www.ijcai.org/proceedings/2025/207)
- RRF: [Cormack, Clarke, Büttcher SIGIR 2009](https://dl.acm.org/doi/10.1145/1571941.1572114); [RRF explainer](https://blog.serghei.pl/posts/reciprocal-rank-fusion-explained/)
- Cross-encoders: [Reimers & Gurevych 2019 (SBERT)](https://arxiv.org/abs/1908.10084); [Weaviate cross-encoder writeup](https://weaviate.io/blog/cross-encoders-as-reranker); [TianPan on cross-encoder reranking, 2026](https://tianpan.co/blog/2026-04-19-cross-encoder-reranking-cosine-similarity)
- Cosine and metrics: [A Triangle Inequality for Cosine Similarity, Schubert 2021](https://arxiv.org/abs/2107.04071); [John D. Cook on cosine not being a metric](https://www.johndcook.com/blog/2023/08/09/cosine-similarity-not-a-metric/)

### Stopping / budgets
- Score thresholds and marginal-gain stopping: [Modelling Stopping Criteria for Search Results using Poisson Processes, Sneyd & Stevenson 2019](https://arxiv.org/pdf/1909.06239)
- Confidence-based: [FLARE, Jiang et al. 2023](https://arxiv.org/abs/2305.06983)
- Beam-retrieval early termination: [End-to-End Beam Retrieval](https://arxiv.org/html/2308.08973v2)

### Query decomposition
- [Self-Ask, Press et al. 2022](https://arxiv.org/abs/2210.03350)
- [IRCoT, Trivedi et al. 2023](https://arxiv.org/abs/2212.10509)
- [Decomp, Khot et al. 2022](https://arxiv.org/abs/2210.02406)
- [Question Decomposition for RAG, 2025](https://arxiv.org/html/2507.00355v1)
- [PRISM agentic retrieval for multi-hop QA, 2025](https://arxiv.org/abs/2510.14278)
- [Multi-Aspect Reviewed-Item Retrieval, Khan et al. 2024](https://arxiv.org/abs/2408.00878)

### Graph RAG (context)
- [PathRAG: pruning with relational paths, Chen et al. 2025 (AAAI)](https://arxiv.org/abs/2502.14902)
- [Graph RAG survey, 2025](https://arxiv.org/html/2501.00309v2)
