# Research: Singapore GraphQL Federation Demo

> Synthesized from 7 parallel research tracks. Individual findings in `.work/research/`.

---

## Part 1: Hot Chocolate Fusion Framework

### Architecture

Fusion is ChilliCream's GraphQL federation gateway implementing the Composite Schemas spec. The architecture:

1. **Subgraphs** — independent ASP.NET Core services, each exposing a GraphQL schema
2. **Schema Export** — each subgraph exports its schema via `dotnet run -- schema export`
3. **Composition** — `nitro fusion compose` merges schemas into a `.far` archive
4. **Gateway** — ASP.NET Core app that loads the `.far` and routes queries to subgraphs

### Key Packages (v16.0.0-p.11.36)

| Package | Purpose |
|---------|---------|
| `HotChocolate.AspNetCore` | Subgraph GraphQL server |
| `HotChocolate.AspNetCore.CommandLine` | Schema export CLI |
| `HotChocolate.Types.Analyzers` | Source generation (analyzer) |
| `HotChocolate.Fusion.AspNetCore` | Gateway |
| `HotChocolate.Fusion.Aspire` | Aspire integration (auto-composition) |

### Subgraph Pattern

Every subgraph follows this template:

```csharp
// Program.cs
var builder = WebApplication.CreateBuilder(args);
builder.AddGraphQL("SubgraphName").AddTypes();
var app = builder.Build();
app.MapGraphQL();
app.RunWithGraphQLCommands(args);
```

```csharp
// ModuleInfo.cs (optional, for source generation)
[assembly: Module("SubgraphTypes")]
```

### Entity Pattern A: Owner (defines the entity)

```csharp
// The entity class
public class Area
{
    public string Name { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}

// The lookup resolver
[QueryType]
public static partial class AreaQueries
{
    [Lookup]
    public static Area? GetAreaByName(string name) => /* resolve */;

    public static List<Area> GetAreas() => /* all areas */;
}
```

### Entity Pattern B: Reference (extends entity from another subgraph)

```csharp
// Lightweight record — only the key field(s)
public sealed record Area(string Name);

// Internal lookup — gateway-only, not in public schema
[QueryType]
public static partial class AreaQueries
{
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}

// Extension — adds fields to the entity
// The Area record can have methods that resolve additional data:
public sealed record Area(string Name)
{
    public List<TrafficCamera> GetNearbyTrafficCameras() => /* resolve */;
}
```

### Entity Pattern C: Cross-subgraph Navigation via ObjectType

```csharp
[ObjectType<Review>]
public static partial class ReviewNode
{
    [BindMember(nameof(Review.ProductId))]
    public static Product GetProduct([Parent] Review review) => new(review.ProductId);
}
```

### Key Attributes

| Attribute | Purpose |
|-----------|---------|
| `[QueryType]` | Registers class as Query contributor |
| `[Lookup]` | Marks resolver as entity lookup (federation resolver) |
| `[Internal]` | Hides resolver from public schema (gateway-only) |
| `[Shareable]` | Allows field to be resolved by multiple subgraphs |
| `[ObjectType<T>]` | Declares GraphQL object type for entity T |
| `[BindMember(nameof(...))]` | Replaces FK field with resolved entity reference |
| `[Parent]` | Injects the parent object into a resolver |
| `[Require(...)]` | Declares required fields from other subgraphs |

### Gateway Pattern

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient("fusion");  // Named client for subgraph requests
builder.AddGraphQLGateway()
    .AddFileSystemConfiguration("./gateway.far");
var app = builder.Build();
app.MapGraphQL();
app.Run();
```

### Composition (CLI)

```bash
nitro fusion compose \
  -f Weather/schema.graphqls \
  -f AirQuality/schema.graphqls \
  -f Traffic/schema.graphqls \
  -a Gateway/gateway.far
```

### Aspire Integration (auto-composition)

```csharp
// AppHost/Program.cs
builder.AddGraphQLOrchestrator();

var weatherApi = builder.AddProject<Projects.Weather>("weather-api")
    .WithGraphQLSchemaEndpoint();

builder.AddProject<Projects.Gateway>("gateway-api")
    .WithGraphQLSchemaComposition()
    .WithReference(weatherApi);
