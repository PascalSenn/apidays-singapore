# Text2SQL / Schema Linking — Research Findings

## TL;DR (the transferable ideas for our GraphQL slicing problem)

- **Pure cosine over individual schema items under-recalls.** Every system that depends on dense retrieval (CodeS, CRUSH4SQL, CHESS, LinkAlign) supplements it with one or more of: a cross-encoder/classifier reranker, an LLM "hallucination" bridge, query rewriting, edit-distance/BM25 over **values**, or graph-based expansion via foreign keys. Embeddings alone are universally treated as a *recall* mechanism, never as the final picker.
- **Two-stage "hallucinate → retrieve" (CRUSH4SQL) is the single most transferable trick.** Ask an LLM to produce a *minimal schema sketch* (column/table names it expects) for the question, then embed each sketched element and retrieve actual schema items per sketch — i.e. multi-query retrieval, then union. This is precisely the fix for our "allTaxis vs regionByName" entry-point problem: the user's words don't match the field name, but the LLM-imagined sketch will.
- **Recall first, then prune.** RSL-SQL, RESDSQL, CodeS, and CHESS all keep top-k generous at the retrieval stage (k=10–30 columns, k=4–6 tables) and rely on a later stage (LLM filtering, skeleton parsing, or generation itself) to discard noise. Both RSL-SQL and "The Death of Schema Linking" show that *missing* a relevant element is far worse than including irrelevant ones, especially with modern LLMs.
- **Foreign-key/graph expansion is mandatory for multi-join answers.** PURPLE uses a **Steiner tree** over the FK graph to connect classifier-selected tables; CHESS unconditionally retains PK/FK columns; SchemaGraphSQL uses pathfinding. The GraphQL analogue: once we have candidate entry points / leaf fields, expand along the GraphQL type graph (object-field and interface edges) to connect them.
- **Bidirectional / multi-round retrieval beats single-shot.** RSL-SQL (forward LLM linking ∪ backward SQL-parse), LinkAlign (multi-round semantic retrieval with query rewriting), AutoLink (agent-driven iterative expansion) all converge on: do an initial pass, generate a draft answer/SQL, look at what's referenced, expand the schema set, retry. For our problem this looks like: cosine top-k → LLM drafts a candidate query/path → extract the field set it references → expand → return SDL.

## Per-system summaries

### RESDSQL (Li et al., AAAI 2023)
- Paper: https://arxiv.org/abs/2302.05965
- **Schema linking approach**: A separate cross-encoder ranks schema items. The encoder consumes the concatenation of the question and the database's flattened schema (tables and their columns), and an auxiliary classification head produces a relevance probability for each table and each column. Tables and columns are then **sorted by score** and the most-relevant top-k are injected into the seq2seq SQL parser's encoder.
- **Relevance signal**: A learned binary classifier head over RoBERTa-large encodings. Foreign keys are not used as a retrieval signal; they're encoded as additional relation types inside the cross-encoder's attention.
- **Iterative or single-shot**: Single-shot. One forward pass produces all rankings.
- **Transferable idea**: Decoupling — do a fast cross-encoder/embedding ranking first, then a heavier reasoning model on the pruned subset. The cross-encoder injects the *most relevant* fields, not the *only* fields; the seq2seq decoder still has the ability to ignore noise. Direct analogue: top-k by cosine, then let an LLM (or the slicing algorithm) keep/drop.

### DIN-SQL (Pourreza & Rafiei, NeurIPS 2023)
- Paper: https://arxiv.org/abs/2304.11015 / OpenReview: https://openreview.net/pdf?id=p53QDxSIc5
- **Schema linking approach**: Pure LLM prompting. A single GPT-4 call with a 10-shot chain-of-thought prompt drawn from Spider training data. The prompt template asks "For each mention of a column name in the question, find the corresponding columns and tables; also extract candidate values." Output is a structured list of (table, column, value) triples.
- **Relevance signal**: Pure in-context reasoning. No embeddings, no classifier.
- **Iterative or single-shot**: Single-shot, but downstream modules (classification → generation → self-correction) can implicitly recover from missed links.
- **"First match isn't right" handling**: Relies on the LLM's lexical/semantic alignment in CoT — works for Spider-scale schemas (a few dozen columns) but degrades sharply as schemas grow (DFIN-SQL paper reports 68.3% of failures at scale come from schema-linking errors in DIN-SQL).
- **Transferable idea**: When the schema fits in context, an LLM's chain-of-thought *is* a usable schema-linker. But it does not scale, which is exactly why we need a retrieval pre-filter for GraphQL schemas with thousands of types/fields.

