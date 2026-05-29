# Devil's Advocate: `/graphql/schema` Slice Endpoint

The plan is a careful synthesis of three reviews. That's exactly the problem. Synthesis is consensus, and consensus dilutes the most useful signal the three reviews produced — which was *minimal's reviewer telling you to do less*. The plan listened politely and then re-introduced most of the machinery anyway, behind a banner that says "but cheaper". I'm going to push on that, hard, point by point.

---

## 1. Is the whole feature worth 1000–1200 LOC?

Let's name what this endpoint is *for*. It's not a product surface. It is the **slice strategy variant** in a case study comparing LLM token cost across discovery strategies. The other strategies — full SDL, BM25 keyword search, multi-turn introspection — are the *control group*. The case study's interesting result is the curve, not any one point on it.

Now compare:

- **The plan**: ~1000–1200 LOC, 9 new files, 4 modified, embed + vector store + warmup task + atomic snapshot + AST cache + forward BFS + frozen maps + observability headers. One demo strategy.
- **The 50-line alternative**: `MapGet("/graphql/schema", (IRequestExecutor e) => Results.Text(e.Schema.ToString()))`. One LOC of code, infinite LOC of "let the LLM figure it out".
- **The 80-line keyword alternative**: full SDL endpoint + `/graphql/schema/keywords?q=` that BM25-matches against type/field names + descriptions and returns the same SDL with non-matching root fields stripped. No embedder, no vector store, no warmup, no snapshot. The exact same closure-walk + AST-rewrite logic (the actually load-bearing part) but with a 100x cheaper retrieval. You'd ship it in an afternoon.

The case study compares *strategies*. The differentiator between "full SDL" and "slice" is **whether the slice retrieves the right roots**, not whether retrieval is semantic. BM25 over a 700-chunk schema with hand-tuned text formatting (which the plan already inherits from `SchemaIndexer`) will get the right roots for the demo's seed queries about 80–90% of the time. The interesting case-study finding might literally be "BM25 is enough" — and you can't discover that finding if you only build the semantic version.

**Both sides honestly**: the plan IS more impressive in a demo. "We embed your natural-language question and walk the schema graph" sounds better than "we grep". And the 1000-LOC investment buys you a real engineering artifact, not just a slide. But for a **case-study about token cost**, the embedder is in the dependent variable position, not the independent one. You're over-investing on the wrong axis.

**Concession**: if the demo's narrative is "look at this engineering, not just the numbers", the plan earns its keep as a *credible thing to show*. If the narrative is "here's what you should actually build", the BM25 version is the honest answer.

## 2. Sharing the embedder + vector store

The plan says "shared `IEmbeddingGenerator`, shared `VectorStore`, separate collection." It calls this a "honor the NEW index requirement without duplicating infrastructure."

Read what it actually couples:

- If `OPENAI_API_KEY` is absent, **neither** index registers. The slice endpoint falls through to disabled mode. Fine.
- If the embedder is misconfigured (wrong model, wrong dim), **both** indices break together. The "atomic snapshot swap" gives you no isolation here — the embed call fails for both.
- If you want to experiment with a *different* embedding model for the slice endpoint (smaller, faster, cheaper — exactly the kind of thing a case study on token cost would want to vary), you cannot, because they share the singleton.
- If the existing index is mid-warmup when the slice index starts warming, they contend for the same embedder's concurrency limit.

The *user said* "NEW schema index — don't reuse the existing one". The plan reads that as "new records, new collection, new snapshot." A more aggressive read: **new embedding strategy too**. If the slice endpoint should ever be tunable independently — and it should, for a case study — you want a separate embedder. At minimum a separate keyed registration. The plan doesn't even mention this.

This is a clear case of synthesis dilution. The user's intent ("separate so we can vary it independently") got compressed into a structural fact ("new collection").

## 3. Nine types for a one-page feature

Count them: `SchemaSliceEmbeddingRecord`, `SchemaSliceChunker`, `SchemaSliceIndexSnapshot`, `SchemaSliceProvider`, `SchemaSliceRewriter`, `SchemaSliceWarmupTask`, `SliceResult`, `SchemaSliceOptions`, `SchemaChunkTextBuilder`. Plus the DI extension.

Some are inevitable (Record, Rewriter, Provider). But:

