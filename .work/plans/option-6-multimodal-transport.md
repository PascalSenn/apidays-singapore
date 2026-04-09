# Option 6: Multi-Modal Transport + Conditions

## Theme / Agent Story

**"The Commute Intelligence Agent"**

An AI agent helping someone get around Singapore. The user says:

> "I need to get to Marina Bay Sands from Orchard — what's traffic like? Should I take a taxi or drive? Will it rain on the way? Where can I park if I drive?"

The agent queries a single federated GraphQL endpoint. The **Location** is the universal entity — any lat/lng coordinate or named place in Singapore becomes queryable across traffic, parking, taxi availability, and weather domains. The federation gateway composes a complete commute picture from four independent subgraphs.

**Why this is compelling for the talk:**
- **Location as a universal entity** — every API has spatial data, making federation natural rather than forced
- **Real agent reasoning** — the agent must synthesize traffic + weather + parking + taxi data to recommend a transport mode
- **Live data** — all APIs are real-time; the demo shows actual current conditions
- **Visual drama** — traffic camera images, taxi heatmaps, rainfall readings create a rich demo

---

## API Details Table

| API Endpoint | Data Points | Spatial Resolution | Update Frequency | Format |
|---|---|---|---|---|
| `/v1/transport/traffic-images` | 90 cameras | Exact lat/lng per camera | ~20s | JSON + JPEG URLs |
| `/v1/transport/taxi-availability` | ~1,539 taxi positions | Exact lng/lat per taxi (GeoJSON MultiPoint) | ~30s | GeoJSON FeatureCollection |
| `/v1/transport/carpark-availability` | 1,992 carparks | HDB code only (no coords in API) | ~1min | JSON |
| `/v1/environment/2-hour-weather-forecast` | 47 areas | Named area + lat/lng centroid | 30min | JSON |
| `/v1/environment/rainfall` | 62 stations | Exact lat/lng per station | 5min | JSON |
| `/v1/environment/pm25` | 5 regions | Regional (north/south/east/west/central) | 1hr | JSON |
| `/v1/environment/psi` | 5 regions | Regional (north/south/east/west/central) | 1hr | JSON |

### API Response Structure Notes

**Traffic Images** — Each camera has `camera_id`, `image` (JPEG URL, 1920x1080), `location.latitude`, `location.longitude`, and `timestamp`.

**Taxi Availability** — GeoJSON `FeatureCollection` with a single `Feature` containing a `MultiPoint` geometry. Each coordinate is `[longitude, latitude]`. The full list represents every available taxi at query time.

**Carpark Availability** — Each entry has `carpark_number` (e.g., "HE12"), `carpark_info[].total_lots`, `carpark_info[].lots_available`, `carpark_info[].lot_type` ("C" = car). **No location data in this API.** Must cross-reference with the HDB Carpark Information dataset (resource `139a3035-e624-4f56-b63f-89ae28d4ae4c`) which has `car_park_no`, `address`, `x_coord`, `y_coord` (SVY21 format — needs conversion to WGS84).

**2-Hour Weather Forecast** — 47 named areas (e.g., "City", "Orchard", "Marine Parade"), each with a `label_location` lat/lng centroid. Forecasts are text strings like "Showers", "Partly Cloudy", "Thundery Showers".

**Rainfall** — 62 stations with exact lat/lng. Readings are numeric (mm). Station names are street-level (e.g., "Alexandra Road", "Ang Mo Kio Avenue 10").

**PM2.5 & PSI** — 5 regions (north/south/east/west/central) with centroid lat/lng. PM2.5 gives `pm25_one_hourly`. PSI gives 12 sub-indices including `psi_twenty_four_hourly`, `pm25_twenty_four_hourly`, `o3_sub_index`, etc.

### The Carpark Location Challenge

The carpark availability API only provides an HDB code (e.g., "ACB"). To get coordinates:

1. **Static dataset** at `data.gov.sg/api/action/datastore_search?resource_id=139a3035-e624-4f56-b63f-89ae28d4ae4c` has 2,266 records with `car_park_no`, `address`, `x_coord`, `y_coord`
2. Coordinates are in **SVY21** (Singapore's local projected coordinate system), NOT WGS84 lat/lng
3. Conversion formula (SVY21 -> WGS84) is well-documented; npm packages exist (`svy21`)
4. **Implementation**: Pre-load the carpark location dataset at subgraph startup, build a lookup map `carpark_number -> {lat, lng, address, type}`, join with real-time availability on each request

### Additional Transport APIs (Not on data.gov.sg)

The data.gov.sg real-time API surface for transport is limited to the three endpoints above (traffic-images, taxi-availability, carpark-availability). The CKAN search API is Cloudflare-protected and returned no additional real-time transport endpoints.

**LTA DataMall** (separate from data.gov.sg) offers:
- Bus arrival times, bus routes, bus stops with lat/lng
- MRT/LRT train service alerts
- Bicycle parking locations
- Road works and road openings
- ERP (Electronic Road Pricing) rates
- Passenger volume by stations/routes

These require a separate API key from [LTA DataMall](https://datamall.lta.gov.sg/). For the demo, the three data.gov.sg transport APIs plus the four environment APIs provide sufficient breadth without requiring additional API keys. LTA DataMall could be a "stretch goal" subgraph.

---

## Subgraph Architecture

### Subgraph 1: Location & Geography (owns `Location` entity)

**Responsibility**: Resolves named places and coordinates to a canonical Location. Provides area name, region classification, and known landmark resolution.

**Data source**: Static dataset of Singapore named locations (the 47 weather areas provide a good base — each has a name and lat/lng centroid). Supplemented with well-known landmarks (Marina Bay Sands, Orchard Road, Changi Airport, etc.) mapped to coordinates.

**Key operations**:
- Resolve a name ("Marina Bay Sands") to lat/lng
- Resolve lat/lng to nearest named area
- Classify into region (north/south/east/west/central) for PM2.5/PSI lookup
- Provide route decomposition (from/to as a list of waypoint locations)

### Subgraph 2: Traffic & Roads

**Responsibility**: Extends Location with traffic camera data. Finds nearest cameras, provides live images, and could analyze traffic density from camera feeds.

**APIs used**:
- `/v1/transport/traffic-images` (90 cameras with lat/lng + live JPEG)

**Key operations**:
- Find N nearest traffic cameras to a location (haversine distance)
- Return camera images for visual traffic assessment
- For routes: find cameras along the route corridor

### Subgraph 3: Parking & Taxis

**Responsibility**: Extends Location with nearby parking availability and taxi density.

**APIs used**:
- `/v1/transport/carpark-availability` (1,992 carparks, real-time lot counts)
- `/v1/transport/taxi-availability` (~1,539 taxi positions, real-time GeoJSON)
- HDB Carpark Information dataset (static, for carpark locations)

**Key operations**:
- Find carparks within radius, sorted by available lots
- Count taxis within radius of location (geospatial filter on MultiPoint)
- Estimate taxi wait based on density
- Provide parking vs. taxi recommendation

### Subgraph 4: Commute Weather & Air Quality

**Responsibility**: Extends Location with weather conditions that affect transport mode decisions.

**APIs used**:
- `/v1/environment/2-hour-weather-forecast` (47 areas, text forecasts)
- `/v1/environment/rainfall` (62 stations, mm readings)
- `/v1/environment/pm25` (5 regions)
- `/v1/environment/psi` (5 regions, 12 sub-indices)

**Key operations**:
- Get weather forecast for nearest area to location
- Get current rainfall from nearest station
- Get air quality for the region
- Provide commute impact assessment (e.g., "Heavy rain — avoid cycling")

---

## Federation Entity Schema

```graphql
# ============================================================
# Subgraph 1: Location & Geography
# ============================================================

type Query {
  """Resolve a location by name or coordinates"""
  location(name: String, lat: Float, lng: Float): Location

  """Plan a route between two locations"""
  route(
    fromName: String
    fromLat: Float
    fromLng: Float
    toName: String
    toLat: Float
    toLng: Float
  ): Route
}

type Location @key(fields: "lat lng") {
  lat: Float!
  lng: Float!
  name: String!
  """Region classification: north, south, east, west, central"""
  region: String!
}

type Route {
  from: Location!
  to: Location!
  distanceKm: Float
  """Intermediate waypoints along the route"""
  waypoints: [Location!]!
}

# ============================================================
# Subgraph 2: Traffic & Roads
# ============================================================

extend type Location @key(fields: "lat lng") {
  lat: Float! @external
  lng: Float! @external
  """Nearest traffic cameras to this location"""
  trafficCameras(radiusKm: Float = 2.0, limit: Int = 5): [TrafficCamera!]!
}

extend type Route {
  """Traffic cameras along the route corridor"""
  trafficCameras(corridorWidthKm: Float = 1.0): [TrafficCamera!]!
}

type TrafficCamera {
  cameraId: String!
  imageUrl: String!
  distanceKm: Float!
  location: CameraLocation!
  timestamp: String!
}

type CameraLocation {
  lat: Float!
  lng: Float!
}

# ============================================================
# Subgraph 3: Parking & Taxis
# ============================================================

extend type Location @key(fields: "lat lng") {
  lat: Float! @external
  lng: Float! @external
  """Nearby carparks with real-time availability"""
  nearbyCarparks(radiusKm: Float = 1.0, limit: Int = 10): [Carpark!]!
  """Taxi availability near this location"""
  taxiAvailability(radiusKm: Float = 1.0): TaxiInfo!
}

type Carpark {
  carparkNumber: String!
  address: String!
  distanceKm: Float!
  availableLots: Int!
  totalLots: Int!
  occupancyPercent: Float!
  carparkType: String!
  location: CarparkLocation!
}

type CarparkLocation {
  lat: Float!
  lng: Float!
}

type TaxiInfo {
  """Number of available taxis within the search radius"""
  availableCount: Int!
  """Estimated wait time in minutes (based on density)"""
  estimatedWaitMinutes: Float
  """Density classification: high, medium, low"""
  density: String!
  """Nearest taxi positions"""
  nearestTaxis: [TaxiPosition!]!
}

type TaxiPosition {
  lat: Float!
  lng: Float!
  distanceKm: Float!
}

# ============================================================
# Subgraph 4: Commute Weather & Air Quality
# ============================================================

extend type Location @key(fields: "lat lng") {
  lat: Float! @external
  lng: Float! @external
  """Current and forecast weather at this location"""
  weather: WeatherConditions!
  """Air quality readings for this location's region"""
  airQuality: AirQuality!
  """Overall commute impact assessment"""
  commuteConditions: CommuteConditions!
}

extend type Route {
  """Weather conditions along the route"""
  weatherAlongRoute: [RouteWeather!]!
}

type WeatherConditions {
  """2-hour forecast text (e.g., "Showers", "Partly Cloudy")"""
  forecast: String!
  """Area name the forecast applies to"""
  forecastArea: String!
  """Current rainfall in mm from nearest station"""
  currentRainfallMm: Float!
  """Name of the nearest rainfall station"""
  rainfallStation: String!
  """Distance to the nearest rainfall station"""
  rainfallStationDistanceKm: Float!
}

type AirQuality {
  region: String!
  pm25OneHourly: Int!
  psiTwentyFourHourly: Int!
  pm10TwentyFourHourly: Int!
  o3SubIndex: Int!
  coSubIndex: Int!
  """Human-readable assessment: Good, Moderate, Unhealthy, etc."""
  level: String!
  """Advisory for outdoor activities"""
  advisory: String!
}

type CommuteConditions {
  """Is it currently raining?"""
  isRaining: Boolean!
  """Should you take covered transport?"""
  recommendCoveredTransport: Boolean!
  """Is air quality suitable for cycling/walking?"""
  outdoorActivitySafe: Boolean!
  """Summary advisory text"""
  summary: String!
}

type RouteWeather {
  location: Location!
  forecast: String!
  currentRainfallMm: Float!
}
```

---

## Example "Money Query"

This is the single query an agent would send to make a transport recommendation:

```graphql
query CommuteIntelligence {
  # Where am I going?
  destination: location(name: "Marina Bay Sands") {
    name
    region

    # What's traffic like near the destination?
    trafficCameras(radiusKm: 3.0, limit: 3) {
      cameraId
      imageUrl
      distanceKm
    }

    # Can I park there?
    nearbyCarparks(radiusKm: 1.0, limit: 5) {
      address
      availableLots
      totalLots
      occupancyPercent
      distanceKm
      carparkType
    }

    # Or should I take a taxi?
    taxiAvailability(radiusKm: 2.0) {
      availableCount
      estimatedWaitMinutes
      density
    }

    # Will it rain?
    weather {
      forecast
      currentRainfallMm
      forecastArea
    }

    # Is the air OK for walking the last mile?
    airQuality {
      psiTwentyFourHourly
      pm25OneHourly
      level
      advisory
    }

    # Bottom line: what should I do?
    commuteConditions {
      isRaining
      recommendCoveredTransport
      outdoorActivitySafe
      summary
    }
  }

  # What about along the route?
  route(fromName: "Orchard", toName: "Marina Bay Sands") {
    distanceKm
    trafficCameras(corridorWidthKm: 1.0) {
      cameraId
      imageUrl
      distanceKm
    }
    weatherAlongRoute {
      location { name }
      forecast
      currentRainfallMm
    }
  }
}
```

**What makes this the "money query"**: A single GraphQL request fans out to 7 REST APIs across 4 subgraphs, composes spatial data (nearest cameras, nearby carparks, taxi density), and synthesizes it into an actionable commute recommendation. The federation gateway handles all the orchestration — the agent just asks one question.

---

## Federation Entity Resolution Flow

```
Agent sends query
        │
        ▼
  ┌─────────────┐
  │   Gateway    │  (Apollo Router / Mesh)
  └──────┬──────┘
         │
    ┌────┴────┐
    │ Plan    │  Gateway builds query plan:
    │         │  1. Resolve Location from Subgraph 1
    │         │  2. Fan out to Subgraphs 2,3,4 with {lat, lng}
    └────┬────┘
         │
    ┌────┴───────────────────────────┐
    │                                │
    ▼                                ▼
┌──────────┐  {lat, lng}  ┌──────────────────┐
│ Subgraph │ ──────────►  │ Subgraph 2       │
│ 1: Geo   │              │ Traffic & Roads   │
│          │              │ → traffic-images  │
│ Resolves │              └──────────────────┘
│ "Marina  │              ┌──────────────────┐
│  Bay      │ ──────────► │ Subgraph 3       │
│  Sands"  │              │ Parking & Taxis  │
│  → lat,  │              │ → carpark-avail  │
│    lng   │              │ → taxi-avail     │
└──────────┘              └──────────────────┘
                          ┌──────────────────┐
              ──────────► │ Subgraph 4       │
                          │ Weather & AQ     │
                          │ → 2hr-forecast   │
                          │ → rainfall       │
                          │ → pm25, psi      │
                          └──────────────────┘
```

The key insight: **Location is parameterized by `lat` and `lng`**. Subgraph 1 resolves a name to coordinates. Subgraphs 2-4 receive those coordinates via entity references and independently query their respective APIs using geospatial filtering.

---

## Implementation Notes

### Geospatial Calculations

All subgraphs that extend Location need to perform "find nearest" calculations. Use the **Haversine formula** for distance between two lat/lng points. At Singapore's scale (~50km across), the haversine approximation is highly accurate.

```typescript
function haversineKm(lat1: number, lng1: number, lat2: number, lng2: number): number {
  const R = 6371;
  const dLat = (lat2 - lat1) * Math.PI / 180;
  const dLng = (lng2 - lng1) * Math.PI / 180;
  const a = Math.sin(dLat/2) ** 2 +
            Math.cos(lat1 * Math.PI / 180) * Math.cos(lat2 * Math.PI / 180) *
            Math.sin(dLng/2) ** 2;
  return R * 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1-a));
}
```

### SVY21 to WGS84 Conversion (for Carpark Data)

The HDB carpark dataset uses SVY21 projected coordinates. Use the `svy21` npm package or implement the conversion. Example mapping:
- SVY21 (30314.79, 31490.49) -> WGS84 (~1.302, ~103.854) — Albert Centre, Bugis

### Taxi Density Estimation

The taxi API returns ~1,539 positions. To estimate wait time:
- Count taxis within radius
- Density = count / (pi * radius^2) per km²
- High: >10/km², Medium: 3-10/km², Low: <3/km²
- Estimated wait: inversely proportional to density (high=2min, medium=5min, low=10min)

### Weather Area Matching

The 47 weather forecast areas provide good coverage. To match a lat/lng to a forecast area, find the nearest area centroid by haversine distance. The same approach works for the 62 rainfall stations.

### Region Classification

PM2.5 and PSI data use 5 regions: north, south, east, west, central. Each has a centroid lat/lng. Classify any location to the nearest region centroid.

---

## Pros vs. Option 1 (Region-based Weather + Transport)

### Advantages of Option 6

| Aspect | Option 6 (Location-centric) | Option 1 (Region-centric) |
|---|---|---|
| **Entity model** | Location (lat/lng) — universal, precise | Region (name) — coarse, limited to 5 or 47 areas |
| **Federation story** | "Any point on the map is queryable across domains" — elegant | "A region has weather and transport" — adequate but less natural |
| **Agent narrative** | "Help me get to X" — concrete, relatable | "What's happening in the Central region?" — abstract |
| **Spatial queries** | Nearest-N, radius search, along-route — rich | Area lookup — simpler but less interesting |
| **Visual impact** | Traffic camera images + taxi positions on a map | Weather icons + transport stats |
| **API count** | 7 APIs across 4 subgraphs | 4-5 APIs across 2-3 subgraphs |
| **Audience engagement** | High — everyone commutes, can relate | Medium — more analytical/dashboard feel |
| **Implementation complexity** | Higher — geospatial math, SVY21 conversion, GeoJSON parsing | Lower — simpler area-based lookups |

### Disadvantages of Option 6

- **More complex implementation**: Haversine calculations, SVY21 conversion, GeoJSON MultiPoint parsing
- **Carpark location challenge**: Requires pre-loading a static dataset and coordinate conversion to join with real-time data (but this actually *demonstrates* a real federation challenge — enriching sparse APIs with reference data)
- **Route queries are synthetic**: There's no real routing API; route decomposition would be approximate (straight-line waypoints). This is fine for demo purposes but should be called out
- **More subgraphs to build**: 4 subgraphs vs. 2-3, meaning more demo setup time
- **Entity key is a compound key**: `@key(fields: "lat lng")` with floating-point values requires care (rounding to ~6 decimal places for consistent resolution)

### Net Assessment

Option 6 is the stronger demo for a talk about **AI agents using GraphQL**. The commute agent story is immediately relatable, the "location as universal entity" concept is architecturally elegant, and 7 APIs across 4 subgraphs creates a more impressive federation composition. The additional implementation complexity is manageable and some of it (like the carpark join) actually showcases real-world federation patterns.

---

## Key Landmarks for Demo

For the live demo, use these well-known Singapore locations:

| Location | Lat | Lng | Why |
|---|---|---|---|
| Marina Bay Sands | 1.2834 | 103.8607 | Iconic, central, many nearby cameras + carparks |
| Orchard Road | 1.3048 | 103.8318 | Shopping district, high taxi density |
| Changi Airport | 1.3644 | 103.9915 | Edge of island, different weather zone |
| Jurong East | 1.3329 | 103.7436 | West side, industrial, different conditions |
| Raffles Place | 1.2840 | 103.8514 | CBD, peak hour traffic, many cameras |

A good demo flow:
1. Query Marina Bay Sands — show all 4 subgraphs responding
2. Query along route Orchard -> Marina Bay — show cameras along corridor
3. Compare taxi availability at CBD vs. suburban location
4. Show weather impact: "It's raining in City area, recommend covered transport"
