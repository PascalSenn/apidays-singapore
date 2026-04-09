# Implementation Plan: Singapore GraphQL Federation Demo

> 10 subgraphs wrapping data.gov.sg REST APIs, composed via Hot Chocolate Fusion, orchestrated by .NET Aspire.
> For talk: "GraphQL as the Execution Layer for AI Agents" — apidays Singapore, April 14-15, 2026.

---

## Architecture Overview

```
                         ┌──────────────────────┐
                         │    Aspire AppHost     │
                         │   (orchestrator)      │
                         └──────────┬───────────┘
                                    │
                    ┌───────────────┼───────────────┐
                    │               │               │
                    ▼               ▼               ▼
             ┌────────────┐  ┌──────────┐  ┌──────────────────┐
             │  Gateway   │  │ Defaults │  │   10 Subgraphs   │
             │  (Fusion)  │  │  Shared  │  │                  │
             │            │  │  Config  │  │  Weather (NEA)   │◄── OWNS Area + Region
             │ Composes   │  └──────────┘  │  AirQuality(NEA) │◄── extends Region
             │ all into   │                │  Traffic (LTA)   │◄── extends Area
             │ one schema │                │  Parking (HDB)   │◄── extends Area
             └────────────┘                │  Dengue (NEA)    │◄── extends Area
                                           │  Food (NEA/SFA)  │◄── extends Area
                                           │  Healthcare(MOH) │◄── extends Area
                                           │  Education (MOE) │◄── extends Area
                                           │  Housing (HDB)   │◄── extends Area
                                           │  Demographics    │◄── extends Area
                                           │    (SingStat)    │
                                           └──────────────────┘
```

**Key principle**: Gateway does NOT reference subgraph projects directly. Aspire handles composition via `WithGraphQLSchemaEndpoint()` and `WithGraphQLSchemaComposition()`.

---

## Entity Model

Two shared entities. Weather subgraph owns both. All other 9 subgraphs extend them.

### Area (47 Singapore neighborhoods)

**Key**: `name: String!` — human-readable, LLM-native ("Bedok", "Orchard", "Tampines")

The 2-hour weather forecast API defines these 47 areas with lat/lng centroids. This is the primary entity that agents query: `areaByName(name: "Orchard")`.

### Region (5 regions)

**Key**: `name: RegionName!` — enum: `NORTH, SOUTH, EAST, WEST, CENTRAL`

Used directly by PM2.5, PSI, and 24-hour forecast APIs. Each Area belongs to one Region. The Area→Region navigation is handled by `[BindMember]` in the Weather subgraph.

### Composed Area Type (what the agent sees)

When all 10 subgraphs compose, the gateway exposes:

```graphql
type Area {
  # From Weather (owner)
  name: String!
  latitude: Float!
  longitude: Float!
  region: Region!
  forecast: String
  nearestStation: WeatherStation

  # From Traffic
  trafficCameras: [TrafficCamera!]!
  availableTaxis: Int!
  mrtStations: [MrtStation!]!

  # From Parking
  carparks: [Carpark!]!
  carparkSummary: CarparkSummary!

  # From Dengue
  activeDengueClusters: [DengueCluster!]!
  dengueRiskLevel: DengueRiskLevel!

  # From Food
  hawkerCentres: [HawkerCentre!]!

  # From Healthcare
  clinics: [Clinic!]!
  clinicCount: Int!

  # From Education
  schools: [School!]!
  schoolCount: Int!

  # From Housing
  resaleSummary: ResaleSummary
  recentTransactions(limit: Int = 10): [ResaleTransaction!]!

  # From Demographics
  population: Population
}
```

One query, one endpoint, 10 services, exactly the fields the agent asked for.

---

## Entity Resolution Flow

```
Agent query:
  { areaByName(name: "Bedok") { forecast population { total } clinics { name } } }

Gateway plan:
  1. Route areaByName(name: "Bedok") → Weather subgraph (owner, [Lookup])
     → Returns: { name: "Bedok", forecast: "Partly Cloudy" }

  2. Entity resolve Area(name: "Bedok") → Demographics subgraph ([Lookup, Internal])
     → Returns: { population: { total: 277000 } }

  3. Entity resolve Area(name: "Bedok") → Healthcare subgraph ([Lookup, Internal])
     → Returns: { clinics: [...] }

  Steps 2 + 3 execute in parallel.
```

**Cross-entity (Area → Region → AirQuality)**: This is sequential — gateway resolves Area from Weather (gets region name), then resolves Region from AirQuality. This is inherent to the model and acceptable. Don't claim "all subgraph calls are parallel" on stage.

