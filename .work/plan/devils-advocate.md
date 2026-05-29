# Devil's Advocate — The Case Against the Semantic Provider Plan

I have read `research.md`, `scout-provider.md`, and `draft-plan.md`. This document is one-sided on purpose: it argues the plan is wrong, root-and-branch. Nits omitted. If even half of this lands, the team should stop and pick a different shape.

---

## 1. The premise is wrong: this provider should not exist

Re-read research.md §5. The "natural-language" example — *"How do I look up a user by their email address?"* — already returns `Query.userByEmail` at score 1.0. **With BM25. Today.** Stop-words have near-zero IDF; camelCase tokenization shreds field names into `user`, `by`, `email`; the description carries the rest. The motivating gap in the draft plan's §0 ("BM25 only matches surface tokens") is overstated to the point of being false on the actual reference example shippping in the codebase.

What does the new provider buy us?
- A real synonym match: `"mail"` → `"email"`, `"client"` → `"user"`. That's it. That's the entire delta.
- In exchange:
  - **~100ms per query** dominated by an OpenAI round-trip (the plan admits this in §12).
  - **A hard external network dependency on the introspection surface.** AI agents will hit `__search` constantly. Every call now traverses the public internet to api.openai.com. Every outage at OpenAI now causes introspection failure on every HotChocolate gateway that opted in.
  - **Money.** Trivial per call, real at scale. The plan's optimistic $0.0000002/query becomes $200/day at 1B queries — but more importantly it's *unpredictable cost coupled to a feature most users want to be free*.
  - **A cold-start that crashes the executor** (§7, default `ThrowAndFailExecutor`).
  - **2000+ lines of code, four projects, native binary distribution, hot-reload atomic swap machinery, cursor versioning**, to chase a synonym-match capability that 95% of schema introspection traffic doesn't need.

The user *asked* for this. That doesn't make it the right product decision. A good engineering team pushes back when the cost/benefit is upside-down. The right v1 deliverable is a single-page docs section titled *"Why we don't ship a default embedding provider, and a 50-line sample if you want one"*. Not a four-package, multi-phase release.

## 2. MEAI/VectorData lock-in is a strategic mistake

The plan bets the entire architecture on `Microsoft.Extensions.AI` (`IEmbeddingGenerator<string,Embedding<float>>`) and `Microsoft.Extensions.VectorData` (`VectorStoreCollection<TKey,TRecord>`). §3.2 even leans on the "1.0 in mid-2025" line as a reassurance.

A 1.0 from Microsoft on an *abstraction layer* is not reassurance. It is the warning sign. Recent precedent:

- `IDistributedCache` shipped, became orphaned, churned providers.
- The original `IHostingEnvironment` → `IWebHostEnvironment` split.
- `System.Data.Common` providers semantics.
- Semantic Kernel itself — the SQLite connector lives under `Microsoft.SemanticKernel.Connectors.SqliteVec` *right now* and the plan in §14 admits the namespace is mid-rename to `Microsoft.Extensions.VectorData.SqliteVec`. The package the plan depends on for production cannot agree on its own name in the same release cycle.
- The `[VectorStoreKey]` attribute model is a known wart; community discussion is already pushing for source generators and DTO-less APIs.

Approach A's "use the raw OpenAI SDK" was the conservative call. The OpenAI SDK is stable, the Azure OpenAI SDK is stable, both have years of versioning discipline. If MEAI/VectorData shifts shape — and it will, multiple times before 2.0 — the entire `SemanticSchemaSearchProvider` rewrites itself. Worse: every user customer who picked `.UseOpenAI()` is locked to ChilliCream's MEAI version pin and cannot upgrade independently.

**The pragmatic call: target one concrete pair (OpenAI + Sqlite) with their first-party SDKs, ship in two files, revisit abstractions in v2 when the dust settles.** Approach A had this right and the synthesis threw it out for "future pluggability" the user did not ask for.

## 3. Three packages (four with Fusion) is package proliferation

`HotChocolate.Types.Search.Semantic` + `.OpenAI` + `.Sqlite` + `Fusion.Search.Semantic`. Plus matching test projects. Plus a sample. Plus docs. Plus seven RIDs of native binaries. For a single opt-in feature.

The justification in §10 — *"a user picking Ollama doesn't pay for OpenAI dep"* — is a hypothetical user. The user who actually asked for this said **OpenAI + SQLite**. The plan optimizes the package graph for the user who doesn't exist yet at the cost of every user who does:

- Four NuGet feeds to discover, version-pin, and security-scan.
- Four sets of release notes to coordinate.
- Four CI matrices.
- Four sets of breaking-change windows.
- The classic "I added one package and got 200KB of deps for an embedding provider I configured statically" complaint.

Compare BM25: **one provider, one file, in `HotChocolate.Types`.** That is the bar.

If we ship this, the right shape is *one* package `HotChocolate.Types.Search.Semantic.OpenAI.Sqlite` that does exactly what the user asked, and the Fusion symmetry is a 30-line file in `HotChocolate.Fusion.Execution`. Generalize later, only if real demand materializes.

## 4. `ThrowAndFailExecutor` as the default warmup mode is hostile

§3.3 default: `WarmupFailureMode = ThrowAndFailExecutor`. §7 spells it out: *"the executor never becomes live. Subsequent reload re-attempts."*

Imagine the on-call story. 3am, OpenAI has a 5xx wobble (this happens monthly), every HotChocolate gateway with this feature enabled fails to start, health checks fail, Kubernetes restarts pods in a crash loop, no GraphQL traffic flows at all. **For an introspection feature.** Not for queries. Not for mutations. For `__search`.

The plan's own §7 admits the alternative (`DegradeToBM25WithLoudWarning`) only "with an audible failure signal", and refuses to default to it. This is correctness theater dressed up as principle. The right defaults are:

1. **Do not warm up by default.** Build the index lazily on first `__search` query, same as BM25.
2. **If embedding fails on first query, return empty results and log loudly.** This is exactly what BM25 does today when no provider is registered (research.md §4: *"the fields don't exist on Query at all"*) — and the world doesn't end.
3. **Provide an explicit opt-in `RequireSemanticReady = true` for users who genuinely want fail-fast at startup.**

Approach A was correctly flagged as a footgun for *silent* BM25 fallback. The fix is not "throw harder at boot." The fix is "this is an opt-in introspection helper, not a critical-path dependency, treat it that way."

## 5. `TopRelative` as the default score normalization is wrong

§6 argues for `TopRelative` to "match BM25 contract." That argument is backwards.

The reason `min_score` exists is so AI agents can set a relevance threshold and reject low-quality matches. With `TopRelative`, the top hit *always* scores 1.0 — even when it's irrelevant garbage. An agent asking *"penguin migration"* against an e-commerce schema will get `Product.name` at score 1.0 because it's the least-bad match. The `min_score = 0.7` filter does nothing.

Cosine similarity is bounded `[-1, 1]` and *meaningfully absolute* — 0.85 means "very close in the model's semantic space," consistently across queries and schemas. **That is exactly what AI agents need.** Approach B was right about this and the synthesis threw it out for "BM25 parity" — i.e., for legacy compatibility with a default provider users are deliberately replacing.

Users who flip from BM25 to semantic *want different semantics*. If they wanted BM25's behavior, they wouldn't flip. Defaulting to mimicry of the thing they're replacing is choosing the wrong constituency.

**Right default: `CosineAbsolute`.** Document the difference. Let users opt into `TopRelative` for compat. The new feature's defaults should reflect the new feature's strengths.

## 6. 13-byte versioned cursor is over-engineering

BM25 ships a 4-byte cursor (base64 of int32 offset, research.md §3). The plan's cursor: `1B version || 8B queryHash || 4B offset`, with `XxHash64(fingerprint || model || dims || query || minScore || normalizationMode)`.

What does that buy?
- "Stale detection" — i.e., the cursor errors out if you change query, model, or hot-reload the schema.

What does it cost?
- A new user-facing failure mode (`InvalidSearchCursorException`) where **BM25 silently returns a different page**. An AI agent walking pagination across a hot-reload now gets a hard error mid-traversal instead of a slightly-different next page.
- A new versioning surface — `v1` cursors break on `v2` deploys.
- Three extra fields in the hash that the user does not know about, cannot reason about, and cannot recover from.

The defense in §3.2 — *"after hot reload the fingerprint changes → hash changes → cursor errors out, which is the right behavior"* — is asserting, not arguing. Why is hard-error the right behavior? Agents pagination loops will choke. The BM25 behavior of "you get the next page in whatever the index now is" is *more useful*, not less.

**Right cursor: 4-byte offset, parity with BM25.** If a user's pagination crosses a hot reload, they get slightly off results, same as BM25. Document the edge case. Don't invent a failure mode.