### CodeS (Li et al., SIGMOD 2024)
- Paper: https://arxiv.org/abs/2402.16347
- **Schema linking approach**: Two-stage. (1) A trained neural **schema-item classifier** predicts relevance for every table and column, given the question. Encoding includes column name, data type, comments (natural-language descriptions), 2 representative sample values (`SELECT DISTINCT col LIMIT 2`), and PK/FK flags. (2) A **value retriever** ("coarse-to-fine") indexes cell values with BM25, then refines with longest-common-substring. Top-k₁=6 tables, top-k₂=10 columns/table (supervised); 5/6 in few-shot.
- **Relevance signal**: Classifier logits for schema items; BM25+LCS for values.
- **Iterative or single-shot**: Single-shot.
- **Foreign-key handling**: FK relations are flattened into the prompt as `T1.c1 = T2.c2` strings and the classifier sees them, but no explicit graph expansion.
- **Transferable idea**: Encode much more than a name — include type, description, and a few sample values. For GraphQL: a field's embedding text should include the field name, its parent type, the field's `description`, the return type, and possibly a representative argument set. Sample *values* equivalent in GraphQL is harder, but enum members and union member type names are the analogue.

### DAIL-SQL (Gao et al., VLDB 2024)
- Paper: https://arxiv.org/abs/2308.15363 (repo: https://github.com/BeachWang/DAIL-SQL)
- **Schema linking approach**: DAIL-SQL is *not* primarily a schema-linking method — it focuses on demonstration/example selection for in-context learning. It uses **masked question similarity** plus **SQL skeleton similarity** to pick few-shot examples. Schema is fed in compact `CREATE TABLE` form with all tables/columns; it relies on the LLM to do schema linking implicitly.
- **Relevance signal**: Sentence-embedding cosine over masked questions (entity-tokens replaced with `<mask>`), plus SQL skeleton string similarity.
- **Iterative or single-shot**: Single-shot.
- **Transferable idea — limited but useful**: The *masked-question* trick — replace user-specific entities with placeholders before embedding — is a way to compute "structural" similarity rather than "lexical" similarity. For our problem, if we maintain a corpus of past queries with their resolved SDL slices, we could retrieve few-shot demonstrations of "questions that mapped to these field paths" using masked-question similarity.

### C3-SQL (Dong et al., 2023)
- Paper: https://arxiv.org/abs/2307.07306
- **Schema linking approach**: Two prompts with self-consistency. (1) Table-recall prompt: ChatGPT ranks tables; sampled 10 times, the most frequent top-4 are kept. (2) Column-recall prompt: per kept table, ChatGPT ranks columns; 10 samples, top-5 most frequent retained.
- **Relevance signal**: Pure LLM ranking with self-consistency voting; no embeddings.
- **Iterative or single-shot**: Single-shot with sampling-vote (10× per stage).
- **Transferable idea**: **Self-consistency over ranking.** When asking an LLM "is field X relevant to question Q?", run it N times and use vote frequency as the confidence. Cheap way to denoise LLM judgments without iteration.

### CHESS (Talaei et al., 2024)
- Paper: https://arxiv.org/abs/2405.16755
- **Schema linking approach**: A 3-tool pipeline in the **Schema Selector** agent: `filter_column` (per-column LLM relevance judgment, sees column name, type, description, retrieved sample values) → `select_tables` (CoT on the column-pruned schema) → `select_columns` (final narrow set, ~10 columns). PK/FK columns are **always retained**.
- **Separately**, the **Information Retriever** agent does entity/value retrieval: **LSH** for approximate-nearest-neighbour over cell values (top-10 candidates) → edit distance + OpenAI `text-embedding-3-small` reranking → smallest-edit-distance match wins. Column **descriptions** are stored in a vector DB and retrieved by semantic similarity to the question.
- **Iterative or single-shot**: Mostly single-shot for schema selection; iterative `revise` loop for SQL generation (execution feedback). Schema selection ends when column count is ~10.
- **Transferable ideas**:
  - **Hierarchical filter**: database → tables → columns is much cheaper than judging every column in one prompt.
  - **Always keep "join" elements**. In GraphQL, this maps to: always keep the connecting fields that link two object types we've selected (the path through the type graph).
  - **Separate "descriptions" vector index from "values" index**. We probably don't have values in a GraphQL schema, but field descriptions and argument descriptions could be embedded separately.

