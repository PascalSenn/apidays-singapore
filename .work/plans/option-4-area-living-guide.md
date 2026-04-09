# Option 4: Area-Centric Living Guide

## Theme & Agent Story

**Theme**: "Neighborhood Living Guide" — every query starts from a place people actually know.

**Agent story**: A tourist or resident asks:
> "I'm heading to Orchard — what's the weather like, is the air okay, can I find parking, and are the roads busy?"

The agent resolves `area(name: "Orchard")` and the federation gateway stitches together forecast, air quality, rainfall readings, traffic cameras, taxi availability, and parking — all from a single human-readable query. No station IDs, no region codes, no coordinates.

**Why this works for the talk**: The 47 named areas from the 2-hour forecast API are real Singapore neighborhood names — Ang Mo Kio, Bedok, Tampines, City, Sentosa. An AI agent can parse natural language ("I'm visiting Orchard") directly into a GraphQL entity key. The audience instantly understands the data model because they live in these neighborhoods.

---

## API Inventory

| API Endpoint | Entity Count | Key Fields | Geo? | Refresh |
|---|---|---|---|---|
| `/environment/2-hour-weather-forecast` | 47 areas | name, forecast, lat/lng per area | Yes (47 points) | Every 30 min |
| `/environment/24-hour-weather-forecast` | 5 regions | forecast, temp range, humidity range, wind per region per period | No (region names) | Every ~12h |
| `/environment/rainfall` | 62 stations | station_id, name, lat/lng, rainfall_mm (5-min total) | Yes (62 points) | Every 5 min |
| `/environment/air-temperature` | 1 station* | station_id, temp_degC | Yes (1 point) | Every 1 min |
| `/environment/relative-humidity` | 1 station* | station_id, humidity_pct | Yes (1 point) | Every 1 min |
| `/environment/wind-speed` | 1 station* | station_id, wind_knots | Yes (1 point) | Every 1 min |
| `/environment/pm25` | 5 regions | pm25_one_hourly per region | No (region names) | Every 1 hour |
| `/environment/psi` | 5 regions | 12 reading types per region (psi_24h, pm10, o3, co, so2, no2...) | No (region names) | Every 1 hour |
| `/environment/uv-index` | 1 (national) | uv value, hourly history | No | Every 1 hour |
| `/transport/traffic-images` | 90 cameras | camera_id, lat/lng, image_url, image_metadata | Yes (90 points) | Every ~20s |
| `/transport/taxi-availability` | ~1500 taxis | GeoJSON MultiPoint (lng/lat pairs) | Yes (point cloud) | Every 30s |
| `/transport/carpark-availability` | ~1992 carparks | carpark_number, lot_type, total_lots, available_lots | No (ID only)** | Every ~1 min |

*Air temperature, humidity, and wind speed APIs currently return data for only 1 station (S107 East Coast Parkway). These can be fetched but have limited spatial coverage. Rainfall (62 stations) provides much better area-level coverage.