### C# Implementation Patterns

**Entity owner** (Weather subgraph):
```csharp
public sealed class Area
{
    public required string Name { get; init; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public required RegionName RegionName { get; init; }
    public string? Forecast { get; init; }
}

[ObjectType<Area>]
public static partial class AreaNode
{
    [BindMember(nameof(Area.RegionName))]
    public static Region GetRegion([Parent] Area area) => new(area.RegionName);
}

[QueryType]
public static partial class AreaQueries
{
    [Lookup]
    public static Area? GetAreaByName(string name, WeatherApiClient client)
        => client.GetArea(name);
}
```

**Entity reference** (all extending subgraphs):
```csharp
public sealed record Area(string Name)
{
    public IReadOnlyList<TrafficCamera> GetTrafficCameras(TrafficApiClient client)
        => client.GetCamerasForArea(Name);
}

[QueryType]
public static partial class AreaQueries
{
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
```

---

## Data Access Strategy

### Real-Time Subgraphs (Weather, AirQuality, Traffic, Parking)

HTTP client + `IMemoryCache` with TTLs:

| Subgraph | Endpoint | TTL |
|----------|----------|-----|
| Weather | 2-hour forecast | 5 min |
| Weather | 24-hour forecast | 30 min |
| Weather | 4-day forecast | 2 hours |
| Weather | Station readings | 2 min |
| AirQuality | PM2.5, PSI | 15 min |
| AirQuality | UV Index | 15 min |
| Traffic | Camera images | 1 min |
| Traffic | Taxi availability | 30 sec |
| Parking | Carpark availability | 2 min |

### Static Subgraphs (Dengue, Food, Healthcare, Education, Housing, Demographics)

**Download once to disk, serve from disk cache forever.** No background refresh. Stale data is fine for a demo.

| Subgraph | Data Source | Disk Cache File |
|----------|-------------|-----------------|
| Dengue | GeoJSON (polygon clusters) | `Data/cache/dengue-clusters.json` |
| Food | GeoJSON (hawker centres, 129 records) | `Data/cache/hawker-centres.json` |
| Healthcare | GeoJSON (1,193 clinics) | `Data/cache/clinics.json` |
| Education | CSV (337 schools) | `Data/cache/schools.json` |
| Housing | CSV (228K transactions) | `Data/cache/resale-prices.json` |
| Demographics | CSV (Census 2020) | `Data/cache/population.json` |

**Startup logic** (simple, no BackgroundService):
1. Check if `Data/cache/{file}.json` exists on disk
2. If yes → load from disk, serve immediately
3. If no → download from data.gov.sg poll-download API, parse, save to disk as JSON, serve

This means first run downloads everything, subsequent runs are instant (read from disk). The cache files can be committed to the repo for zero-download cold starts on stage.

### Rate Limits

Prod API key available (30 requests/10s). Pass via environment variable `DATAGOV_API_KEY`, sent as `X-Api-Key` header on all requests. Configure once in ServiceDefaults so all subgraphs inherit it. With disk-cached static data + in-memory cached real-time data, ongoing rate usage is minimal.

---

## Derived Fields (The Talk's Key Differentiator)

These fields DON'T exist in any REST API — the GraphQL layer computes intelligence:

| Field | Subgraph | Logic |
|-------|----------|-------|
| `hazardLevel` | AirQuality | PSI → GOOD/MODERATE/UNHEALTHY/VERY_UNHEALTHY/HAZARDOUS |
| `dominantPollutant` | AirQuality | Highest sub-index among O3, PM10, CO, SO2, NO2, PM2.5 |
| `outdoorActivitySafe` | AirQuality | `PSI < 100 AND UV < 8` |
| `dengueRiskLevel` | Dengue | Cluster case count → NONE/LOW/MODERATE/HIGH |
| `occupancyPercent` | Parking | `(total - available) / total * 100` |
| `densityDescription` | Demographics | Population → "High/Medium/Low density" |

**UV data dependency** (resolved from review): The `outdoorActivitySafe` field needs UV data from a separate endpoint. Since both PM2.5/PSI and UV are fetched by the same AirQuality subgraph's API client, inject the UV value when constructing `AirQualityReading`. The API client fetches UV alongside PM2.5/PSI and passes it through.