## 7. Persistent fingerprinted SQLite cache is engineering for cents

§12: cold-start cost $0.00004. A server that restarts daily saves $0.015/year by caching. A server that restarts hourly saves $0.35/year. The fingerprint+SQLite cache machinery — schema fingerprinting via `SchemaFormatter`, the `v1:` versioning, retention policies, partition keys per `(model, dims)`, sidecar tables, the `Vacuum()` ops surface, corrupt-file recovery (`SQLITE_CORRUPT` → rename → retry), bucket cleanup — is **hundreds of lines of code and an entire operational surface** to save *cents*.

And cold start is 250ms-12s, not minutes. Users are not waiting on it; it runs before the executor goes live. Modern containers pay 5-30s of cold start regardless from .NET JIT, ASP.NET boot, DB connection pools. Adding 250ms is not a UX problem worth solving with persistent state.

**Right approach: ephemeral in-memory store, rebuild on every executor start.** Zero disk I/O, zero corruption recovery, zero retention policy, zero schema versioning. The cost is $5/year for the most aggressive workloads. The savings are *one whole engineer-week* of complexity. Approach B was right; B got dismissed for the wrong reason ("inverts user's explicit ask"). The user asked for "SQLite to store" — they almost certainly meant "don't keep refetching" and didn't realize ephemeral memory is equivalent for any sane fingerprint.

## 8. The hybrid (RRF) approach was the right synthesis and got dismissed

Schema introspection traffic is **dominated by exact-name lookups**. AI agents query `__search("User.email")`, `__search("OrderStatus.PENDING")`, `__search("createUser")`. These are not natural-language queries. They are coordinate-shaped queries that BM25 with camelCase tokenization absolutely *crushes* — and that pure embeddings will systematically rank worse than BM25 because cosine similarity between embedded coordinate strings is noisy compared to exact lexical hit.

Approach C (BM25 + embedding rerank with RRF) understood this. The dismissal in §2 — *"first-stage truncation can hide synonym hits"* — is true and irrelevant: top-50 BM25 candidates almost always include the right answer; the embedding model reranks them. *"Latency dominated by OpenAI round-trip anyway"* is also true and *also* an argument **for** hybrid, not against: if you're paying the 100ms regardless, paying it on top of BM25's free signal is strictly better than paying it as the only signal.

**For schema introspection specifically, pure embedding is the wrong tool.** A hybrid that uses BM25 for the strong lexical signal (exact coordinate match, camelCase tokens) and embeddings only for the synonym tail is *actually better* than either alone. The synthesis threw away the most defensible architecture in the option set.

## 9. `vec0` native binary distribution is operationally untenable