**Carpark availability uses opaque carpark numbers (e.g., "HE12", "BM29") with no lat/lng in the API response. Would need a static lookup table mapping carpark numbers to coordinates (available from data.gov.sg's carpark information dataset).

---

## Federation Entity Model

### Primary Entities

| Entity | Key | Count | Owned By |
|---|---|---|---|
| **Area** | `name: String!` | 47 | Subgraph 1 (Forecast) |
| **Region** | `name: String!` | 5 | Subgraph 1 (Forecast) |

### Entity Relationship

```
Region (5)
  └── has many Areas (47)
        ├── nearest RainfallStation (from 62 stations)
        ├── nearby TrafficCameras (from 90 cameras, within radius)
        └── nearby Taxis (counted from ~1500 point cloud)
```

### Area-to-Region Mapping (by nearest region center)

| Region | Areas (count) | Notable Names |
|---|---|---|
| **central** | 7 | Ang Mo Kio, Bishan, Bukit Panjang, Novena, Serangoon, Toa Payoh, Central Water Catchment |
| **east** | 10 | Bedok, Changi, Hougang, Pasir Ris, Paya Lebar, Punggol, Sengkang, Tampines, Pulau Tekong, Pulau Ubin |
| **north** | 6 | Mandai, Seletar, Sembawang, Woodlands, Yishun, Sungei Kadut |
| **south** | 12 | City, Bukit Merah, Bukit Timah, Clementi, Geylang, Kallang, Marine Parade, Queenstown, Sentosa, Tanglin, Southern Islands, Western Islands |
| **west** | 12 | Boon Lay, Bukit Batok, Choa Chu Kang, Jurong East, Jurong West, Pioneer, Tengah, Tuas, Jalan Bahar, Lim Chu Kang, Jurong Island, Western Water Catchment |

### Area-to-Rainfall-Station Proximity (samples)

| Area | Nearest Station | Distance |
|---|---|---|
| Ang Mo Kio | S109 (Ang Mo Kio Ave 5) | 1.15 km |
| Bedok | S113 (Marine Parade Road) | 2.21 km |
| City | S79 (Somerset Road) | 1.20 km |
| Tampines | S84 (Simei Avenue) | 0.15 km |
| Woodlands | S104 (Woodlands Ave 9) | 1.33 km |
| Sentosa | S60 (Sentosa) | 0.90 km |

Average distance to nearest rainfall station: **1.71 km** (excellent coverage).
Maximum: Pulau Tekong at 8.76 km (remote island — acceptable outlier).

---

## Subgraph Architecture

### Subgraph 1: Areas & Forecast (entity owner)

**Owns**: Area, Region
**APIs**: 2-hour forecast, 24-hour forecast

This subgraph is the source of truth for the 47 areas and 5 regions. It defines the Area entity with its canonical name and location, and maps each area to its parent region.

```graphql
type Area @key(fields: "name") {
  name: String!
  location: Location!
  forecast: String!             # "Thundery Showers", "Partly Cloudy", etc.
  forecastValidPeriod: TimePeriod!
  region: Region!               # Parent region (1 of 5)
}

type Region @key(fields: "name") {
  name: String!                 # "west", "east", "central", "south", "north"
  location: Location!           # Region label center point
  forecast24h: RegionForecast24h!
  areas: [Area!]!              # All areas in this region
}

type RegionForecast24h {
  general: GeneralForecast!
  periods: [ForecastPeriod!]!
}

type GeneralForecast {
  forecast: String!
  temperature: Range!           # { low: 25, high: 35 }
  relativeHumidity: Range!
  wind: WindInfo!
}

type ForecastPeriod {
  timePeriod: TimePeriod!
  forecast: String!             # Region-specific forecast for this period
}

type Location {
  latitude: Float!
  longitude: Float!
}

type TimePeriod {
  start: DateTime!
  end: DateTime!
}

type Range {
  low: Float!
  high: Float!
}

type WindInfo {
  speed: Range!
  direction: String!
}

type Query {
  area(name: String!): Area
  areas: [Area!]!
  region(name: String!): Region
  regions: [Region!]!
}
```

**Data flow**: Fetches 2-hour forecast API on every request (or with short TTL cache). The `area_metadata` array provides the 47 area names + lat/lng. The `items[0].forecasts` array provides the per-area forecast text. Region mapping is computed by nearest-region-center using the region centers from the PM2.5/PSI APIs (hardcoded as they never change).

---

### Subgraph 2: Area Environment (extends Area & Region)

**Extends**: Area, Region
**APIs**: Rainfall, Air Temperature, Relative Humidity, Wind Speed, PM2.5, PSI, UV Index

```graphql
extend type Area @key(fields: "name") {
  name: String! @external
  location: Location! @external

  # Nearest rainfall station reading
  rainfall: RainfallReading       # From nearest of 62 stations

  # Station-based readings (limited to 1 station — S107 East Coast Pkwy)
  # Returns data from nearest station, null if too far
  temperature: Float              # deg C (from air-temperature API)
  relativeHumidity: Float         # percentage
  windSpeed: Float                # knots

  # From parent region (via area-to-region mapping)
  airQuality: AirQuality!
}

extend type Region @key(fields: "name") {
  name: String! @external

  pm25: Float!                    # pm25_one_hourly
  psi: Float!                     # psi_twenty_four_hourly
  airQuality: RegionAirQuality!   # Full breakdown
  uvIndex: Int!                   # National (same for all regions)
}

type RainfallReading {
  stationId: String!
  stationName: String!
  distanceKm: Float!             # Distance from area center to station
  value: Float!                  # mm (5-minute rainfall total)
}

type AirQuality {
  pm25: Float!                   # From parent region
  psi: Float!                    # From parent region
  uvIndex: Int!                  # National value
  description: String!           # "Good", "Moderate", "Unhealthy", etc.
}

type RegionAirQuality {
  pm25OneHourly: Float!
  psiTwentyFourHourly: Float!
  pm10TwentyFourHourly: Float!
  o3SubIndex: Float!
  coSubIndex: Float!
  so2SubIndex: Float!
  no2OneHourMax: Float!
  coEightHourMax: Float!
  o3EightHourMax: Float!
  so2TwentyFourHourly: Float!
}
```

**Data flow**:
- Receives `Area.name` and `Area.location` from subgraph 1 via `@requires` or entity resolution.
- **Rainfall**: Precomputes a static mapping of area-name -> nearest-station-id (using the 62 station locations from rainfall API metadata). At query time, looks up the station's current reading.
- **Temperature/Humidity/Wind**: Only 1 station exists (S107). Returns value only for areas near East Coast. For the demo, could return national average or null for distant areas.
- **PM2.5/PSI**: Uses the area-to-region mapping to look up the correct region. All 47 areas get air quality data.
- **UV Index**: National single value, returned for all areas/regions.

---

### Subgraph 3: Area Transport (extends Area)

**Extends**: Area
**APIs**: Traffic Images, Taxi Availability, Carpark Availability

```graphql
extend type Area @key(fields: "name") {
  name: String! @external
  location: Location! @external

  trafficCameras(radiusKm: Float = 3.0, limit: Int = 5): [TrafficCamera!]!
  taxiCount(radiusKm: Float = 2.0): Int!
  nearestTaxis(limit: Int = 5): [TaxiLocation!]!
  # Carparks require static coordinate lookup — included for demo completeness
  carparks(limit: Int = 10): [CarparkAvailability!]!
}

type TrafficCamera {
  cameraId: String!
  location: Location!
  distanceKm: Float!            # From area center
  imageUrl: String!
  imageWidth: Int!
  imageHeight: Int!
  timestamp: DateTime!
}

type TaxiLocation {
  location: Location!
  distanceKm: Float!            # From area center
}

type CarparkAvailability {
  carparkNumber: String!
  totalLots: Int!
  availableLots: Int!
  lotType: String!              # "C" = car, "H" = heavy vehicle, "Y" = motorcycle
  lastUpdated: DateTime!
}
```

**Data flow**:
- **Traffic cameras**: Fetch all 90 cameras, filter by haversine distance from area's lat/lng. With `radiusKm: 3.0`, most urban areas will have 2-5 cameras. Cache camera list with short TTL (images refresh every ~20s).
- **Taxi count**: Fetch the GeoJSON MultiPoint (~1500 taxis), count points within radius of area center. This is a real-time heat map — "there are 47 taxis near Orchard right now."
- **Carparks**: The carpark API returns ~1992 carparks by ID with no coordinates. **Implementation option**: Use data.gov.sg's static [HDB Carpark Information dataset](https://data.gov.sg/dataset/hdb-carpark-information) which has addresses and coordinates for HDB carparks. Map carpark_number to location at build time, then filter by radius at query time. For the demo, could hardcode a small lookup table for key demo areas (Orchard, City, Tampines).

---

## Federation Schema (Supergraph)

After composition, a client sees this unified schema:

```graphql
type Area {
  # From Subgraph 1 (Forecast)
  name: String!
  location: Location!
  forecast: String!
  forecastValidPeriod: TimePeriod!
  region: Region!

  # From Subgraph 2 (Environment)
  rainfall: RainfallReading
  temperature: Float
  relativeHumidity: Float
  windSpeed: Float
  airQuality: AirQuality!

  # From Subgraph 3 (Transport)
  trafficCameras(radiusKm: Float = 3.0, limit: Int = 5): [TrafficCamera!]!
  taxiCount(radiusKm: Float = 2.0): Int!
  nearestTaxis(limit: Int = 5): [TaxiLocation!]!
  carparks(limit: Int = 10): [CarparkAvailability!]!
}

type Region {
  name: String!
  location: Location!
  forecast24h: RegionForecast24h!
  areas: [Area!]!
  pm25: Float!
  psi: Float!
  airQuality: RegionAirQuality!
  uvIndex: Int!
}
```

---

## Example "Money Query"

The query an AI agent would execute when a user says "I'm visiting Orchard, what should I know?":

```graphql
query AreaLivingGuide {
  area(name: "Orchard") {
    name
    forecast
    forecastValidPeriod { start end }

    region {
      name
      forecast24h {
        general { forecast temperature { low high } }
      }
    }

    # Environment (Subgraph 2)
    rainfall { stationName value distanceKm }
    airQuality { pm25 psi uvIndex description }
    temperature

    # Transport (Subgraph 3)
    trafficCameras(radiusKm: 2.0, limit: 3) {
      cameraId imageUrl distanceKm
    }
    taxiCount(radiusKm: 1.5)
    carparks(limit: 5) {
      carparkNumber availableLots totalLots
    }
  }
}
```

**What the gateway does**:
1. Routes `area(name: "Orchard")` to Subgraph 1 — gets forecast + location + region
2. Sends Area entity reference (`{name: "Orchard", location: {...}}`) to Subgraph 2 — gets rainfall, air quality, temperature
3. Sends Area entity reference to Subgraph 3 — gets cameras, taxis, carparks
4. Steps 2 & 3 execute **in parallel** — demonstrates federation's parallel resolution
5. Stitches the result and returns to client

**Response shape** (illustrative):
```json
{
  "data": {
    "area": {
      "name": "Orchard",
      "forecast": "Thundery Showers",
      "forecastValidPeriod": { "start": "2026-04-05T15:30:00+08:00", "end": "2026-04-05T17:30:00+08:00" },
      "region": {
        "name": "south",
        "forecast24h": {
          "general": { "forecast": "Thundery Showers", "temperature": { "low": 25, "high": 35 } }
        }
      },
      "rainfall": { "stationName": "Scotts Road", "value": 0, "distanceKm": 0.8 },
      "airQuality": { "pm25": 8, "psi": 51, "uvIndex": 4, "description": "Moderate" },
      "temperature": 30.0,
      "trafficCameras": [
        { "cameraId": "1709", "imageUrl": "https://...", "distanceKm": 0.9 },
        { "cameraId": "1707", "imageUrl": "https://...", "distanceKm": 1.2 }
      ],
      "taxiCount": 47,
      "carparks": [
        { "carparkNumber": "OR1", "availableLots": 234, "totalLots": 500 }
      ]
    }
  }
}
```

---

## Alternative: Multi-Area Query

```graphql
query CompareTwoAreas {
  orchard: area(name: "Orchard") {
    ...AreaSummary
  }
  tampines: area(name: "Tampines") {
    ...AreaSummary
  }
}

fragment AreaSummary on Area {
  name
  forecast
  rainfall { value }
  airQuality { pm25 psi description }
  taxiCount(radiusKm: 1.0)
  trafficCameras(limit: 2) { imageUrl }
}
```

This is the kind of "compare neighborhoods" query that would be extremely painful with REST (10+ API calls, manual correlation) but trivial with federated GraphQL.

---

## Pros vs Option 1 (Region-Based)

### Advantages of Option 4

| Aspect | Option 4 (Area-Centric) | Option 1 (Region-Based) |
|---|---|---|
| **Entity readability** | `area(name: "Orchard")` — instantly meaningful | `region(name: "west")` — abstract, less intuitive |
| **Granularity** | 47 neighborhoods — fine-grained | 5 regions — coarse |
| **AI agent fit** | Agent parses "I'm going to Tampines" directly into entity key | Agent must map location to region — extra step |
| **Audience connection** | Locals recognize every name, tourists know Orchard/Sentosa/City | "West" and "Central" are less visceral |
| **Geo queries** | Every area has lat/lng — enables "within radius" for cameras, taxis | Regions have center points but no meaningful radius |
| **Federation depth** | 3 subgraphs all contribute meaningfully per area | Some subgraphs have thin region-level data |
| **Two-entity model** | Area + Region hierarchy demonstrates `@provides` and nested resolution | Single entity is simpler but less impressive |

### Disadvantages / Risks

| Risk | Severity | Mitigation |
|---|---|---|
| **Carpark API lacks coordinates** | Medium | Use static lookup table from HDB carpark info dataset; or hardcode for 5-6 demo areas |
| **Air temp/humidity/wind = 1 station** | Low | Rainfall (62 stations) carries the "local reading" story; temp is a nice-to-have |
| **47 areas = more complex mapping** | Low | Mappings are all precomputable and static; the lat/lng data is right in the API |
| **Some areas are obscure** | Very Low | "Jalan Bahar" or "Western Water Catchment" won't come up in demos; stick to Orchard/Tampines/City/Sentosa |
| **Area names must be exact** | Low | Add fuzzy matching or `areas(search: "orc")` query for partial match |

### Verdict

Option 4 is strictly better for the **AI agent narrative**. The talk is about "GraphQL as the Execution Layer for AI Agents" — the agent needs human-readable entity keys that map to natural language. `area(name: "Orchard")` is exactly what an LLM would produce from "I'm near Orchard Road." Region-based queries require an extra mapping step that dilutes the story.

The two-entity hierarchy (Area belongs to Region) also makes the federation demo richer: it shows entity references, `@key` composition, and nested resolution across subgraph boundaries.

---

## Implementation Notes

### Static Mappings (precomputed at build time)

These mappings are deterministic and do not change:

1. **Area-to-Region** (47 -> 5): Computed by nearest region center using Euclidean distance on lat/lng. Hardcode in each subgraph that needs it.

2. **Area-to-Rainfall-Station** (47 -> 62): Nearest station by haversine distance. Average distance: 1.71 km. Every area has a station within 3 km except remote islands.

3. **Camera positions** (90 cameras): Lat/lng from API metadata. Filter at query time by radius from area center.

4. **Carpark positions**: Requires joining carpark_number to external coordinate dataset. Needed only for subgraph 3.

### Runtime Data Flow

```
Client query
    │
    ▼
┌─────────────────┐
│  Federation GW   │  (Apollo Router / Cosmo Router)
│  (supergraph)    │
└────┬───┬───┬─────┘
     │   │   │
     │   │   └──────────────────────────┐
     │   └────────────────┐             │
     ▼                    ▼             ▼
┌──────────┐     ┌──────────────┐  ┌──────────────┐
│ Subgraph 1│     │  Subgraph 2  │  │  Subgraph 3  │
│ Forecast  │     │ Environment  │  │  Transport   │
│           │     │              │  │              │
│ 2-hr fcst │     │ rainfall     │  │ traffic-img  │
│ 24-hr fcst│     │ air-temp     │  │ taxi-avail   │
│           │     │ humidity     │  │ carpark-avail│
│           │     │ wind-speed   │  │              │
│           │     │ pm25, psi    │  │              │
│           │     │ uv-index     │  │              │
└──────────┘     └──────────────┘  └──────────────┘
   2 APIs            7 APIs            3 APIs
```

### Caching Strategy

| API | TTL | Rationale |
|---|---|---|
| 2-hour forecast | 5 min | Updates every 30 min; short cache prevents stale forecasts |
| 24-hour forecast | 30 min | Updates twice daily |
| Rainfall | 30 sec | Updates every 5 min; real-time feel |
| Air temp / humidity / wind | 1 min | Updates every minute |
| PM2.5 / PSI | 5 min | Updates hourly |
| UV Index | 5 min | Updates hourly |
| Traffic images | 10 sec | Updates every ~20s; freshness matters |
| Taxi availability | 15 sec | Updates every 30s; real-time count |
| Carpark availability | 30 sec | Updates every ~1 min |

### Tech Stack (suggested)

- **Subgraphs**: Node.js + Apollo Server (or GraphQL Yoga) with `@apollo/subgraph`
- **Gateway**: Apollo Router (Rust binary, zero-config) or Cosmo Router
- **Language**: TypeScript for all subgraphs
- **HTTP client**: Native fetch with in-memory TTL cache (no Redis needed for demo)
