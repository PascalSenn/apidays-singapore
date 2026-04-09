# Devil's Advocate Review: Singapore GraphQL Federation Demo

> Reviewer: Senior Architect / Devil's Advocate
> Date: 2026-04-05
> Talk date: 2026-04-14 (9 days out)

---

## 1. Technical Correctness

### 1.1 Entity Ownership Model

**Verdict: Sound, with one concern.**

The plan correctly identifies Weather as the natural owner of both `Area` and `Region`. The `[Lookup]` / `[Lookup, Internal]` pattern is used correctly throughout: the owner defines the full entity class with a public `[Lookup]`, and extending subgraphs use a lightweight `record` with `[Lookup, Internal]`.

**ISSUE: Area→Region navigation via `[BindMember]` may cause composition conflicts.**

- Severity: **Major**
- Problem: The Weather subgraph defines `Area.RegionName` as a property, then uses `[BindMember(nameof(Area.RegionName))]` on `AreaNode.GetRegion()` to replace it with a `Region` entity reference. This is correct Fusion pattern. However, the composed schema shows `region: Region!` on `Area` — meaning whenever *any* subgraph resolves an Area entity, the gateway must route to Weather to resolve the `region` field before it can route to AirQuality for `airQuality`. This creates a sequential dependency chain: `Area → (Weather for region) → (AirQuality for airQuality)`. This is not *wrong*, but it means cross-entity queries (`area → region → airQuality`) always have 3 hops, never 2.
- Fix: This is inherent to the entity model and acceptable for a demo. Just be aware of it when discussing query planning on stage — don't claim "all subgraph calls are parallel" because the region navigation forces sequential resolution.

### 1.2 Resolver Pattern for Extending Subgraphs

**Verdict: Correct.**

The pattern of `[Lookup, Internal] public static Area? GetAreaByName(string name) => new(name);` is the canonical way to create a reference entity in Fusion. The record type with methods that resolve additional data (e.g., `GetTrafficCameras`) is clean. HC's source generator will wire these up correctly.

### 1.3 `outdoorActivitySafe` Requires Cross-Field Data

- Severity: **Major**
- Problem: The plan defines `outdoorActivitySafe` as `PsiTwentyFourHourly < 100 && UvValue < 8` on the `AirQualityReading` type. But `UvValue` comes from a separate API call (`/v1/environment/uv-index`) and is national, not regional. The plan acknowledges this ("either pass it in at construction time or fetch it from the UV cache") but doesn't resolve the design. If `AirQualityReading` is constructed per-region, how does it get the UV value? The UV is on `Region` as a sibling field (`uvIndex`), not on `AirQualityReading`.
- Fix: Inject the UV value when constructing `AirQualityReading` inside the AirQuality API client. Since both PM2.5/PSI and UV come from the same subgraph's API client, the client can fetch UV alongside PM2.5/PSI and pass the UV value into the `AirQualityReading` constructor. This is a small implementation detail but needs to be decided before coding, not discovered during coding.

### 1.4 Schema Composition Conflicts

- Severity: **Minor**
- Problem: No conflicts visible in the plan. Each extending subgraph adds uniquely-named fields to `Area`. The `Region` entity is only extended by AirQuality. No `[Shareable]` needed. This is clean.
- Note: Ensure that no two subgraphs accidentally define the same type name for different purposes. The plan avoids this — each subgraph has distinctly named types (`TrafficCamera`, `Carpark`, `DengueCluster`, etc.).

### 1.5 Enum Key for Region

- Severity: **Minor (positive)**
- The choice of `enum RegionName` for the Region key is good. It makes the composed schema self-documenting (agents see the exact valid values) and prevents string-matching bugs. Well-designed.

---

## 2. Demo Reliability

### 2.1 Rate Limiting — THE CRITICAL RISK