**Why this matters for the talk**: The REST API returns `{ "pm25_one_hourly": { "east": 12 } }` — the agent must know thresholds, compute hazard level, cross-reference UV, decide safety. That's wasted reasoning tokens. GraphQL returns `{ outdoorActivitySafe: true, hazardLevel: GOOD }`. Zero reasoning required.

---

## Geographic Mapping

**Nearest-centroid matching** — simple, fast, good enough for demo:

All 47 area centroids hardcoded (from 2-hour forecast API). For any entity with lat/lng, find nearest area by Haversine distance.

- **Precompute at build/load time** for fixed entities: cameras (90), rainfall stations (62), hawker centres (129), clinics (1,193), carparks (1,992), MRT stations (186)
- **Runtime only** for taxis: count ~1,500 taxi positions within 2km radius of area centroid per request

### Name Mappings for CSV Datasets

| Source | Key Field | Special Cases |
|--------|-----------|---------------|
| HDB Resale | `town` | CENTRAL AREA→City, KALLANG/WHAMPOA→Kallang |
| MOE Schools | `dgp_code` | CENTRAL→City, SENG KANG→Sengkang |
| Demographics | `planning_area` | Downtown Core/Outram/Rochor/Museum/Singapore River/Straits View→City |

### SVY21→WGS84 Conversion (Parking only)

HDB carpark CSV uses SVY21 coordinates. ~40 lines of Transverse Mercator reverse projection math. Well-documented algorithm, multiple C# references available. 99.8% join rate between real-time carpark IDs and static HDB data.

---

## Food Subgraph Simplification (from review)

**Drop restaurants (48MB, KML HTML parsing) and supermarkets (KML parsing).** Keep hawker centres only:
- 129 records, clean flat JSON, no parsing needed
- `NAME`, `STATUS`, `NUMBER_OF_COOKED_FOOD_STALLS`, `PHOTOURL`, lat/lng
- Same demo narrative: "5 hawker centres in Bedok" tells the story

Supermarkets and restaurants can be added as stretch goals if time permits.

---

## Project Structure

```
src/
├── AppHost/                          # .NET Aspire orchestrator
├── Gateway/                          # Fusion gateway
├── Defaults/
│   ├── ServiceDefaults/              # Health checks, resilience
│   └── SourceSchemaDefaults/         # Shared GraphQL config
└── Subgraphs/
    ├── Weather/                      # OWNS Area + Region
    │   ├── Types/
    │   │   ├── Area.cs, AreaNode.cs, AreaQueries.cs
    │   │   ├── Region.cs, RegionQueries.cs
    │   │   ├── WeatherForecast.cs, RegionForecast.cs, DayForecast.cs
    │   │   └── WeatherStation.cs
    │   ├── Services/WeatherApiClient.cs
    │   ├── Data/fallback/            # Embedded fallback JSON
    │   ├── Program.cs
    │   ├── Properties/ (Env.cs, ModuleInfo.cs)
    │   └── schema-settings.json
    ├── AirQuality/                   # EXTENDS Region
    ├── Traffic/                      # EXTENDS Area
    ├── Parking/                      # EXTENDS Area
    ├── Dengue/                       # EXTENDS Area
    ├── Food/                         # EXTENDS Area
    ├── Healthcare/                   # EXTENDS Area
    ├── Education/                    # EXTENDS Area
    ├── Housing/                      # EXTENDS Area
    └── Demographics/                 # EXTENDS Area
```

### Tech Stack

| Component | Version |
|-----------|---------|
| .NET SDK | 9.0.x |
| Hot Chocolate | 16.0.0-p.11.36 |
| Aspire | 9.2.0 |
| Nitro CLI | 16.0.0-p.11.36 |

---

## Implementation Phases

### Phase 1: Skeleton (Gateway + Weather + AirQuality)

**Goal**: Prove entity model, composition, and Aspire orchestration end-to-end.