- **`SchemaChunkTextBuilder`** is justified as "refactor not copy". This is a *new abstraction in `SchemaIndexer`'s tree* for the benefit of a *new caller in a different tree*. The cost is a modification to a working file, the benefit is "avoiding 80% duplication of formatting code." Hot take: a small amount of duplication in a demo project is cheaper than a shared dependency that ties two providers together. The original sin — that `SchemaIndexer` has 593 lines and ~80% of it is text formatting — should be fixed for its own sake or not at all. Conflating "fix existing code's organization" with "ship new feature" expands the PR's blast radius for no real win.
- **`SchemaSliceOptions`** with four knobs (MinRelativeScore, MaxRootFields, K, MaxQueryLength) — for a demo endpoint that no one will tune. Each knob is a place where the demo's behavior depends on an invisible value in `appsettings.json`. Hard-code them.
- **`SliceResult`** as a separate record — fine, but it exists because the endpoint wants three response headers. A `(string sdl, string mode, string[] roots, int hits)` tuple in the provider's signature is exactly as readable.
- **`SchemaSliceIndexSnapshot`** has seven fields: Fingerprint, Collection, ParsedDocument, RootTypeNames, CoordinateToParent, TypeToFields, TypeAnchors, CoordinateAnchors, ReverseMap, FrozenOptions. **Ten fields.** A class with ten fields is announcing it has at least two concerns.

Future engineer's perspective: they open the directory, see nine new files, and have to load the whole architecture into their head before they can change anything. For a demo case study. They will not love this.

## 4. Did the synthesis re-introduce what the reviews cut?

This is the most damning critique. Walk through what minimal's reviewer said to cut:

| Cut | Synthesis |
|---|---|
| `RootAnchors` denormalized on record | Moved to snapshot — but the BFS to *compute* them survived intact, just relocated |
| Hard-coded magic numbers (0.55, K=40, N≤8) | "Exposed as a config knob" — same numbers, now with a class wrapping them. This is *worse*: the magic is now distributed across `SchemaSliceOptions.cs` and harder to grep |
| Wholesale `SchemaIndexer` copy | Refactored into a shared helper — net code count is *higher* than copy-paste, just better organized |
| AST cache punted | **Re-added as `Lazy<DocumentNode>`** — see §5 below |

And from two-stage, the reviewer's criticism was "five abstractions for a feature that's off." The synthesis dropped the strategy interface but kept `ParentTypeName` indexed (for the phantom pushdown the InMemory store can't do) and the warming-state header (machinery for a state that exists for ~3 seconds on startup).

The honest read: **the synthesis kept everything that doesn't look obviously like complexity, and dropped only the things that looked obviously like complexity**. The total LOC barely moved. It's the minimal plan in a sport coat.

## 5. The `Lazy<DocumentNode>` cache is theatre

The plan says: parsing the full SDL on every `?q=` request costs 50–200ms; cache the `DocumentNode`.

But:
- The `Lazy<DocumentNode>` is initialized **the first time anyone queries**, not at warmup. Warmup completes; first request still pays the 50–200ms parse.
- On hot reload, the *new* snapshot's Lazy is fresh. First request after every reload pays again.
- The rewriter "operates on a clone" — but the existing HC `SyntaxRewriter` returns new nodes anyway, so the clone is implicit in the rewrite. The cached `DocumentNode` is **read** by the rewriter, not cloned. Fine, that's correct.
- For an experimental endpoint hit by ~5 LLM agents in a demo, the parse cost is amortized over... 5 requests per hot reload? Maybe 20?

If we cared about first-request latency we'd `_ = ParsedDocument.Value` at the end of `EnsureIndexAsync`. The plan doesn't. So the cache shifts work from "request N+1" to "request 1", and in a demo with two-digit total requests that means the cache **saves nothing measurable**.

A `Lazy<T>` field is small. But it's there as a load-bearing claim ("subsequent requests rewrite a clone") that turns out to be cosmetically true and operationally meaningless.

## 6. The 0.55 threshold "responsiveness"

Minimal's reviewer attacked 0.55 as a magic number not portable across embedding models. The plan responds: "Exposed as a config knob with default 0.55."

This is the textbook non-response. The reviewer's point was *the value is not defensible*. The plan's response is *the value is still 0.55, but we move it to a config file*. That doesn't defend the value; it shifts the burden to whoever runs the demo. In practice no one will tune it. The demo will run with 0.55, the case study will be measured against the demo, and 0.55 will be the de facto answer regardless of whether the option exists.