- Severity: **Critical**
- Problem: data.gov.sg allows 6 requests per 10 seconds without an API key. The plan has 4 real-time subgraphs (Weather, AirQuality, Traffic, Parking). Weather alone calls up to 8 endpoints. On cold start, ALL subgraphs will attempt to populate their caches simultaneously. Let's count initial requests:
  - Weather: 2-hour forecast + 24-hour forecast + 4-day forecast + 5 station APIs = 8 calls
  - AirQuality: PM2.5 + PSI + UV = 3 calls
  - Traffic: traffic-images + taxi-availability = 2 calls
  - Parking: carpark-availability = 1 call
  - Semi-static: 7 poll-download calls (Dengue, Food x3, Healthcare, Education, Housing, Demographics — but these use the v2 API which has separate rate limits)

  That's 14 real-time API calls potentially within the first few seconds. Even with caching, a cold start burst will exceed the 6/10s limit. And during the demo, if caches expire at similar times, you get another burst.

- Fix: **Get an API key.** The research mentions this is available. Alternatively:
  1. Stagger subgraph startup with delays (ugly but works)
  2. Use a shared `SemaphoreSlim`-based rate limiter in a shared HTTP handler across all subgraphs — but this is hard since subgraphs are separate processes
  3. Pre-warm caches with a startup delay: Weather starts first, waits 3s, then AirQuality, etc.
  4. Best option: use a single shared HTTP client with a delegating handler that enforces rate limits. But since each subgraph is a separate process in Aspire, they can't share state. **This means you need an API key or you need to stagger startup.**

### 2.2 API Down During Demo

- Severity: **Major**
- Problem: The plan says "return null for nullable fields, empty lists for list fields." This is correct behavior but terrible for a demo. If Weather is down, the "wow query" returns `{ forecast: null, nearestStation: null }` — it looks broken to the audience, even though it's technically correct partial resolution.
- Fix: **Pre-seed all caches with known-good data at startup.** Load a snapshot of real API responses from embedded JSON files as the initial cache state. If the live API is available, overwrite with fresh data. If not, the demo still works with slightly stale data. This is the single most important reliability improvement. The audience will never know the data is 30 minutes old, but they WILL notice null fields.

### 2.3 Cold Start Time

- Severity: **Major**
- Problem: 10 subgraphs + 1 gateway + 1 Aspire host = 12 .NET processes starting simultaneously. Each subgraph needs to:
  1. Start the ASP.NET Core host
  2. Export its schema (for Aspire composition)
  3. Load initial data (API calls or poll-downloads)
  Semi-static subgraphs need to complete their poll-download before they can serve data. The Food subgraph alone downloads 48MB of eating establishment data.
- Fix:
  1. Ensure semi-static subgraphs can serve requests (with empty data) before their background refresh completes. The `BackgroundService` pattern already handles this — the volatile fields start as empty collections.
  2. Consider NOT loading the full 39K eating establishments dataset. Filter to Grade A+B only, or limit to hawker centres + supermarkets and drop restaurants entirely. 48MB download on stage is a risk.
  3. Test the actual cold-start-to-first-query time. If it's over 30 seconds, you'll lose the audience.

### 2.4 Network Latency

- Severity: **Minor**
- The talk is IN Singapore, hitting data.gov.sg servers that are likely hosted in Singapore (or AWS ap-southeast-1). Latency should be <50ms per call. With caching, most queries will be served from memory. This is fine.

### 2.5 Codespaces vs Local

- Severity: **Minor**
- Problem: If running from GitHub Codespaces (the devcontainer exists), the API calls go from a US/EU datacenter to Singapore's API servers. This adds 200-400ms latency per uncached call. With 10 subgraphs, first-query latency could be 2-3 seconds.
- Fix: Run the demo locally on a laptop in Singapore, not from Codespaces. Or ensure all caches are warm before the first demo query.

---

## 3. Scope & Feasibility

### 3.1 Is 10 Subgraphs Too Ambitious?