### MAC-SQL (Wang et al., COLING 2025)
- Paper: https://arxiv.org/abs/2312.11242
- **Schema linking approach**: A **Selector** agent prunes the schema (LLM-only, sees table/column names + descriptions, outputs the subset). A **Decomposer** agent breaks the question into sub-questions with CoT; a **Refiner** agent fixes SQL using execution feedback.
- **Relevance signal**: LLM judgment, no embeddings.
- **Iterative or single-shot**: Selector is single-shot; Refiner is iterative with execution-error feedback.
- **Transferable idea**: **Question decomposition before linking.** Splitting "show me taxis in Singapore by region with mean fare in 2024" into sub-questions ("taxis in region X", "mean fare aggregation", "time filter 2024") lets each sub-question retrieve independently, then union the results. For our multi-root case this is exactly the unlock — each sub-question may pick a different GraphQL root field.

### PURPLE (Ren et al., ICDE 2024)
- Paper: https://arxiv.org/abs/2403.20014
- **Schema linking approach**: A fine-tuned pre-trained LM serves as a **Table-Column Classifier**. Inputs: concatenation of NL question + table/column name (no embeddings/cosine). It outputs relevance scores; items with score above threshold τ_p become "Steiner points." Then a **Steiner Tree** is computed over the FK graph (tables = nodes, FKs = edges) to find the smallest connected subgraph containing all selected tables. This **forces** the answer schema to be join-connected even when the classifier missed a bridging table.
- **Relevance signal**: Classifier + graph completion. *Not* the embedding-based linker the brief implied — PURPLE is fine-tuned-LM + Steiner.
- **Iterative or single-shot**: Single-shot.
- **Transferable idea**: **Graph completion over FK relationships.** The Steiner-tree idea is gold for GraphQL: after we pick candidate fields/types, find the smallest sub-schema (smallest connected sub-DAG) that contains all of them plus the root entry point. The "type graph" in GraphQL is naturally a graph of object-type/field-edges; Steiner-tree finds the minimum slice that keeps everything reachable.

### Recent 2024–2025 work

#### RSL-SQL (Cao et al., NAACL 2025) — https://arxiv.org/abs/2411.00073
- **Bidirectional schema linking**: forward (LLM picks tables/columns from full schema given question) ∪ backward (generate a preliminary SQL, parse it, extract used tables/columns). Union recall = 94%, with 83% fewer columns than the full schema.
- **Insight**: a generated draft SQL is an excellent "what schema do I need" signal — better than asking the LLM directly. Transferable: have the LLM draft a *GraphQL query* given a question and a rough schema sketch, then parse the draft to extract referenced fields, and union with the cosine-retrieved set.

#### Extractive Schema Linking / ExSL (Glass et al., 2025) — https://arxiv.org/abs/2501.17174
- **Token-level classification on a decoder LLM.** Each column is delimited with special tokens « and » in the prompt; the final hidden state of those boundary tokens is fed to a linear head that predicts (relevant?, role: select/join/filter/order/group). To work around the causal-attention limitation, the question and schema are *repeated* after the column list so predictions always have full context.
- **20× faster than generative schema linking** with comparable accuracy.
- Transferable: if we ever fine-tune a small model for this, the "delimit each candidate, classify hidden state" trick is the practical recipe.

#### CRUSH4SQL (Kothyari et al., EMNLP 2023) — https://arxiv.org/abs/2311.01173
- **Schema hallucination + collective retrieval**. The LLM is asked to "imagine the minimal DB schema that could answer this question" — a fake schema of table/column names. Each *hallucinated* element is then used as a separate dense retrieval query against the **real** schema's embeddings; results are combined with a collective-retrieval scoring that ranks **sets** of schema elements, not individuals.
- This directly addresses the "first-cosine-match isn't right" problem: the user asks for "fares per district", which cosine-matches `Region.name`; but a hallucinated schema would include `Taxi.fare` AND `District.name`, each of which retrieves a *different* real element.
- **Highest-recall retrieval baseline** in 2023; superseded by LinkAlign-style multi-round on Spider 2.0 but still the standard "hallucination bridge" trick. **Most directly transferable idea in the whole literature for our problem.**