```

### Project Structure Convention

```
src/
├── AppHost/              # Aspire orchestrator
├── Gateway/              # Fusion gateway
├── Defaults/
│   ├── ServiceDefaults/  # Shared config (health, telemetry)
│   └── SourceSchemaDefaults/  # Shared GraphQL config
└── Subgraphs/
    ├── Weather/
    │   ├── Types/
    │   │   ├── Area.cs           # Entity (owner or reference)
    │   │   ├── AreaQueries.cs    # Lookup resolvers
    │   │   └── ForecastNode.cs   # Type extensions
    │   ├── Services/
    │   │   └── WeatherApiClient.cs
    │   ├── Program.cs
    │   ├── Weather.csproj
    │   ├── schema.graphqls       # Generated
    │   └── schema-settings.json  # Transport config
    ├── AirQuality/
    ├── Traffic/
    └── ...
```

---

## Part 2: Shared Entities

### Entity: Area (47 Singapore Neighborhoods)

The primary entity. Defined by the 2-hour weather forecast API. Human-readable names that LLMs naturally produce.

**Key**: `name` (string)

All 47 areas with coordinates and region mapping:

| Area | Lat | Lng | Region |
|------|-----|-----|--------|
| Ang Mo Kio | 1.3750 | 103.8500 | Central |
| Bedok | 1.3210 | 103.9240 | East |
| Bishan | 1.3500 | 103.8490 | Central |
| Boon Lay | 1.3040 | 103.7010 | West |
| Bukit Batok | 1.3530 | 103.7540 | West |
| Bukit Merah | 1.2770 | 103.8190 | South |
| Bukit Panjang | 1.3800 | 103.7620 | West |
| Bukit Timah | 1.3250 | 103.7910 | Central |
| Central Water Catchment | 1.3800 | 103.8050 | Central |
| Changi | 1.3570 | 103.9870 | East |
| Choa Chu Kang | 1.3780 | 103.7440 | West |
| City | 1.2920 | 103.8440 | South |
| Clementi | 1.3150 | 103.7650 | West |
| Geylang | 1.3180 | 103.8840 | East |
| Hougang | 1.3610 | 103.8860 | North-East |
| Jalan Bahar | 1.3470 | 103.6700 | West |
| Jurong East | 1.3330 | 103.7420 | West |
| Jurong Island | 1.2660 | 103.6990 | West |
| Jurong West | 1.3400 | 103.7090 | West |
| Kallang | 1.3120 | 103.8620 | South |
| Lim Chu Kang | 1.4380 | 103.7170 | North |
| Mandai | 1.4190 | 103.8120 | North |
| Marine Parade | 1.3020 | 103.8950 | South |
| Novena | 1.3200 | 103.8380 | Central |
| Pasir Ris | 1.3700 | 103.9480 | East |
| Paya Lebar | 1.3580 | 103.9140 | East |
| Pioneer | 1.3150 | 103.6750 | West |
| Pulau Tekong | 1.4030 | 104.0530 | East |
| Pulau Ubin | 1.4040 | 103.9600 | North-East |
| Queenstown | 1.2960 | 103.7860 | South |
| Seletar | 1.4080 | 103.8680 | North |
| Sembawang | 1.4450 | 103.8200 | North |
| Sengkang | 1.3870 | 103.8910 | North-East |
| Sentosa | 1.2430 | 103.8320 | South |
| Serangoon | 1.3570 | 103.8660 | North-East |
| Southern Islands | 1.2080 | 103.8420 | South |
| Sungei Kadut | 1.4130 | 103.7620 | North |
| Tampines | 1.3540 | 103.9440 | East |
| Tanglin | 1.3080 | 103.8130 | Central |
| Tengah | 1.3740 | 103.7220 | West |
| Toa Payoh | 1.3340 | 103.8560 | Central |
| Tuas | 1.2940 | 103.6350 | West |
| Western Islands | 1.2060 | 103.7470 | West |
| Western Water Catchment | 1.4050 | 103.6890 | North |
| Woodlands | 1.4320 | 103.7870 | North |
| Yishun | 1.4180 | 103.8390 | North |

### Entity: Region (5 Regions)

Parent entity grouping Areas. Used directly by PM2.5, PSI, and 24-hour forecast APIs.

**Key**: `name` (enum: NORTH, SOUTH, EAST, WEST, CENTRAL)

| Region | Lat | Lng | Area Count |
|--------|-----|-----|-----------|
| North | 1.4180 | 103.8200 | ~8 |
| South | 1.2580 | 103.8200 | ~9 |
| East | 1.3500 | 103.9500 | ~10 |
| West | 1.3500 | 103.7000 | ~12 |
| Central | 1.3500 | 103.8260 | ~7 |

### Name Mapping Across Datasets

| Dataset | Key Field | Exact Matches to Area | Special Cases |
|---------|-----------|----------------------|---------------|
| HDB Resale | `town` (26) | 24/26 | CENTRAL AREA→City, KALLANG/WHAMPOA→Kallang |
| MOE Schools | `dgp_code` (28) | 26/28 | CENTRAL→City, SENG KANG→Sengkang |
| Demographics | `planning_area` (54) | 41/54 | Central-area subzones (Downtown Core, Outram, Rochor, Museum)→City |
| MOE zone_code | 4 zones | Maps to Region | NORTH/SOUTH/EAST/WEST (no Central — split across others) |

**5 areas with no data in any source**: Jalan Bahar, Jurong Island, Pulau Tekong, Pulau Ubin, Sentosa (islands/industrial)

---

## Part 3: API Inventory by Subgraph

### Subgraph 1: Weather (NEA)

**8 endpoints, all real-time, no auth.**

| Endpoint | Frequency | Geo Dimension | Key Fields |
|----------|-----------|--------------|------------|
| `/v1/environment/2-hour-weather-forecast` | 30 min | 47 areas | `area`, `forecast` (text) |
| `/v1/environment/24-hour-weather-forecast` | ~6h | 5 regions | `forecast`, `temperature{low,high}`, `humidity`, `wind` |
| `/v1/environment/4-day-weather-forecast` | ~12h | National | `forecast`, `temperature`, `humidity`, `wind` per day |
| `/v1/environment/rainfall` | 5 min | 62 stations (lat/lng) | `station_id`, `value` (mm) |
| `/v1/environment/air-temperature` | 1 min | 15 stations | `station_id`, `value` (°C) |
| `/v1/environment/relative-humidity` | 1 min | 15 stations | `station_id`, `value` (%) |
| `/v1/environment/wind-direction` | 1 min | 15 stations | `station_id`, `value` (degrees) |
| `/v1/environment/wind-speed` | 1 min | 15 stations | `station_id`, `value` (knots) |

**Important**: Use `?date=YYYY-MM-DD` (not `?date_time=`) for station APIs to get all stations. `date_time` may return only 1 station.

**Entity role**: OWNS `Area` (47 areas from 2-hour forecast) and `Region` (5 regions from 24-hour forecast). Stations are mapped to nearest Area via lat/lng.

### Subgraph 2: Air Quality (NEA)

**3 endpoints, all real-time, no auth.**

| Endpoint | Frequency | Geo Dimension | Key Fields |
|----------|-----------|--------------|------------|
| `/v1/environment/pm25` | 1 hour | 5 regions | `pm25_one_hourly` per region |
| `/v1/environment/psi` | 1 hour | 5 regions | 12 sub-readings per region (o3, pm10, co, so2, no2, pm25 sub-indices + raw values) |
| `/v1/environment/uv-index` | 1 hour | National | `value` (0-15 scale) |

**Derived fields** (computed by GraphQL layer):
- `hazardLevel`: Good (0-50), Moderate (51-100), Unhealthy (101-200), Very Unhealthy (201-300), Hazardous (300+)
- `outdoorActivitySafe`: boolean (PSI < 100 AND UV < 8 AND no heavy rain)
- `dominantPollutant`: which pollutant has highest sub-index
- `hazeMovement`: wind direction + speed → haze risk assessment

**Entity role**: EXTENDS `Region` with air quality readings.

### Subgraph 3: Traffic (LTA)

**2 real-time endpoints + 1 static dataset, no auth.**

| Source | Frequency | Count | Geo Format |
|--------|-----------|-------|------------|
| `/v1/transport/traffic-images` | ~1 min | 90 cameras | lat/lng per camera + JPEG URL |
| `/v1/transport/taxi-availability` | 30 sec | ~1,500 taxis | GeoJSON MultiPoint `[lng, lat]` |
| MRT Station Exits (GeoJSON) | Static | 597 exits / 186 stations | Point geometry |

**Traffic camera fields**: `camera_id`, `timestamp`, `image` (URL), `location{latitude, longitude}`, `image_metadata{height, width}`

**Taxi availability**: GeoJSON FeatureCollection → count taxis within radius of area centroid using Haversine formula.

**MRT stations**: Aggregate exits by `STATION_NA` field. Each station gets a centroid from its exits.

**Entity role**: EXTENDS `Area` with `trafficCameras`, `availableTaxis`, `mrtStations`.

### Subgraph 4: Parking (HDB)

**1 real-time endpoint + 1 static dataset.**

| Source | Frequency | Count | Geo Format |
|--------|-----------|-------|------------|
| `/v1/transport/carpark-availability` | 1 min | 1,992 carparks | carpark_number only (no coords) |
| HDB Carpark Information (CSV) | Static | 2,266 records | SVY21 coordinates + address |

**Join**: `carpark_number` → `car_park_no` in HDB CSV. **99.8% match rate** (1,982 of 1,986).

**SVY21→WGS84 conversion** required for HDB carpark coordinates. Well-documented algorithm.

**Fields**: `carpark_number`, `total_lots`, `lots_available`, `lot_type` (C=car, Y=motorcycle, H=heavy vehicle)

**Entity role**: EXTENDS `Area` with `nearbyCarparks`.

### Subgraph 5: Dengue (NEA)

**1 GeoJSON dataset via poll-download.**

| Source | Frequency | Format |
|--------|-----------|--------|
| Dengue Clusters (`d_dbfabf16158d1b0e1c420627c0819168`) | Near real-time | Polygon GeoJSON |

**Fields**: `LOCALITY`, `CASE_SIZE`, `HOMES`, `PUBLIC_PLACES`, `CONSTRUCTION_SITES` (breeding site counts)

**Current data**: 3 active clusters, 13 total cases (varies with outbreaks — can be 0 or 100+).

**Entity role**: EXTENDS `Area` with `activeDengueClusters`. Uses point-in-polygon to check if area centroid falls within a cluster polygon.

### Subgraph 6: Food (NEA + SFA)

**3 GeoJSON datasets via poll-download.**

| Source | Agency | Count | Key Fields |
|--------|--------|-------|------------|
| Hawker Centres | NEA | 129 | `NAME`, `STATUS`, `NUMBER_OF_COOKED_FOOD_STALLS`, `PHOTOURL`, lat/lng |
| Supermarkets | SFA | 526 | `LIC_NAME`, address, lat/lng (KML HTML parsing needed) |
| Eating Establishments | SFA | 39,192 | `LICENSEE_NAME`, `GRADE` (A/B/C), `DEMERIT_POINTS`, lat/lng (KML HTML parsing) |

**Data quality notes**:
- Hawker centres: best structured, clean flat JSON
- Supermarkets + Eating establishments: KML-style HTML in Description field — regex parse `<th>` and `<td>` tags
- Eating establishments is 48MB / 39K records — only 6,816 unique coordinates (building-level, not unit-level)
- Eating establishment grades: A=46%, B=35.5%, C=0.4%, NA/empty=18%

**Entity role**: EXTENDS `Area` with `hawkerCentres`, `supermarkets`, `restaurants`.

### Subgraph 7: Healthcare (MOH)

**1 GeoJSON dataset via poll-download.**

| Source | Count | Key Fields |
|--------|-------|------------|
| CHAS Clinics (`d_548c33ea2d99e29ec63a7cc9edcccedc`) | 1,193 | `HCI_NAME`, `LICENCE_TYPE`, `HCI_TEL`, `CLINIC_PROGRAMME_CODE`, lat/lng |

**Types**: 1,053 Medical Clinics + 140 Medical/Dental
**Programmes**: CDMP+CHAS (574), CDMP+CHAS+ISP (475), CHAS-only (144)

**Data quality**: KML HTML parsing needed. Data from Sept 2021.

**Entity role**: EXTENDS `Area` with `clinics`.

### Subgraph 8: Education (MOE)

**1 CSV dataset via poll-download.**

| Source | Count | Key Fields |
|--------|-------|------------|
| Schools (`d_688b934f82c1059ed0a6993d2a829089`) | 337 | `school_name`, `address`, `postal_code`, `zone_code`, `dgp_code`, `mainlevel_code`, special indicators |

**`dgp_code`** maps directly to Area names (28 unique values, 26 exact matches).
**`zone_code`** maps to Region (NORTH/SOUTH/EAST/WEST — 4 zones).

**Special indicators**: SAP (23), Autonomous (28), Gifted (16), IP (19)
**Levels**: 179 Primary, 117 Secondary, 10 JC, 10 Mixed

**Entity role**: EXTENDS `Area` with `schools`.

### Subgraph 9: Housing (HDB)

**1 CSV dataset via poll-download.**

| Source | Count | Key Fields |
|--------|-------|------------|
| HDB Resale Prices (`d_8b84c4ee58e3cfc0ece0d773c8ca6abc`) | 228,225 | `month`, `town`, `flat_type`, `resale_price`, `floor_area_sqm`, `storey_range` |

**`town`** maps directly to Area names (26 unique, 24 exact matches).

**Recent prices (Jan-Mar 2026)**: $559K (Jurong East) to $952K (Bukit Timah).
**Flat types**: 4-room (42%), 5-room (25%), 3-room (24%).

**Entity role**: EXTENDS `Area` with `avgResalePrice`, `resaleTransactions`.

### Subgraph 10: Demographics (SingStat)

**1 CSV dataset via poll-download.**

| Source | Count | Key Fields |
|--------|-------|------------|
| Population by Planning Area (`d_e7ae90176a68945837ad67892b898466`) | 54 areas | `planning_area`, `Total_Total`, ethnicity × gender breakdowns |

**Total resident population**: 4,044,210 (Census 2020).
**Top areas**: Bedok (277K), Jurong West (263K), Tampines (260K), Woodlands (255K).

**Entity role**: EXTENDS `Area` with `population`.

---

## Part 4: Geographic Mapping Strategy

### URA Planning Area Boundaries

55 planning areas with polygon boundaries (GeoJSON, WGS84). This is the authoritative source for mapping any lat/lng to an area.

### Recommended Approach

**Precompute at build time** for all fixed entities:
- 90 traffic cameras → run point-in-polygon once → bake mapping into subgraph
- 62 rainfall stations → same
- 129 hawker centres → same
- 526 supermarkets → same
- 1,193 clinics → same
- 337 schools → already have `dgp_code`
- 2,266 carparks → after SVY21→WGS84 conversion

**Runtime lookup** only for:
- Taxi positions (~1,500 moving points) → count within radius of area centroid

### Simpler Alternative (for demo)

Skip full point-in-polygon. Instead, use **nearest-centroid matching**: for each entity location, find the nearest of the 47 area centroids by Haversine distance. Fast, simple, good enough for demo purposes.

---

## Part 5: Data Access Patterns

### Real-time APIs (v1)

```
GET https://api.data.gov.sg/v1/{category}/{endpoint}
```
- No auth required (6 requests per 10 seconds without key)
- Returns JSON directly
- Supports `?date_time=` and `?date=` query parameters

### Static Datasets (poll-download)

```
GET https://api-open.data.gov.sg/v1/public/api/datasets/{dataset-id}/poll-download
```
- Returns `{ "code": 0, "data": { "url": "https://..." } }` — a pre-signed S3 URL
- Follow the URL to download GeoJSON or CSV
- Rate limited to ~6 requests per minute without key
- Data changes infrequently — cache locally, refresh on startup or schedule

### Implementation Strategy

- **Real-time subgraphs** (Weather, AirQuality, Traffic, Parking): HTTP client calls on each GraphQL request, with short TTL caching (30s–5min)
- **Semi-static subgraphs** (Dengue, Food, Healthcare, Education, Housing, Demographics): Load data at startup from poll-download, refresh periodically (hourly/daily), serve from in-memory store

---

## Part 6: Subgraph Entity Ownership Summary

```
┌─────────────────────────────────────────────────────────────────┐
│                        GATEWAY                                   │
│                   (gateway.far)                                   │
└─────┬──────┬──────┬──────┬──────┬──────┬──────┬──────┬──────┬───┘
      │      │      │      │      │      │      │      │      │
      ▼      ▼      ▼      ▼      ▼      ▼      ▼      ▼      ▼
   Weather AirQ  Traffic Park  Dengue Food  Health Edu  Housing Demo
   ──────  ────  ─────── ────  ────── ────  ────── ───  ─────── ────
   OWNS:   ext   ext     ext   ext    ext   ext    ext  ext     ext
   Area    Rgn   Area    Area  Area   Area  Area   Area Area    Area
   Region
```

| Subgraph | Owns | Extends | Source Agency |
|----------|------|---------|--------------|
| Weather | `Area`, `Region` | — | NEA |
| AirQuality | — | `Region` | NEA |
| Traffic | — | `Area` | LTA |
| Parking | — | `Area` | HDB |
| Dengue | — | `Area` | NEA |
| Food | — | `Area` | NEA + SFA |
| Healthcare | — | `Area` | MOH |
| Education | — | `Area` | MOE |
| Housing | — | `Area` | HDB |
| Demographics | — | `Area` | SingStat |