A real response would be: "we ran the demo schema against 20 representative queries with thresholds 0.3, 0.45, 0.55, 0.65, 0.75 and picked 0.55 because it produced the best recall/precision tradeoff at the top of the curve." The plan does not have this calibration. It has a knob.

## 7. The "for now" loophole — is v2 actually easy?

The plan §11 says v2 per-field pruning "adds a `SchemaSliceRewriter` constructor parameter and a `Dictionary<string, HashSet<string>>` argument. The record shape doesn't change." Cheerful.

Trace through what v2 actually needs:

1. **Filtered field retrieval**. To prune `User`'s fields by relevance, you need to re-search the index filtered by `ParentTypeName=User`. The plan correctly notes this is "phantom pushdown" on InMemory. So you'd retrieve all hits and post-filter. Fine, but now you're doing N+1 retrievals — once for roots, once per chosen-root's return type. K=40 each time. On a real vec store that's pushdown — on InMemory it's a full scan per type.

2. **Holding the query vector**. To re-search, you need the original `q`'s embedding. The current `SliceAsync` flow embeds, searches, folds, and forgets the embedding. v2 needs to thread it through — that's a signature change.

3. **Identity-field heuristic**. The plan's constraint #9 explicitly says Fusion schemas don't carry `@key` or `@id`. So "always keep the ID field" is **inert on this codebase**. v2 will need *some other* heuristic to keep `User.id` when `q="user email"` selects `User.email` — otherwise the LLM gets a `User` type with just an email field and no way to reference it. The plan acknowledges this in §3's two-stage discussion and then... doesn't address how v2 handles it.

4. **Connection types**. If `Query.users: UserConnection { edges { node: User } }`, per-field pruning on `UserConnection` either keeps `edges` (which forces keeping `UserEdge` and `node`) or drops everything. There's no useful intermediate. The plan's closure walk handles this transitively; per-field pruning has to special-case connection-shaped types.

The "constructor parameter" framing is *technically* true and *operationally* misleading. v2 is at least another 300–500 LOC and forces decisions the v1 plan punted. Calling it easy is the synthesis's optimistic gloss.

## 8. CORS on the observability headers

`X-Schema-Slice-Mode`, `X-Schema-Slice-Roots`, `X-Schema-Slice-Hits`. Custom response headers.

The plan says nothing about `Access-Control-Expose-Headers`. **Browser JS clients cannot read custom headers cross-origin without explicit exposure.** A future Studio-like web tool calling `/graphql/schema?q=...` from a different origin will see the body but not the headers, and the slice mode is invisible.

For a curl demo, fine. For a "drop into an LLM tool" claim, you have to add the gateway's CORS policy to expose these. The plan doesn't mention this and it's the kind of thing that bites you on stage.

Also: comma-separated list in `X-Schema-Slice-Roots` — if a root field name contains... well, it can't, GraphQL field names are `[_A-Za-z][_A-Za-z0-9]*`. OK, that's fine. But the format isn't documented anywhere; a consumer parsing it has to reverse-engineer.

Smaller point: returning the slice mode as a response header instead of in the body means LLMs (the primary consumer) cannot read it. They get the SDL and that's it. They can't tell "did I get a slice or the full schema?" except by string-length heuristics.

## 9. Nine phases for one endpoint

Phases 1–9 in §13. Each is "commit-sized". Nine commits for one experimental endpoint behind a config gate.