#### LinkAlign (Wang et al., EMNLP 2025) — https://arxiv.org/abs/2503.18596
- **Multi-round semantic retrieval with query rewriting.** Embed with `bge-large-en-v1.5`. After each retrieval round, an LLM "Schema Auditor" inspects the candidates, infers what's missing, and rewrites the query; results are unioned across T rounds. State-of-the-art on Spider 2.0-Lite using only open-source LLMs.
- Transferable: bounded iterative expansion (cap T = 2 or 3 rounds) with LLM-driven query rewriting is a cheap way to get from 60% recall to 95%+.

#### AutoLink (2025) — https://arxiv.org/abs/2511.17190
- Agent-driven iterative schema exploration. State-of-the-art strict-recall: 97.4% on BIRD-Dev, 91.2% on Spider 2.0-Lite. Starts with an initial candidate set, expands via embedding similarity + FK relationship patterns, terminates when (a) iteration cap reached, (b) confidence of new additions falls below threshold, or (c) no new additions improve the set.
- Confirms the recipe: **embed for initial recall → iterate with LLM-judged expansion → stop on convergence**.

#### SchemaGraphSQL (Hossain et al., 2025) — https://arxiv.org/abs/2505.18363
- **Pathfinding on the FK graph**. Zero-shot, no training. Builds the FK-edge graph and runs path-finding to find the optimal table/column join sequence. State-of-the-art on BIRD with no LLM-in-the-loop for the linking step.
- Confirms PURPLE's lesson: schema-as-graph + graph algorithms (Steiner tree, shortest path) are an excellent complement to neural/embedding signals.

#### The Death of Schema Linking? (Maamari et al., 2024) — https://arxiv.org/abs/2408.07702
- Counter-position: for top-tier LLMs (GPT-4o, Gemini 1.5 Pro), **explicit schema linking hurts** because filtering removes required elements. When the schema fits in context, "give them everything" beats filtering.
- But the GraphQL setting we care about has schemas that *don't* fit in context (thousands of types/fields), so we still need filtering — but the lesson is real: **favor recall over precision, and let the downstream LLM (or our SDL emitter) tolerate noise**.