- Severity: **Major**
- Problem: 10 subgraphs is impressive for the talk's narrative ("10 government agencies, one unified graph") but it's a lot of code surface. Each subgraph has: Program.cs, Types/ (2-5 files), Services/ (1-2 files), .csproj, schema-settings.json, ModuleInfo.cs, Env.cs. That's ~10 files per subgraph, ~100 files total for subgraphs alone. With 9 days to the talk, this is a high-volume implementation.
- Assessment: The subgraphs fall into categories of complexity:
  - **Simple** (1-2 days each): Demographics, Education, Healthcare — just load CSV/GeoJSON, map to area, serve. Minimal types.
  - **Medium** (2-3 days each): Housing, Food, Dengue — need data parsing (KML HTML, CSV aggregation, point-in-polygon)
  - **Complex** (3-4 days each): Weather (8 API endpoints, owns both entities), Traffic (3 data sources, runtime taxi counting), Parking (SVY21 conversion, data joining)
  - AirQuality is medium (3 endpoints + derived fields)
- Fix: **Implement in strict priority order per the phases.** If you run out of time, cut from the bottom:
  - **Must have (Phase 1)**: Weather + AirQuality + Gateway — this is the core demo
  - **Strong value (Phase 2)**: Traffic + Parking — adds real-time visual interest (camera images, taxi counts)
  - **Nice to have (Phase 3-4)**: The remaining 6. If you only get 4-6 subgraphs, the talk still works. You can say "we built 6 subgraphs for time, but the pattern scales to any number."

### 3.2 SVY21 Conversion for Parking

- Severity: **Minor**
- Problem: The SVY21→WGS84 conversion is ~40 lines of trigonometry that's easy to get wrong and hard to debug. Is carpark data worth this effort?
- Assessment: **Yes, keep it.** Carpark availability is one of the most relatable real-time data points ("how full are the carparks in Bedok right now?"). The SVY21 conversion is well-documented and can be verified against known coordinates. The occupancyPercent derived field is a good demo talking point.

### 3.3 Food Subgraph Complexity

- Severity: **Major**
- Problem: The Food subgraph has 3 data sources, two of which (supermarkets, eating establishments) require KML HTML parsing with regex. The eating establishments dataset is 48MB / 39K records. This is the highest data-engineering complexity of any subgraph, and the payoff in the demo is modest ("there are 5 hawker centres in Bedok").
- Fix: **Simplify Food to hawker centres only.** Hawker centres have clean flat JSON (129 records, well-structured). Drop supermarkets and restaurants — or add them only if time permits. The schema can still show `hawkerCentres: [HawkerCentre!]!` on Area, which is plenty for the demo narrative.

### 3.4 Semi-Static Poll-Download Loaders

- Severity: **Minor**
- The `BackgroundService` pattern with volatile fields is appropriate. It's simple, thread-safe, and handles refresh failures gracefully. No issue here.

---

## 4. Schema Design

### 4.1 Area (String Key) + Region (Enum Key)

- Severity: **None (positive)**
- This is well-designed. String keys for Area are LLM-friendly (agents naturally produce "Bedok" not "area_123"). Enum keys for Region are type-safe and self-documenting. The bidirectional navigation (Area→Region, Region→Areas) is clean.

### 4.2 Naming Conflicts

- Severity: **Minor**
- Problem: The `Area` type name is used in every extending subgraph as a record type. In Fusion, this is fine — the composition merges them by key. But during development, having 10 different `Area.cs` files (one per subgraph) could cause developer confusion.
- Fix: This is just a development ergonomic issue, not a runtime issue. Namespaces handle it. No action needed.

### 4.3 Derived Fields

- Severity: **None (positive)**
- `hazardLevel`, `outdoorActivitySafe`, `dominantPollutant`, `dengueRiskLevel`, `occupancyPercent` — these are the demo's strongest talking points. They demonstrate that GraphQL isn't just a proxy, it adds intelligence. The thresholds are well-defined and match official Singapore NEA categories. Well-designed.

### 4.4 Does the Schema Tell a Story?

- Severity: **None (positive)**
- Yes. The composed `Area` type is the centerpiece: "Tell me everything about Bedok" → one query, 10 subgraphs, weather + air quality + traffic + parking + dengue + food + healthcare + schools + housing + demographics. This is a compelling narrative for the talk. The progressive build-up (Query 1 → Query 2 → Query 3) is well-structured for a live demo.