1. Solution scaffolding: `.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `global.json`, dotnet-tools
2. ServiceDefaults + SourceSchemaDefaults projects
3. Weather subgraph — owns Area (47 areas) + Region (5 regions), 2-hour + 24-hour forecast, rainfall/station readings
4. AirQuality subgraph — extends Region, PM2.5 + PSI + UV, all derived fields
5. Gateway + AppHost
6. **Fallback data**: embed snapshot JSON in Weather + AirQuality from day 1
7. **API key**: register and configure from day 1

**Exit criteria**:
```graphql
{
  areaByName(name: "Bedok") {
    forecast
    region {
      airQuality { hazardLevel outdoorActivitySafe }
    }
  }
}
```

### Phase 2: Real-Time Subgraphs (Traffic + Parking)

1. Traffic — cameras (live images!), taxi count, MRT stations. Precompute camera→area mapping.
2. Parking — carpark availability + SVY21 conversion + HDB data join. Precompute carpark→area mapping.
3. Fallback data for both.

**Exit criteria**:
```graphql
{
  areaByName(name: "Bedok") {
    forecast
    trafficCameras { imageUrl }
    availableTaxis
    carparkSummary { availableLots occupancyPercent }
  }
}
```

### Phase 3: Semi-Static Subgraphs (Dengue + Food + Healthcare)

1. Dengue — poll-download GeoJSON, cluster proximity mapping
2. Food — hawker centres only (clean JSON, 129 records)
3. Healthcare — CHAS clinics (KML HTML parsing needed)

### Phase 4: Remaining Subgraphs (Education + Housing + Demographics)

1. Education — schools CSV, `dgp_code` → Area mapping
2. Housing — HDB resale CSV, `town` → Area mapping, price aggregation
3. Demographics — population CSV, `planning_area` → Area mapping

### Phase 5: Polish & Demo Prep

1. Verify all 10 subgraphs compose cleanly
2. Run full "wow query" — all fields, all subgraphs
3. Cache tuning — queries return within 2 seconds
4. Cold start time < 30 seconds
5. Demo pre-flight checklist (see below)

---

## Demo Script

### Progressive build-up (3 queries)

**Query 1** — Precision:
```graphql
{ areaByName(name: "Marina Parade") { forecast } }
```
> "One field. One response. Zero waste."

**Query 2** — Composability (cross-entity):
```graphql
{
  areaByName(name: "City") {
    forecast
    region { airQuality { hazardLevel outdoorActivitySafe } }
  }
}
```
> "Two subgraphs, one query. The agent doesn't know weather and air quality are different services."

**Query 3** — The Wow Moment (all 10 subgraphs):
```graphql
query AreaIntelligence {
  areaByName(name: "Bedok") {
    forecast
    nearestStation { temperature humidity rainfall }
    trafficCameras { cameraId imageUrl }
    availableTaxis
    mrtStations { name }
    carparkSummary { totalCarparks availableLots occupancyPercent }
    dengueRiskLevel
    activeDengueClusters { locality caseCount }
    hawkerCentres { name cookedFoodStalls }
    clinicCount
    schoolCount
    resaleSummary { medianPrice mostCommonFlatType }
    population { total }
    region {
      airQuality { hazardLevel dominantPollutant outdoorActivitySafe pm25 }
      uvIndex { value descriptor }
      forecast { temperatureHigh temperatureLow }
    }
  }
}
```
> "One endpoint. One query. 10 services. 8 government agencies. Real-time data. Computed intelligence. Exactly the shape the agent asked for."

### Token Comparison (for S.T.A.R. slide)

**REST**: 4+ API calls, ~8.5KB JSON, ~3,400 tokens. Agent must compute hazard levels.
**GraphQL**: 1 query, ~200 bytes response, ~80 tokens. Pre-computed intelligence.
**96% reduction.**

---

## Demo Pre-Flight Checklist

- [ ] 30 min before talk: `dotnet run --project src/AppHost`
- [ ] Aspire dashboard: all 11 services green
- [ ] Run Query 1 in Banana Cake Pop — non-null response
- [ ] Run Query 2 — cross-entity resolves correctly
- [ ] Run Query 3 — all fields populated
- [ ] If any service is red: restart just that service from Aspire dashboard
- [ ] If data.gov.sg is completely down: fallback data kicks in — verify non-null responses
- [ ] Water on stage, clicker tested, timer visible

---

## Key Decisions

| Decision | Choice | Why |
|----------|--------|-----|
| Entity key (Area) | `string` | LLM-native — agents produce "Bedok" naturally |
| Entity key (Region) | `enum` | Type-safe, self-documenting in schema |
| .NET version | 9.0 | Stable for stage demo |
| Database | None | Pure API proxy — no infrastructure needed |
| Auth | None | Demo simplicity |
| Geo mapping | Nearest-centroid | Simple, fast, sufficient |
| Food scope | Hawker centres only | Clean JSON, no KML parsing risk |
| Static data | Disk cache (download once) | No refresh needed, commit cache for instant cold start |
| Rate limiting | Prod API key (30/10s) | Comfortable headroom |
| Relay/Node interface | No | Adds complexity, not needed |
| Mutations | None | Read-only demo |
| MCP adapter | Stretch goal | Natural fit for talk thesis, but not blocking |