### Lineage / foundations
- **RAT-SQL** (Wang et al., ACL 2020, https://arxiv.org/abs/1911.04942): not a retrieval system, but the canonical **relation-aware schema encoder** — represents the schema as a graph (table-column edges, FK edges) and runs relation-aware self-attention to do *implicit* schema linking inside the encoder. Includes both **name-based linking** (n-gram match between question and schema names) and **value-based linking** (a `COLUMN-VALUE` relation linking a question word to a column when the word appears as a value in that column). The "name + value linking" decomposition is the conceptual ancestor of CHESS's split between description-vector-DB and value-LSH.
- **SADGA / LGESQL** (2021–22): structure-aware GNN encoders building on RAT-SQL — interesting for completeness but not directly transferable since we're not training an encoder.

## Cross-cutting patterns

1. **Two-stage: cheap recall → expensive precision.** Almost every system pairs a fast wide-net step (classifier, embedding, BM25, LSH, or hallucinate-then-retrieve) with a slower judge step (LLM filter, ranking head, or graph completion). Nobody trusts a single cosine ranking.
2. **Multi-signal encoding of schema items.** Best results encode (name, type, description, sample values, FK membership) — not just name. CodeS and CHESS both demonstrate that adding column descriptions and 1–2 sample values materially boosts retrieval recall.
3. **Foreign-key / graph awareness.** PURPLE Steiner tree, CHESS forced PK/FK retention, SchemaGraphSQL pathfinding, RAT-SQL relation-aware attention. Connectivity beats per-element relevance for multi-join queries.
4. **Hallucination as a bridge.** CRUSH4SQL's "imagine the schema you'd need, then retrieve" pattern recurs implicitly in RSL-SQL's "generate draft SQL, parse its references" — both insert a *generative* step in the retrieval pipeline to convert the user's words into schema-aligned tokens.
5. **Iterate but bound it.** Every iterative system caps rounds (LinkAlign T=2–3, AutoLink confidence threshold, CHESS revise loop with execution feedback). Nobody does open-ended search; budgets matter.
6. **Recall >> precision for the linking step.** RSL-SQL (94% recall, 83% pruning), CHESS (recall-preserving filter), Death-of-Schema-Linking (full-schema beats aggressive filtering). Missing a required element is unrecoverable; including an extra one is not.
7. **Self-consistency / voting on LLM rankings.** C3-SQL's 10× sample + frequency-vote, AutoLink's confidence thresholds — cheap denoising of probabilistic LLM judgments.

## Recommendations for our GraphQL problem

1. **Implement CRUSH4SQL-style schema hallucination.** Given the user query `q`, prompt an LLM: "Imagine the minimal GraphQL schema fragment that could answer this — give me types and fields with descriptions." Embed each hallucinated field; for each hallucinated field, retrieve top-k from the **real** schema's embedding index; union the results. This directly fixes the `allTaxis` vs `regionByName` problem because the hallucinated sketch will name *both* (or whichever is actually needed), not just whichever is closest to the user's surface phrasing. Cost: one extra LLM call per query, very cheap.

2. **Use the GraphQL type graph as a Steiner-tree / pathfinding substrate.** After we have candidate fields (some entry points, some leaf data fields), find the **smallest connected sub-DAG** (rooted at `Query`/`Mutation`/`Subscription`) that contains all of them. Treat object-types as nodes and fields-with-object-return-type as edges. PURPLE/SchemaGraphSQL show this is competitive on its own; for us it's essential just to produce *valid sliced SDL* — disconnected fields aren't a valid GraphQL document anyway. Always keep PK-equivalent fields (the `id` field on every type, plus interface implementations).

3. **Bidirectional retrieval + LLM judge (RSL-SQL pattern).** Cosine top-k → ask LLM to **draft a candidate GraphQL query** against the candidate sliced schema → parse the draft AST → union the referenced fields with the cosine set → expand once via the type graph (one hop on object-typed fields) → return SDL. This naturally handles multi-root cases because the LLM will write a query with multiple root selections if needed, and we extract them from the AST. Cap at 1 iteration to start; add a second pass only if the draft fails to type-check.

4. **Encode each schema element with name + description + parent-type + return-type + arguments.** Not just the field name. CodeS/CHESS show this is what gets descriptions to be retrievable; the GraphQL analogue of "column description" is the SDL `"""description"""` block. For enums, include all member names. For union/interface types, include member-type names — these are the only "values" we have.

## Citations / links

- RESDSQL: https://arxiv.org/abs/2302.05965
- DIN-SQL: https://arxiv.org/abs/2304.11015 · OpenReview PDF: https://openreview.net/pdf?id=p53QDxSIc5
- CodeS: https://arxiv.org/abs/2402.16347 · HTML: https://arxiv.org/html/2402.16347v1
- DAIL-SQL: https://arxiv.org/abs/2308.15363 · Repo: https://github.com/BeachWang/DAIL-SQL
- C3-SQL: https://arxiv.org/abs/2307.07306 · ar5iv: https://ar5iv.labs.arxiv.org/html/2307.07306
- CHESS: https://arxiv.org/abs/2405.16755 · HTML: https://arxiv.org/html/2405.16755v3
- MAC-SQL: https://arxiv.org/abs/2312.11242 · COLING'25: https://aclanthology.org/2025.coling-main.36.pdf
- PURPLE: https://arxiv.org/abs/2403.20014 · Review: https://www.themoonlight.io/en/review/purple-making-a-large-language-model-a-better-sql-writer
- RSL-SQL: https://arxiv.org/abs/2411.00073 · HTML: https://arxiv.org/html/2411.00073v2
- ExSL (Extractive Schema Linking): https://arxiv.org/abs/2501.17174
- CRUSH4SQL: https://arxiv.org/abs/2311.01173 · ACL Anthology: https://aclanthology.org/2023.emnlp-main.868/
- LinkAlign: https://arxiv.org/abs/2503.18596
- AutoLink: https://arxiv.org/abs/2511.17190
- SchemaGraphSQL: https://arxiv.org/abs/2505.18363
- The Death of Schema Linking?: https://arxiv.org/abs/2408.07702 · HTML: https://arxiv.org/html/2408.07702v2
- RAT-SQL (foundational): https://arxiv.org/abs/1911.04942 · ACL: https://aclanthology.org/2020.acl-main.677/
- Bidirectional retrieval (Oct 2025): https://arxiv.org/abs/2510.14296
- NL2SQL Handbook (continuously updated reference): https://github.com/HKUSTDial/NL2SQL_Handbook
- NL2SQL survey (Luo et al., VLDB 2025): https://www.vldb.org/pvldb/vol18/p5466-luo.pdf