§10–§11 propose seven RIDs of `vec0.{so,dylib,dll}`. Set aside whether seven is enough (it isn't — `linux-arm64-musl` for Alpine on Graviton, Apple Silicon under Rosetta, FIPS-compliant Windows builds, RHEL UBI with stricter SELinux). The deeper problems:

- **Unsigned native binaries fail every modern container scan.** Trivy, Snyk, Grype, Wiz — all of them flag unsigned `.so`/`.dll` shipped via NuGet. Enterprise customers will simply not be able to deploy this.
- **The vec0 project is one contributor.** SQLite-vec is Alex Garcia's solo work — phenomenal work, but a supply-chain concentration risk that a Microsoft-or-ChilliCream framework cannot reasonably take on as a default native dependency.
- **`runtimes/{rid}/native/` distribution via NuGet is a well-known operational footgun.** Single-file publish breaks it. Trimming breaks it. AOT publish breaks it. Self-contained deployment with `--runtime linux-musl-x64` quietly skips it. Each of these is a real support ticket and each has been seen on `Microsoft.Data.SqlClient` for years.
- **Loader path collisions.** If a user's app already loads a different `vec0.so` (e.g., they use sqlite-vec elsewhere with a different version), the loader picks one and the other silently breaks.

§11's "expose `VecExtensionLoader.RegisterCustomBinary(string path)`" admits this is an escape hatch — that's the team telling on themselves. If you need an escape hatch for the binary distribution, **the binary should not be in the default path at all.**

The right answer is approach B: **managed-only cosine similarity scan**. For schemas up to ~10k coordinates (covers OneGraph's 64k member count after dedup), a SIMD scan over `Memory<float>` is sub-millisecond. No native binary. No vec0. No RID matrix. No signing problem. No scanner alerts. No single-maintainer dependency. The plan dismisses this in §2 ("misjudges schema size") — but the dismissal cites OneGraph having 64k *members*, not 64k *coordinates after indexing rules*. The indexer skips introspection types, skips directives, dedupes — 64k members becomes well under 10k indexed documents. SIMD scan is fine.

## 10. Other things a pragmatic reviewer would say

- **The `[VectorStoreKey]` attribute pattern requires reflection at startup**, which AOT-trims poorly. The plan claims AOT support via "InMemory store for tests + AOT" but the actual production path (SqliteVec) is not AOT-safe in any meaningful way. Saying "AOT" anywhere in this plan is misleading.
- **`SchemaFormatter.FormatAsString` is not free for large supergraphs.** For OneGraph-scale, formatting the schema to string for fingerprinting is hundreds of ms — which the plan does *every warmup, including hot reload*. The fingerprint should be computed by hashing structural metadata directly, not by formatting-then-hashing.
- **`InternalsVisibleTo("HotChocolate.Types.Search.Semantic")` is fine until it isn't.** §9 hand-waves "ChilliCream maintainers might prefer a public seam." That's a non-trivial design conversation that should happen *before* the plan is approved, not after. If maintainers insist on a public seam, the package layout shifts.
- **The plan has no story for `__definitions` performance.** Look at the BM25 path: `Schema.TryGetMember` is O(1). The new provider inherits this for free *because it shares the interface*, but the plan never says so explicitly — and it's the single thing that protects the introspection surface from the OpenAI dependency. This needs to be load-bearing in the design, not implicit.
- **No rate limiting / circuit breaker on the embedding generator.** A flood of distinct `__search` queries against a noisy schema can blow through OpenAI quota in minutes. The plan never mentions Polly, no circuit breaker, no token-bucket. That's a P1 issue, not a "v2" concern.
- **The fake embedding generator in `P1`** ("deterministic hash → vector") is fine for cursor and warmup tests but cannot exercise the actual retrieval quality the feature exists to deliver. Tests will pass; users will still get bad results. There is no plan for retrieval-quality eval, no golden dataset, no measurement of whether this actually beats BM25 on the use cases that motivated it.
- **No mention of multi-tenancy isolation at the OpenAI key level.** §7 says "each executor has its own provider singleton" — fine — but multiple tenants in one host share the same API key, the same quota, the same rate limits. One noisy tenant blocks all others. Defensible v2, but not even called out.

---

## If I had to redirect this team, I would…

Kill the four-package architecture. Ship one thing, by hand, behind a clearly-labeled opt-in:

1. **Don't ship a default semantic provider.** Document the feature gap, document the cost-of-ownership math, and publish a **single-file 200-line sample** that a user can copy into their app: OpenAI SDK direct + `Microsoft.Data.Sqlite` (no `vec0`, managed cosine scan) + ephemeral in-memory index + lazy-on-first-query (no warmup task) + 4-byte BM25-parity cursor + `CosineAbsolute` scoring + no MEAI, no VectorData, no abstractions. About 200 lines, zero new packages, zero native binaries.

2. **If a real ChilliCream-supported package is unavoidable**, make it one package — `HotChocolate.Types.Search.Semantic.OpenAI` — with `Microsoft.Data.Sqlite` as the *only* storage backend and zero native dependencies. Use a managed cosine scan over `Memory<float>` blobs stored in a regular SQLite table. No `vec0`. No RID matrix.

3. **For the schema-introspection use case specifically, reconsider hybrid.** If the team is going to invest engineer-months in this, RRF over `BM25SearchProvider` + embeddings is provably better than embeddings-alone for coordinate-shaped queries — which are the dominant traffic pattern.

4. **Defaults reflect the new feature's strengths, not legacy compat:** lazy build, no warmup-fail-executor, `CosineAbsolute` scoring, BM25-parity cursor, empty-results-on-failure (loud log).

5. **Cut MEAI/VectorData entirely from v1.** Use the OpenAI SDK directly. Revisit pluggability in v2 when the abstractions stabilize and *users actually ask for Ollama*.

The current plan is a 400-line architecture document for a feature that should be a 200-line sample. The cost is months of engineering, four packages, native binary distribution, hot-reload atomic-swap machinery, and a permanent maintenance tax — to ship a synonym-matching tweak on top of an introspection system that already handles the motivating example. **The right call is to do dramatically less.**
