# Review — Approach A: `sqlite-vec` + Persistent Fingerprinted Cache

Posture: devil's advocate. The proposal is technically literate and internally
consistent, but it makes several non-trivial bets that don't survive contact
with the codebase's stated norms or with the realities of native-binary
distribution. Below, in the order the brief requests.

---

## 1. Technical correctness

### `PARTITION KEY` is real — but the proposal mis-syntaxes it

Verified against `sqlite-vec` documentation:

```sql
create virtual table vec_documents using vec0(
  document_id integer primary key,
  user_id     integer partition key,           -- lower case, modifier-style
  contents_embedding float[1024]
);
```

The proposal writes:

```sql
CREATE VIRTUAL TABLE IF NOT EXISTS embeddings USING vec0(
    fingerprint  TEXT      PARTITION KEY,
    coordinate   TEXT      NOT NULL,
    document_text TEXT     NOT NULL,
    embedding    FLOAT[%DIMS%]
);
```

Two real issues here:

- **`coordinate TEXT NOT NULL` and `document_text TEXT` are not legal in a
  `vec0` virtual table.** `vec0` only accepts the special column kinds
  (`PRIMARY KEY`, `partition key`, `auxiliary`, vector columns). Free-form
  scalar columns must be declared as `auxiliary` (`coordinate text auxiliary`)
  or stored in a sidecar table. Approach D actually does this correctly with
  the `embedding_coordinates` sidecar; A's storage block is wrong as written.