For comparison: shipping the entire BM25 alternative is two commits — one for the endpoint, one for the keyword indexer (which can reuse `SchemaChunkTextBuilder`'s text or just iterate `schema.Types`).

The 9-phase structure is the giveaway. It's the shape of an architecture, not the shape of a feature. The author is planning at the abstraction level of "this is a system" when it should be at the abstraction level of "this is an endpoint."

## 10. §12 weaknesses — honesty check

§12 lists 7 honest weaknesses. Let me grade them:

| # | Weakness | Honest? |
|---|---|---|
| 1 | 0.55 / K=40 are hand-tuned | **Mostly honest**, but understates: "exposed as options" doesn't make them less arbitrary |
| 2 | Closure can be large | **Honest**, but downstream impact (LLM token cost — *the case study's measurement*) isn't named |
| 3 | Mutation/Sub omitted | **Honest** and correct scope-cut |
| 4 | InMemory has no filter pushdown | **Honest**, but then why ship the indexed columns at all? "Forward compat" is doing a lot of work |
| 5 | Hot reload triggers full rebuild | **Honest** |
| 6 | No automated regression test | **Dangerously honest** — "manual smoke testing + parse-failure as safety net" is what you say when you don't want to write tests. The rewriter is the load-bearing logic. It should have snapshot tests at minimum. The plan defers them to "straightforward follow-up work" and then will never write them because the demo will be over |
| 7 | `SchemaCoordinate` as string | **Honest** but trivia |

What's elided:
- **No latency budget**. The plan claims "50–200ms parse, microseconds for vector search, negligible for filter scan." Add embed call (200–500ms to OpenAI), batched closure walk, AST rewrite. Realistic end-to-end is 500ms–1s for the first request, 300–700ms steady-state. For an LLM agent making *one* call this is fine; for any human in the loop it's slow. Not catastrophic but unmentioned.
- **No cost budget**. Each `?q=` is an OpenAI embed call. At demo-time scale, free. At anything beyond, you pay per query. Worth a sentence.
- **No security note**. The endpoint is unauthenticated and accepts arbitrary user input that gets sent to OpenAI. For a demo, fine. As shipped to a third party, a vector for cost abuse (someone hits `/graphql/schema?q=...` in a loop and burns your embedding budget). The plan should at least note this.
- **No semantic-versioning thought** for the response headers — see §8 above. Once someone codes against `X-Schema-Slice-Roots`, it's an interface.

§12 is honest about the *engineering* weaknesses it lists. It's silent about the **product** weaknesses (latency, cost, security, header contract).

---

## Verdict

**The plan should be scaled back to a smaller shape.** Specifically:

> A `/graphql/schema` endpoint that returns full SDL by default, and accepts `?q=` to return a slice computed via either (a) BM25 over the existing `SchemaChunkTextBuilder` output, or (b) the semantic path if `OPENAI_API_KEY` is present. Single provider type. No separate snapshot or warmup. No indexed-but-unused columns. No `Lazy<DocumentNode>`. No nested options class. Three or four new files. ~400 LOC.

Concretely, what I would keep from the plan:
- The endpoint wiring (`MapGet`) and the `?q` semantics
- The forward-BFS anchor computation (it's the right algorithm, computed in-memory from the live schema, no need to persist)
- The closure walk + `SyntaxRewriter` (load-bearing — the actual feature)
- The fallback-to-full-SDL behavior on every error mode (this is the most defensible design choice in the plan)

What I would cut:
- Separate vector collection, record type, indexed columns. Use the existing index — yes, that violates the user's "NEW index" instruction. **Push back on that instruction.** Their stated reason was to keep two indices separate-conceptually; a *single* provider that retrieves and slices doesn't need a separate index unless you're varying embedding strategy (which the plan doesn't do anyway).
- `Lazy<DocumentNode>` cache. Parse on every request. Demo latency is fine. Add the cache when there's a measured complaint.
- Custom options class. Hard-code the four constants in `SchemaSliceProvider`'s top.
- `SchemaChunkTextBuilder` extraction *as part of this PR*. Either copy 20 lines of text formatting and live with the duplication for the demo's lifetime, or ship the refactor as a separate PR with its own justification.
- The two indexed-but-functionally-unused columns (`ParentTypeName`, `IsRootChild`). "Forward compatible" is the same thing as "speculative".
- The atomic-snapshot-with-grace-period dispose machinery. The existing pattern in `SemanticSchemaSearchProvider` is fine to mirror, but framing it as a major architectural decision for a feature that swaps once per hot reload is overkill.

**Concession**: if the case study's narrative requires "look, we built a real semantic slice with a separate index because the architecture demands it," the plan as written is defensible — it would produce a working artifact a senior engineer would not be embarrassed by. The shape is correct; only the size is wrong.

**Where I won't budge**: the plan was reviewed by three minds that agreed to cut, and then the synthesis quietly re-added two-thirds of what got cut. That's not synthesis. That's the *plan you'd write if no one had reviewed it*, dressed up with the language of compromise. The case-study reader will see ~1100 LOC and one strategy on a curve; the engineering investment is mispriced for the analytical question being asked.

Build the BM25 version first. Measure. **Then** decide if the embedder buys you enough recall to justify the other 800 LOC. That's what an experimental endpoint *is*.