### 4.5 Missing: Pagination / Limits

- Severity: **Minor**
- Problem: `restaurants(gradeFilter: RestaurantGrade): [Restaurant!]!` could return thousands of results for a single area. Similarly `recentTransactions(limit: Int = 10)` has a default limit, but `hawkerCentres`, `clinics`, `schools` don't.
- Fix: For a demo this is fine — the actual counts per area are reasonable (a few dozen at most for hawkers/clinics/schools). If you keep restaurants, add a default limit. But per 3.3, I recommend dropping restaurants entirely.

---

## 5. Missing Pieces

### 5.1 Fallback / Offline Data

- Severity: **Critical**
- Problem: The plan has no fallback strategy. If data.gov.sg is down or rate-limited during the talk, the demo returns nulls and empty lists. This is the #1 risk for a stage demo.
- Fix: **Embed a snapshot of real API responses as JSON resources in each subgraph.** Load them as the initial cache state. Live API calls overwrite them when available. This gives you a working demo even with zero internet. Cost: a few hundred KB of embedded JSON per subgraph. This is non-negotiable for a reliable stage demo.

### 5.2 Testing Strategy

- Severity: **Major**
- Problem: The plan has zero mention of testing. No unit tests, no integration tests, no smoke tests. For a demo, you don't need full test coverage, but you need:
  1. A way to verify each subgraph starts and serves its schema
  2. A way to verify the composed schema resolves correctly
  3. A way to verify the "wow query" returns data
- Fix: At minimum, create a `test.http` file (or Banana Cake Pop saved queries) with the demo queries. Run them before going on stage. Better: a simple integration test project that starts the AppHost and runs the three demo queries against the gateway.

### 5.3 Demo Pre-Flight Checklist

- Severity: **Major**
- Problem: No mention of how to verify the demo works before going on stage.
- Fix: Add a section to the plan:
  1. 30 minutes before talk: start AppHost
  2. Verify Aspire dashboard shows all services green
  3. Run each demo query in Banana Cake Pop
  4. Verify non-null responses
  5. If any service is red: restart just that service
  6. If data.gov.sg is completely down: fallback data kicks in (see 5.1)

### 5.4 Logging / Observability

- Severity: **Minor**
- The plan includes `AddInstrumentation()` on the gateway and `AddServiceDefaults()` with health checks. This is enough. The Aspire dashboard gives you real-time visibility into all services. No additional work needed.

### 5.5 CORS / Banana Cake Pop

- Severity: **Minor**
- Problem: If you plan to use Banana Cake Pop (embedded in HC) for the stage demo, it's served by the gateway and needs no CORS. But if you plan to use a separate tool or browser-based client, you'll need CORS configured on the gateway.
- Fix: Stick with the embedded Banana Cake Pop at `/graphql`. It's built into HC and requires no additional configuration.

---

## 6. Alternative Approaches

### 6.1 Merge Some Subgraphs?

- Assessment: **No.** The whole point of the demo is "10 subgraphs, 10 government agencies." Merging undermines the narrative. Even if some subgraphs are trivially simple (Demographics is just a CSV lookup), they demonstrate that the federation model scales with organizational boundaries. Keep all 10.

### 6.2 Pre-Cache Everything?

- Assessment: **Yes, partially.** For the semi-static subgraphs (6 of 10), the data barely changes. Pre-embed the data as JSON resources. For real-time subgraphs (4 of 10), pre-embed a recent snapshot as fallback, but still make live API calls. This gives you the "live data!" wow factor when it works, and a silent fallback when it doesn't.

### 6.3 Skip Aspire, Use Docker Compose?

- Assessment: **No.** Aspire is part of the demo value — it shows the .NET ecosystem story. The Aspire dashboard is visually impressive on stage. And the `WithGraphQLSchemaComposition()` integration is a key selling point of HC Fusion. Keep Aspire.

### 6.4 Use .NET 10 Instead of .NET 9?

- Assessment: **No.** The plan correctly targets .NET 9 for stability. .NET 10 is in preview (RC phase by April 2026) and HC 16.0.0 may have version-specific issues. Don't gamble on preview runtimes for a stage demo.