- **The partition-key guidance from the upstream docs is "each unique
  partition value should have ~100+ vectors."** With a single live
  fingerprint at a time, the partition has the entire dataset, which is fine.
  But once the cache accumulates stale fingerprints (the proposal explicitly
  keeps multiple versions in the same file), most partitions will hold
  N=200–2000 vectors and many will be cold. Upstream warns this leads to
  "over-sharding and slower KNN queries." The defense ("PARTITION KEY on
  fingerprint is critical") becomes the failure: a 10-fingerprint history
  means 10 micro-partitions instead of one.

  A simpler design that ages-out stale fingerprints (DELETE on miss for a
  different fingerprint, or per-version table buckets like Approach C does)
  would actually use vec0 the way the maintainers intend.

### Cosine distance → score: the math is right, the bound is suspect

The mapping is:

```
score = clamp(1 - d/2, 0, 1)   # d ∈ [0, 2]
```

Upstream confirms `vec_distance_cosine` returns distance in `[0, 2]`
(identical → 0, opposite → 2). For unit vectors that's correct, and
`text-embedding-3-*` does return L2-normalized vectors. So **the formula
is mathematically accurate** for the OpenAI case. The proposal even calls
out the caveat in §11.2.

Two subtler points:

- **The proposal does not normalize vectors before insert** (only mentions
  it defensively in §11.2: "If we ever support a model that doesn't, our
  distance→score mapping breaks. Mitigation: normalize defensively before
  insert."). For a hardcoded-OpenAI design, deferring this is defensible,
  but if §11.2's mitigation is taken seriously, "we never support anything
  else" — which contradicts §0's positioning ("a separate package using
  the abstraction can come later"). Pick one.
- **`MATCH` does not necessarily use the configured `distance_metric`**
  for the score it reports as `distance`. The proposal assumes
  `WHERE embedding MATCH @qvec ORDER BY distance` returns cosine
  distance — true only if the virtual table was created with
  `distance_metric=cosine`, which the DDL in §3 does **not** specify.
  Default for `vec0` is L2. As written, the code would silently rank by
  Euclidean distance and the score normalization would produce
  garbage-but-plausible numbers. This is a real bug, not a style nit.

### Other technical assertions worth pushing on

- "`vec0` reports <1ms for [200×512]" — plausible, but no citation. For
  comparison, Approach B's "~1–3 ms SIMD scan" estimate has a defensible
  FLOPs derivation. A's headline perf number is asserted without one.
- "OpenAI batch ≈ 200ms per 100 inputs" — also plausible but the
  ecosystem scout's own number is "~100–200ms for single request,
  network-bound." For 100 inputs in one call, expect ≥250–400ms with
  network and TLS overhead on a real cloud round-trip.

---

## 2. Codebase fit

The proposal **hardcodes the OpenAI SDK** (§1.1, §9: `<PackageReference
Include="OpenAI" Version="2.7.*" />`). This is the single biggest
ideological mismatch with the rest of the platform.

Look at every other "pluggable" subsystem in ChilliCream packages: providers
are registered via `TryAddSingleton<TInterface>` and the user picks the
implementation. The default `BM25SearchProvider` registration is *itself*
the canonical example (`scout-provider.md` §3.1):

```csharp
services.TryAddSingleton<ISchemaSearchProvider>(
    static sp => new BM25SearchProvider(sp.GetRequiredService<ISchemaDefinition>()));
```

The team has already chosen the abstraction-first stance — they introduced
`ISchemaSearchProvider` precisely so users can drop in alternative
implementations. Approach A then ships a second concrete provider that bakes
in OpenAI specifically. Users who want Azure OpenAI, Ollama, vLLM, or a
self-hosted bge-large would have to write a whole new provider package, or
fork ours. That's the opposite of how the rest of the surface is designed.

Compare to Approach B/D which depend on
`Microsoft.Extensions.AI.IEmbeddingGenerator<string, Embedding<float>>` — a
real, shipped, vendor-agnostic interface that already has OpenAI / Azure /
Ollama implementations. Approach A's defense ("A separate
`HotChocolate.Types.Search.AI` package using the abstraction can come later")
is precisely the kind of "we'll abstract it later" that the rest of the
codebase has already chosen not to do.

There is also a smaller code-fit concern: the proposal adds
`InternalsVisibleTo("HotChocolate.Types.Search.OpenAI")` to share
`SchemaIndexer` (§9). That's a one-way ratchet for a provider that the team
might not even want to maintain. Approach B/C/D's "extract a small public
`SchemaCoordinateGraph` helper" is healthier code hygiene.

---

## 3. Feasibility: native binary distribution

The proposal handwaves "ship the four major RIDs" (§11.1):

```
runtimes/linux-x64/native/vec0.so
runtimes/osx-x64/native/vec0.dylib
runtimes/osx-arm64/native/vec0.dylib
runtimes/win-x64/native/vec0.dll
```

This is **insufficient** for any non-trivial deployment matrix in 2026:

| RID | Common scenario | A ships it? |
|---|---|---|
| `linux-x64` | Most server containers | yes |
| `linux-arm64` | Graviton (AWS), Ampere, Oracle Cloud, GCP Tau T2A | **no** |
| `linux-musl-x64` | Alpine images (very common .NET container base) | **no** |
| `linux-musl-arm64` | Alpine on Graviton | **no** |
| `linux-arm` | Raspberry Pi, edge devices | **no** |
| `osx-x64` | Intel Mac CI agents | yes |
| `osx-arm64` | Apple Silicon dev machines | yes |
| `win-x64` | Windows server / dev | yes |
| `win-arm64` | Windows on ARM (Snapdragon X) | **no** |
| `browser-wasm` | Blazor WASM (unlikely use case but uniform support matters) | **no** |

Concrete failure modes:
- **Apple Silicon docker host running an x64 image (Rosetta).** The `osx-arm64.dylib`
  is wrong; you'd need `linux-x64.so` running through QEMU/Rosetta. The native
  binary resolves by RID — RID is the *runtime* RID, not the host. This is the
  daily-driver setup for many Mac developers; if the image is `linux-x64`, that
  binary must work.
- **Alpine containers.** musl libc binaries are not glibc binaries; loading the
  glibc `vec0.so` on Alpine throws `dlopen` errors. This is a very common
  HotChocolate deployment target (small .NET images).
- **Graviton/Ampere AWS instances.** Major cost-saving compute; not optional
  for many shops.

The mitigation ("document the rest, expose `VecExtensionLoader` as a public
extension point") puts the user in the position of **building sqlite-vec
themselves from C source for their platform**. That's a non-starter for a
"just add this NuGet" promise.

Add to this the CI/release operational burden:
- Pulling upstream `vec0` releases on every cadence (current upstream is
  pre-1.0 with frequent breaking changes to file layouts).
- Verifying SHA hashes of binaries we redistribute.
- Signing on macOS / notarization considerations.
- Some enterprise security policies forbid third-party native code
  loading entirely.
- License audit: `vec0` is MIT, but transitively binaries may have
  conditional inclusions (e.g., AVX-512 variants).

**Verdict on feasibility:** "ship four RIDs" is wishful. The realistic
shipping matrix is closer to 8 RIDs, plus a fallback story for Alpine and
ARM-Linux variants. This is doable, but it's a year-on-year package
maintenance commitment the proposal does not acknowledge as material.

---

## 4. Cursor design

The proposal invents a 13-byte cursor format (§5):

```
[1 byte version=0x01][8 bytes queryHash][4 bytes int32 offset]
```

BM25's cursor is `base64(int32 offset)` — 4 bytes raw. The implications:

- **The ISchemaSearchProvider interface promises an opaque cursor.** Strict
  reading: this is allowed. A client cannot rely on the cursor format. So
  divergence is permissible.
- **In practice, the platform's contract is stronger than that.** The
  current implementation generates cursors that any provider would produce
  the same way (offset-based pagination). Two consumer expectations break:

  1. **Switching providers mid-session breaks pagination.** A long-lived
     session that holds an `after` cursor from a BM25 response cannot
     page forward against a freshly-switched-on OpenAI provider — the
     new provider doesn't recognize the format. The interface doesn't
     require this to work, but the operational expectation is that
     pagination survives a config-reload or DI swap, because the cursor
     is "opaque." It isn't anymore — it's opaque *and provider-coupled*.
  2. **The "cursor binds query+fingerprint" design has a worse failure
     mode than offset-only.** If a user pastes a cursor from a different
     query (per the proposal's defense, "yields a clean error instead of
     a confusing wrong-page result"), that's true — but the same error
     fires after any schema reload, because the fingerprint changed.
     With BM25, an offset cursor at least returns *some* page of *the
     new* results. With this design, every paged session terminates with
     `InvalidSearchCursorException` after any hot reload.

  The proposal acknowledges this in §5 ("cursors from a previous schema
  version error out after hot reload instead of returning stale matches"),
  framing it as a feature. It is more accurately a regression: BM25 keeps
  paginating with stale-but-bounded matches; A returns errors.

- **The 5-minute page-session cache is operationally fragile.** Real
  consumers of GraphQL pagination are AI agents that often pause 5+
  minutes between requests while reasoning. The cache-miss fallback
  re-embeds and re-runs KNN, which means the *first paginated request
  after a long pause* costs a full OpenAI round-trip — the very thing
  the cache was supposed to amortize.

A cleaner contract: keep BM25's 4-byte offset cursor. Re-rank on every
page (cheap on the SQLite side, expensive only on query embedding, which
you can solve with a tiny LRU on `(query → vector)`).

---

## 5. Failure-mode realism — `FallbackToBM25OnFailure = true` (default)

This is the worst single decision in the proposal.

Quoting §1.3:
> `FallbackToBM25OnFailure` | `bool` | `true` | Behavior on startup
> embed failure

And §7:
> if `FallbackToBM25OnFailure`, log error and degrade to BM25
> (provider field set to a BM25 instance lazily).

The user's mental model when they call
`AddOpenAIEmbeddingSearch(...)` is: "I'm enabling semantic search." If
their API key is wrong, missing, expired, rate-limited, region-locked,
or temporarily 5xx-ing at boot, what they actually get is BM25 — the
same algorithm they would have gotten without ever installing the
package. They paid the dependency cost, the deployment-matrix cost,
the native-binary cost, and they get **lexical search** in production
silently.

The proposal does flag this in §11.6:
> Even with `FallbackToBM25OnFailure=true`, a flaky startup degrades
> silently to BM25 — users may not notice their semantic search isn't
> actually semantic.

…but then keeps the default `true`. That's a contradictory stance.

Compare with the other approaches:
- **Approach B (§9)**: defaults to **Strict** (fail the executor build on
  warmup failure). Lenient is opt-in. Right answer.
- **Approach C (§9)**: "Hybrid provider always returns BM25-quality
  results or better" — by design, BM25 is one of two channels, so
  embedding failure transparently degrades to single-channel ranking.
  But there's no false advertising: the package is called "Hybrid."
- **Approach D (§9)**: warmup throws by default; `FallbackToBm25 = true`
  is an explicit opt-in.

A's default makes the package's behavior *worst when the user is least
likely to notice*. Defaults should fail loudly. Flip to
`FallbackToBM25OnFailure = false` default, and emit an `IHealthCheck`
that reports degraded state.

Also: in §7, "OpenAI failure on query embed (after successful index) →
Throw a transient exception. Do not fall back to BM25 mid-flight." — this
is the right call, and is **inconsistent** with the startup default.
Either silent fallback is acceptable or it isn't; the proposal can't have
both.

---

## 6. Compared to B (MEAI + in-memory): is native binary justified?

The math for typical schemas (N=200–2000):

| Operation | Approach A (sqlite-vec) | Approach B (SIMD scan) |
|---|---|---|
| **KNN over 200 vectors × 512 dims** | < 1 ms (asserted, no citation) | ~60 µs pure compute; ~1 ms with overhead |
| **KNN over 2000 vectors × 512 dims** | ~1 ms (extrapolated) | ~1–3 ms (B's defended estimate) |
| **End-to-end query latency** | embed query (~100 ms) + KNN (~1 ms) + SQL overhead (~1–5 ms) ≈ **102–106 ms** | embed query (~100 ms) + SIMD scan (~1–3 ms) ≈ **101–103 ms** |
| **Cold start (2000 docs, miss)** | ~1.2 s (32 batches @ 64, conc=4) + SQLite write | ~1.2 s + nothing |
| **Cold start (cache hit)** | ~10 ms | ~50 ms hydrating from SQLite if persisted, else ~1.2 s re-embed |
| **Deployment** | requires `vec0.{so,dylib,dll}` per RID | pure managed |

The headline: **for schemas under 10k coordinates, sqlite-vec's KNN
speedup is invisible inside the query latency budget** because the
OpenAI round-trip dominates by 30–100×. The native binary buys nothing
in p50/p99 search latency at typical scales.

Where it would matter:
1. **N > 100k** — but no production GraphQL schema is that big. Even
   the largest federated supergraphs the team has dealt with are
   measured in single-digit thousands of coordinates.
2. **Workloads that batch many query embeddings at once** — proposal
   defers this to v2 (§11.7).
3. **Persistent cross-process cache to skip cold-start embedding** —
   this is the *real* value, and B/D both also provide it via an
   optional SQLite store *without* the native binary.

**So the comparison reduces to:** "Approach A pays a native-binary tax
for a SQLite vector engine whose speed advantage is masked by network
latency at the scale this provider actually targets."

The proposal acknowledges some of this in §11.2 and §11.7 but draws the
wrong conclusion. The right read is: **the native dependency is not
justified by the perf delta** at the schema sizes this targets. Approach
B reaches parity with simpler tools.

---

## 7. Compared to D (two-axis): is pluggability worth what A gains?

D decouples the two genuinely-orthogonal choices (where embeddings come
from, where vectors live). A bakes both axes into one default and offers
none.

What A gains by committing:
- Smaller surface to test (one path, not a matrix).
- Direct access to OpenAI Batch API and reduced-dimension features
  without going through MEAI's lowest-common-denominator surface.
- Slightly less indirection at runtime.

What A loses:
- Azure OpenAI is the *enterprise default*. Many teams cannot legally
  call public api.openai.com. Approach A's mitigation ("`BaseAddress`
  for Azure / proxies") is incomplete — Azure OpenAI uses a different
  auth scheme (AAD bearer tokens, managed identity) that the bare
  `OpenAI` SDK doesn't natively model. Users have to write their own
  glue.
- Ollama/local models for sensitive schemas — flat-out unsupported in A
  without writing a second package.
- Custom on-prem embedding servers (bge, e5, etc.) — also unsupported.
- The MEAI ecosystem itself: telemetry adapters, caching middleware,
  observability — all already implemented against `IEmbeddingGenerator`
  and free to a D consumer; unavailable in A.

A's case here is the weakest of the four. The argument "users can write
a second provider" is technically true but every user re-implements the
same warmup/fingerprint/cache machinery — which is precisely what *this*
provider is supposed to provide.

---

## 8. Hand-waved or missing

A list of things the proposal does not address that a senior reviewer
would push back on:

1. **Token cost surprises during the first cold build of a large
   schema.** A 10k-coordinate schema with descriptions averaging 200
   chars (~50 tokens) is ~500k tokens. At the cited
   `text-embedding-3-small` rate, that's $0.01 — fine. But what about
   `text-embedding-3-large` (which the user can pick by config)? Same
   schema = ~$0.065 per cold build. Now multiply across N pods doing
   fresh builds simultaneously in a blue/green deploy without a shared
   cache… and the cost is real. No guidance, no per-pod-deduplication
   strategy, no shared-cache documentation.

2. **Multi-tenant deployments.** A single `DatabasePath` file shared
   across pods (PVC, EFS, etc.) will race during first write. §11.4
   says "Mitigation: `INSERT OR IGNORE`; document that the file is
   per-process. Recommend per-pod paths." So per-pod paths means N
   pods do N independent cold builds at N times the embedding cost.
   Per-shared-path means SQLite WAL across NFS, which is *officially
   broken* per SQLite docs. There's no good answer here in A; D and B
   at least have an explicit "store is an interface, plug something
   network-backed" escape hatch.

3. **Retry semantics during the initial cold build.** §7 says "5
   retries per batch, batches that exhaust retries fail the whole
   build." That's correct for consistency but means a single bad batch
   in a 32-batch cold build aborts the entire run after consuming the
   embedding cost of all prior batches. Those embeddings are *not*
   written until the build completes (§4 "Build is abandoned"). The
   user pays for N-1 successful batches and gets nothing. A partial
   commit model would be safer; or, write per-batch and re-resume on
   restart (the fingerprint and per-row keys make this trivial).

4. **Cancellation during build.** §7: "Build is abandoned; previous
   `_active` (or null) remains." Same problem — embedding work done
   so far is thrown away. For long-running cold builds with shaky
   networks (= every k8s pod startup), this means many futile retries.
   The fingerprint+per-coordinate-key design *already supports*
   resumability; the implementation chooses not to use it.

5. **Secret rotation.** API key rotation is not addressed. The
   `EmbeddingClient` is constructed once (presumably from `Options.ApiKey`
   at registration time). On rotation, the operator restarts the pod —
   but by then the next OpenAI call will fail until the new key is in
   `IConfiguration`. There is no `IOptionsMonitor<OpenAIEmbeddingSearchOptions>`
   wiring, no `IConfigurationChangeToken` consumption. A production
   deployment expects rotating secrets without restart.

6. **Telemetry / observability.** §7 lists structured log events, but
   no `Activity`/`OpenTelemetry` trace. Embedding round-trips and KNN
   queries should both be observable as spans. The MEAI-based
   approaches inherit this for free from the abstraction.

7. **Index disposal during hot reload (§8).** "Old index → Dispose
   after grace" — but the SQLite connection it holds is in a connection
   pool. Disposing the index doesn't reclaim a connection from a pool;
   it returns it. The grace-period design is fine in principle, but
   the bookkeeping is not described and the pool ownership is unclear.

8. **`EmbeddingClient` injection point (§1.3).** Listed as a test hook,
   but `OpenAI.Embeddings.EmbeddingClient` is a `sealed` class in the
   official SDK (verify: `EmbeddingClient` is sealed in v2.x). You
   cannot easily mock it. Tests have to subclass `ClientPipeline`
   transport — a much heavier mock. The "test injection point"
   advertised is not as clean as the proposal implies.

9. **Schema fingerprint stability across HotChocolate versions** is
   acknowledged in §11.3 but the consequence ("all caches rebuild on
   first run after upgrade") in a fleet-of-pods environment is not
   really benign — it means a `dotnet outdated` bump triggers a
   fleet-wide warmup storm. Same root cause as (2).

10. **No mention of `IDirectiveDefinition` indexing semantics.** BM25
    explicitly excludes directives ("no fetch path"). A copies this
    decision without justifying it for embeddings — but a user
    *searching* the schema might reasonably want to find `@cost` or
    a custom `@auth` directive. The blanket "skip directives" is
    inherited without rethinking.

---

## Verdict

### Keep
- **Schema fingerprinting via `SchemaFormatter` + `XxHash64`.** Sound, simple,
  matches what `FileSystemFusionConfigurationProvider` already does for hot
  reload.
- **Warmup-task driven build (§5, §8) instead of lazy-on-first-call.** Right
  call for embedding-based work. All four approaches converge on this.
- **`IRequestExecutorWarmupTask` with `ApplyOnlyOnStartup=false` for hot
  reload.** Correct integration point.
- **Score normalization formula `clamp(1 - d/2, 0, 1)`** is mathematically
  correct *if* the table is created with `distance_metric=cosine`. Keep,
  but fix the DDL.
- **In-memory `pathsToRoot` rebuilt from `ISchemaDefinition`** — right;
  storing it on disk would be a coupling hazard.
- **Documented PII / data-residency concern (§11.9).** Real, called out
  explicitly. Good.

### Must change
- **The `vec0` DDL.** `coordinate TEXT NOT NULL` and `document_text TEXT`
  must be `auxiliary` columns or moved to a sidecar table. The
  `distance_metric=cosine` parameter must be set on the `vec0` table or
  the cosine→score math is wrong. **As written, the storage layer will
  not compile or will silently rank by L2.** This is a P0 fix.
- **`FallbackToBM25OnFailure` must default to `false`.** Silent
  degradation to the algorithm the user explicitly replaced is the
  textbook footgun. Add `IHealthCheck` integration and require an
  explicit opt-in to fall back.
- **Drop the 13-byte cursor format.** Match BM25's 4-byte offset cursor.
  The "hash binds cursor to query+fingerprint" defense buys a worse UX
  (hard errors on every hot reload) for a property the interface
  doesn't require. If query-mismatch detection is genuinely desirable,
  put it behind an option; don't make it the default and don't break
  cursor portability for it.
- **Add `linux-arm64` and `linux-musl-x64` to the shipped RID matrix at
  minimum.** Without them, the package is unusable for the modal modern
  .NET deployment (Alpine on Graviton). The proposal's "ship four
  RIDs" is half a serious matrix.
- **Address per-batch resumability.** A partial-commit / per-coordinate
  write model is required for production resilience. The schema
  supports it; the build loop does not.

### Fundamental flaws
- **Hardcoding the OpenAI SDK.** This is the single most consequential
  design decision in the proposal, and it cuts against how every other
  pluggable subsystem in this codebase is built. The platform already
  *has* `ISchemaSearchProvider` as the pluggability seam, but
  abstraction at *that* layer is too coarse — what users actually want
  to swap is the embedding source (Azure / Ollama / on-prem) without
  reimplementing the entire fingerprint/cache/SQLite plumbing. MEAI's
  `IEmbeddingGenerator<string, Embedding<float>>` exists precisely for
  this. Approach A reinvents the abstraction question one layer too
  high and answers it the wrong way.
- **Native-binary dependency for a perf benefit that doesn't exist at
  this scale.** At N ≤ 10k, the OpenAI round-trip dominates total
  latency by 30–100×. `sqlite-vec` saves microseconds inside a budget
  that is bounded by 100ms of network. Approach B's
  pure-managed SIMD scan reaches near-parity for this regime with zero
  deployment risk. The native binary is a year-on-year maintenance
  burden the proposal under-acknowledges; the perf payoff is
  effectively zero for the schemas this provider targets.

If we are picking one of A/B/C/D and grading them on (a) fit with the
existing codebase's design language, (b) deployment risk, (c) actual
perf gains at realistic schema scale, and (d) failure-mode safety —
**Approach A is the weakest of the four** by all four criteria. The
parts of it worth salvaging (fingerprint, warmup, score math) all
appear in B and D with safer defaults.

Recommend: take A's storage/fingerprint design ideas, drop the
hardcoded-OpenAI provider, drop the native sqlite-vec dependency for
v1, ship something architecturally closer to B (MEAI generator +
in-memory SIMD scan, optional SQLite persistence as a sister package).
Revisit sqlite-vec when (a) Microsoft's official NuGet ships, and (b)
a real workload appears where N > 50k coordinates and the SIMD scan
becomes a measurable bottleneck.