### 6.5 Add an MCP Adapter?

- Assessment: **Consider it as a follow-up, not for the initial demo.** The plan mentions it in the design decisions table. If there's time after Phase 4, exposing the gateway as an MCP server would be the ultimate demonstration of the talk's thesis — but it's not needed for the core demo. Don't let it distract from getting the 10 subgraphs working.

---

## 7. Specific Technical Nits

### 7.1 `WeatherStation.nearestStation` Resolution

- Severity: **Minor**
- Problem: The plan shows `nearestStation: WeatherStation` on `Area`, where station readings come from 5 different station APIs (temperature, humidity, rainfall, wind direction, wind speed) each with 15-62 stations. Resolving one Area's nearest station requires: (a) finding the nearest station ID by lat/lng, (b) fetching readings from up to 5 endpoints. That's potentially 5 API calls per area, though caching mitigates this.
- Fix: Fetch ALL station readings at once (using `?date=YYYY-MM-DD` which returns all stations), cache the full set, then look up the nearest station from cache. The plan's cache TTLs suggest this is the intent, but it's worth being explicit: always fetch the full station list, never individual stations.

### 7.2 `volatile` Keyword for Thread Safety

- Severity: **Minor**
- Problem: The plan uses `volatile IReadOnlyList<HawkerCentre> _hawkerCentres` for thread safety in `BackgroundService`. `volatile` ensures visibility but not atomicity of the reference swap. Since the swap is a single reference assignment (`_hawkerCentres = hawkers`), this is actually correct for this use case. But if multiple fields need to be swapped atomically (e.g., `_hawkersByArea` and `_hawkerCentres`), there's a brief window where they're inconsistent.
- Fix: For a demo, this is fine. The inconsistency window is microseconds and the consequence is "one query might see slightly different data for list vs lookup." Not worth fixing.

### 7.3 `TreatWarningsAsErrors` in Directory.Build.props

- Severity: **Minor**
- Problem: With HC 16.0.0 preview packages, there may be obsolete/experimental API warnings that will become build errors.
- Fix: The plan already includes `<NoWarn>$(NoWarn);AD0001</NoWarn>`. May need to add more suppressions as you encounter them. Not a problem if you're aware of it.

### 7.4 Port Assignments

- Severity: **None**
- The port range 5100-5119 is fine. Aspire will manage these. No conflicts expected.

---

## Summary Verdict

**The plan is solid and well-researched.** The entity model is correct, the schema design is clean, the implementation patterns follow HC Fusion conventions, and the phased approach is pragmatic. The "wow query" is genuinely compelling for a talk.

**Three changes are non-negotiable before implementation:**

1. **Embedded fallback data** (Issue 5.1): Pre-seed every subgraph's cache with a real data snapshot. Without this, one API hiccup on stage and the demo is dead. This is the #1 priority.

2. **Rate limit mitigation** (Issue 2.1): Either get a data.gov.sg API key, or implement staggered startup + a shared rate-aware HTTP delegating handler per process. Fourteen simultaneous API calls on cold start WILL hit the 6/10s limit.

3. **Simplify Food subgraph** (Issue 3.3): Drop restaurants and supermarkets. Keep hawker centres only. The KML HTML parsing and 48MB download are not worth the risk for marginal demo value.

**Two changes are strongly recommended:**

4. **Resolve the `outdoorActivitySafe` UV dependency** (Issue 1.3): Decide now how UV data flows into `AirQualityReading`. Don't discover this during implementation.

5. **Demo pre-flight checklist** (Issue 5.3): Write it into the plan. Know exactly how you verify the demo works 30 minutes before stage.

**Overall assessment: Proceed with implementation.** The plan is 90% ready. Address the three critical/non-negotiable items during Phase 1 (they're architectural decisions, not Phase 5 polish). The remaining 7 subgraphs after Phase 1 are largely mechanical — the hard design work is done.

Risk rating: **Medium** (drops to **Low** if fallback data and rate limiting are addressed in Phase 1).
