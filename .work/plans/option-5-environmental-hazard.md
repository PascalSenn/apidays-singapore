# Option 5: Environmental Hazard & Safety Monitor

## Theme / Agent Story

**"Monitor Singapore for environmental risks — if air quality drops or heavy rain starts, show me the affected areas, traffic conditions, and whether people should avoid outdoor activities."**

The agent is an **Environmental Safety Monitor** that continuously assesses conditions across Singapore's 5 regions. It answers questions like:

- "Is it safe for outdoor exercise in the east right now?"
- "Where is the haze worst and which direction is it moving?"
- "It's raining heavily in Jurong — show me traffic cameras and taxi availability so I can get people home."
- "Give me a full hazard assessment for all regions."

### Why This Is Compelling

1. **Real operational concern**: During haze season (typically June-October), PSI can exceed 300+ and schools close. The 2013 and 2015 haze events were national emergencies with PSI hitting 401. This is not a toy scenario.
2. **Multi-source composition is mandatory**: No single API gives you a safety assessment. You MUST combine air quality + weather + wind + transport to make actionable decisions. This is exactly what federation enables.
3. **Derived intelligence**: The GraphQL layer doesn't just proxy REST — it computes hazard levels, rain intensity categories, wind-based haze movement predictions, and outdoor safety advisories that no individual API provides. This is the "execution layer" story.
4. **Relatable to the audience**: Everyone at apidays Singapore has experienced haze season. This demo hits home.

---

## Subgraph Architecture (3 Subgraphs)

### Subgraph 1: Air Quality Service

**Owns the `Region` entity.** This is the authority on Singapore's 5 monitoring regions.

| API Endpoint | Data | Update Freq | Notes |
|---|---|---|---|
| `/v1/environment/pm25` | PM2.5 hourly readings per region | 1 hour | 5 regions, key haze indicator |
| `/v1/environment/psi` | Comprehensive PSI with all sub-indices | 1 hour | 5 regions, 12 reading types |

**What this subgraph provides:**
- Raw PM2.5 readings (hourly)
- Full PSI breakdown: `psi_twenty_four_hourly`, `pm25_sub_index`, `pm10_sub_index`, `o3_sub_index`, `co_sub_index`, `so2_sub_index`, `no2_one_hour_max`, plus 24-hour rolling averages
- **Derived: `hazardLevel`** — computed from PSI ranges (see below)
- **Derived: `healthAdvisory`** — text guidance based on hazard level
- **Derived: `outdoorActivitySafe`** — boolean flag for agents to act on

**PSI Ranges (derived by GraphQL layer):**

| PSI Range | Level | Advisory |
|-----------|-------|----------|
| 0-50 | GOOD | Normal activities |
| 51-100 | MODERATE | Reduce prolonged outdoor exertion if symptoms occur |
| 101-200 | UNHEALTHY | Avoid prolonged outdoor exertion |
| 201-300 | VERY_UNHEALTHY | Minimize outdoor activity |
| 301+ | HAZARDOUS | Avoid all outdoor activity. Schools may close. |

### Subgraph 2: Weather & Precipitation Service

**Extends `Region`** with weather forecasts, rainfall data, wind conditions, and derived alerts.

| API Endpoint | Data | Update Freq | Notes |
|---|---|---|---|
| `/v1/environment/2-hour-weather-forecast` | Forecast per area | 30 min | 47 named areas |
| `/v1/environment/24-hour-weather-forecast` | Forecast per region (3 periods) | 12 hours | 5 regions + general |
| `/v1/environment/4-day-weather-forecast` | Extended forecast | daily | National |
| `/v1/environment/rainfall` | 5-min rainfall totals | 5 min | 62 stations with lat/lng |
| `/v1/environment/wind-direction` | Wind direction in degrees | 1 min | 1 station (East Coast Parkway) |
| `/v1/environment/wind-speed` | Wind speed in knots | 1 min | 1 station (East Coast Parkway) |
| `/v1/environment/air-temperature` | Temperature in deg C | 1 min | 1 station |
| `/v1/environment/relative-humidity` | Humidity percentage | 1 min | 1 station |

**What this subgraph provides:**
- 2-hour forecasts for 47 areas (mapped to parent region)
- 24-hour regional forecasts with temperature/humidity/wind ranges
- 4-day national outlook
- Real-time rainfall readings from 62 stations (mapped to regions via lat/lng)
- Wind direction + speed (from East Coast Parkway station — national reference)
- **Derived: `rainIntensity`** — categorized from 5-min rainfall readings
- **Derived: `heavyRainAlert`** — boolean when any station in region exceeds threshold
- **Derived: `hazeMovement`** — wind direction + speed = predicted haze drift direction
- **Derived: `heatIndex`** — computed from temperature + humidity (outdoor safety factor)

**Rain Intensity Categories (derived):**

| 5-min Reading (mm) | Category | Significance |
|---|---|---|
| 0 | NONE | Dry |
| 0.1-0.5 | LIGHT | Safe for outdoor activities |
| 0.6-2.0 | MODERATE | Consider shelter |
| 2.1-5.0 | HEAVY | Seek shelter, flash flood risk |
| 5.0+ | TORRENTIAL | Flash flood warning, avoid low-lying areas |

**Wind-Based Haze Prediction (derived):**
- Wind from S/SW (160-250 degrees) during Jun-Oct = haze incoming from Sumatra fires
- Wind speed > 10 knots = faster dispersion (good)
- Wind speed < 5 knots = stagnant air (bad, haze accumulates)
- Current data shows wind from 186 degrees (S) at 7.4 knots — this IS a typical haze-carrying pattern

### Subgraph 3: Situational Awareness Service

**Extends `Region`** with visual confirmation and transport availability.

| API Endpoint | Data | Update Freq | Notes |
|---|---|---|---|
| `/v1/transport/traffic-images` | Camera snapshots | 20 sec | 90 cameras with lat/lng |
| `/v1/transport/taxi-availability` | Live taxi positions | 30 sec | ~1,500 taxi GPS coordinates |
| `/v1/environment/uv-index` | UV radiation index | 1 hour | National, hourly history |

**What this subgraph provides:**
- Traffic cameras filtered by region (visual proof of haze/rain conditions)
- Taxi availability count per region (computed from GPS coordinates using region bounding boxes)
- UV index with exposure category
- **Derived: `visibilityIndicator`** — cameras in the region give visual proof of conditions (haze visibility, wet roads)
- **Derived: `transportAvailability`** — taxi count per region as LOW/MODERATE/HIGH
- **Derived: `uvExposureLevel`** — categorized UV (Low/Moderate/High/Very High/Extreme)

**UV Index Categories (derived):**

| UV Index | Level | Advisory |
|---|---|---|
| 0-2 | LOW | No protection needed |
| 3-5 | MODERATE | Wear sunscreen |
| 6-7 | HIGH | Reduce sun exposure |
| 8-10 | VERY_HIGH | Avoid midday sun |
| 11+ | EXTREME | Stay indoors |

---

## Federation Entity Schema

```graphql
# ============================================
# SUBGRAPH 1: Air Quality Service
# ============================================

type Region @key(fields: "name") {
  name: RegionName!
  location: Coordinate!

  # Raw readings
  pm25Hourly: Int!
  psi: PSIReading!

  # Derived intelligence
  hazardLevel: HazardLevel!
  healthAdvisory: String!
  outdoorActivitySafe: Boolean!
}

enum RegionName { NORTH SOUTH EAST WEST CENTRAL }

enum HazardLevel { GOOD MODERATE UNHEALTHY VERY_UNHEALTHY HAZARDOUS }

type PSIReading {
  twentyFourHourly: Int!            # The headline number (0-500)
  pm25SubIndex: Int!
  pm25TwentyFourHourly: Int!
  pm10SubIndex: Int!
  pm10TwentyFourHourly: Int!
  o3SubIndex: Int!
  o3EightHourMax: Int!
  coSubIndex: Int!
  coEightHourMax: Float!
  so2SubIndex: Int!
  so2TwentyFourHourly: Int!
  no2OneHourMax: Int!
  dominantPollutant: String!        # Derived: which sub-index is highest
}

type Coordinate {
  latitude: Float!
  longitude: Float!
}

type Query {
  regions: [Region!]!
  region(name: RegionName!): Region
}

# ============================================
# SUBGRAPH 2: Weather & Precipitation Service
# ============================================

extend type Region @key(fields: "name") {
  name: RegionName! @external

  # Forecasts
  forecast24Hour: RegionForecast!
  forecastAreas: [AreaForecast!]!     # 2-hour forecasts for areas within this region
  forecast4Day: [DayForecast!]!

  # Real-time readings
  rainfallStations: [RainfallStation!]!
  wind: WindReading
  temperature: Float                   # deg C (from national station)
  relativeHumidity: Float              # percentage

  # Derived intelligence
  heavyRainAlert: Boolean!
  maxRainfall: RainfallReading         # Highest reading in region
  rainIntensity: RainIntensity!        # Worst intensity across stations in region
  hazeMovement: HazeMovement           # Wind-based haze drift prediction
  heatIndex: Float                     # Computed from temp + humidity
}

type RegionForecast {
  forecast: String!                    # e.g. "Thundery Showers"
  period: TimePeriod!
  temperature: Range
  relativeHumidity: Range
  wind: WindForecast
}

type AreaForecast {
  area: String!                        # e.g. "Ang Mo Kio"
  location: Coordinate!
  forecast: String!                    # e.g. "Partly Cloudy (Day)"
}

type RainfallStation {
  id: String!
  name: String!
  location: Coordinate!
  reading: Float!                      # mm in last 5 minutes
  intensity: RainIntensity!            # Derived category
}

type WindReading {
  direction: Float!                    # Degrees (0-360)
  directionCardinal: String!           # Derived: "N", "NE", "S", "SW", etc.
  speed: Float!                        # Knots
  speedKmh: Float!                     # Derived: converted to km/h
}

type HazeMovement {
  fromDirection: String!               # Where haze would come from
  severity: HazeRisk!                  # Based on wind direction + speed + season
  description: String!                 # "Wind from south at 7.4 knots — moderate haze transport risk from Sumatra"
}

enum RainIntensity { NONE LIGHT MODERATE HEAVY TORRENTIAL }
enum HazeRisk { LOW MODERATE HIGH CRITICAL }

type TimePeriod {
  start: String!
  end: String!
}

type Range {
  low: Float!
  high: Float!
}

type WindForecast {
  speed: Range!
  direction: String!
}

type DayForecast {
  date: String!
  forecast: String!
  temperature: Range!
  relativeHumidity: Range!
  wind: WindForecast!
}

# ============================================
# SUBGRAPH 3: Situational Awareness Service
# ============================================

extend type Region @key(fields: "name") {
  name: RegionName! @external

  # Traffic cameras in this region
  trafficCameras: [TrafficCamera!]!

  # Taxi availability
  availableTaxis: Int!
  transportAvailability: TransportLevel!   # Derived from taxi count

  # UV (national, attached to all regions)
  uvIndex: UVReading!
}

type TrafficCamera {
  cameraId: String!
  imageUrl: String!
  location: Coordinate!
  timestamp: String!
}

type UVReading {
  value: Int!
  level: UVLevel!                         # Derived category
  advisory: String!                       # Derived guidance text
  hourlyHistory: [UVHistoryPoint!]!
}

type UVHistoryPoint {
  timestamp: String!
  value: Int!
}

enum TransportLevel { LOW MODERATE HIGH }
enum UVLevel { LOW MODERATE HIGH VERY_HIGH EXTREME }
```

---

## The Money Query

This is the query an AI agent would execute to assess environmental hazards across Singapore:

```graphql
query EnvironmentalHazardAssessment {
  regions {
    name

    # From Air Quality subgraph
    hazardLevel
    outdoorActivitySafe
    healthAdvisory
    pm25Hourly
    psi {
      twentyFourHourly
      dominantPollutant
    }

    # From Weather subgraph
    forecast24Hour {
      forecast
      temperature { low high }
    }
    heavyRainAlert
    rainIntensity
    hazeMovement {
      fromDirection
      severity
      description
    }

    # From Situational Awareness subgraph
    trafficCameras {
      imageUrl
      location { latitude longitude }
    }
    availableTaxis
    transportAvailability
    uvIndex {
      value
      level
      advisory
    }
  }
}
```

### What the agent gets back (single request, ~3KB):

```json
{
  "data": {
    "regions": [
      {
        "name": "CENTRAL",
        "hazardLevel": "MODERATE",
        "outdoorActivitySafe": true,
        "healthAdvisory": "Reduce prolonged outdoor exertion if you experience symptoms",
        "pm25Hourly": 25,
        "psi": {
          "twentyFourHourly": 66,
          "dominantPollutant": "PM2.5"
        },
        "forecast24Hour": {
          "forecast": "Thundery Showers",
          "temperature": { "low": 25, "high": 35 }
        },
        "heavyRainAlert": false,
        "rainIntensity": "NONE",
        "hazeMovement": {
          "fromDirection": "South",
          "severity": "MODERATE",
          "description": "Wind from S at 7.4 knots — moderate haze transport risk from Sumatra"
        },
        "trafficCameras": [
          { "imageUrl": "https://images.data.gov.sg/api/traffic-images/...", "location": { "latitude": 1.3236, "longitude": 103.8588 } }
        ],
        "availableTaxis": 312,
        "transportAvailability": "HIGH",
        "uvIndex": {
          "value": 4,
          "level": "MODERATE",
          "advisory": "Wear sunscreen for outdoor activities"
        }
      }
    ]
  }
}
```

### Alternate Agent Queries

**"Is it safe to exercise outdoors in the east?"**
```graphql
query SafeToExercise {
  region(name: EAST) {
    outdoorActivitySafe
    hazardLevel
    healthAdvisory
    pm25Hourly
    rainIntensity
    heavyRainAlert
    uvIndex { level advisory }
    heatIndex
    forecastAreas {
      area
      forecast
    }
  }
}
```

**"Show me the worst region right now"** (agent iterates over all, finds max PSI)
```graphql
query WorstRegion {
  regions {
    name
    hazardLevel
    psi { twentyFourHourly }
    pm25Hourly
    rainIntensity
    hazeMovement { severity description }
  }
}
```

---

## How the REST-to-GraphQL Token Waste Story Plays

| Without GraphQL (raw REST) | With GraphQL |
|---|---|
| PM2.5 API returns all 5 regions, all metadata — agent parses JSON and extracts one region | Agent asks for one region, gets one region |
| PSI API returns 12 reading types x 5 regions = 60 values — agent needs 2 fields for 1 region | Agent gets `psi { twentyFourHourly dominantPollutant }` for east |
| Rainfall returns 62 stations — agent needs 5 in the east | `rainfallStations` pre-filtered to region |
| Traffic images returns 90 cameras — agent needs 8 in the east | `trafficCameras` pre-filtered to region |
| Taxi endpoint returns 1,500 GPS points as GeoJSON — agent needs a count per region | `availableTaxis: 312` — one integer |
| Agent calls 10 REST endpoints sequentially | **One GraphQL query, one HTTP request** |
| Agent receives ~500KB of JSON to parse | Agent receives ~3KB of exactly what it asked for |
| Agent must compute PSI meaning, rain severity, haze risk | GraphQL computes it: `hazardLevel: MODERATE`, `rainIntensity: HEAVY`, `hazeMovement.severity: HIGH` |

**The killer point**: Without GraphQL, the agent needs to understand PSI scales, rain thresholds, wind patterns, and regional geography. With the federation layer, the agent gets pre-computed, actionable intelligence. The GraphQL layer IS the execution layer.

---

## Derived Fields / Value-Add (The "Execution Layer" Argument)

These fields do NOT exist in any REST API. The GraphQL layer computes them:

| Derived Field | Source APIs | Computation |
|---|---|---|
| `hazardLevel` | PSI | Map `psi_twenty_four_hourly` to enum using NEA ranges |
| `healthAdvisory` | PSI | Human-readable text based on hazard level |
| `outdoorActivitySafe` | PSI + UV + Rainfall | Composite: PSI < 100 AND UV < 8 AND no heavy rain |
| `dominantPollutant` | PSI | Compare all sub-indices, return highest |
| `rainIntensity` | Rainfall | Categorize 5-min readings into severity buckets |
| `heavyRainAlert` | Rainfall | Any station in region > 2mm/5min |
| `maxRainfall` | Rainfall | Highest reading among stations in region |
| `hazeMovement` | Wind direction + speed | Direction analysis + speed assessment + seasonal risk |
| `heatIndex` | Temperature + humidity | Standard heat index formula |
| `directionCardinal` | Wind direction | Convert degrees to N/NE/E/SE/S/SW/W/NW |
| `speedKmh` | Wind speed | Convert knots to km/h |
| `transportAvailability` | Taxi positions | Count taxis in region bounding box, categorize |
| `uvExposureLevel` | UV index | Map value to WHO exposure categories |

This is **13 derived fields** that transform raw sensor data into agent-actionable intelligence. This is the demo's thesis: GraphQL federation isn't just a data aggregator — it's a computation layer that makes AI agents smarter.

---

## Geographic Hierarchy

The federation naturally handles three levels of geographic granularity:

```
Region (5)           ← PM2.5, PSI, 24-hour forecast, derived hazard levels
  └─ Area (47)       ← 2-hour forecast, mapped to parent region
       └─ Station (62+) ← Rainfall, wind, temperature (mapped to region via lat/lng)
```

**Region bounding boxes** (approximate, for mapping stations/cameras/taxis to regions):

| Region | Lat Range | Lng Range |
|---|---|---|
| North | 1.38-1.47 | 103.73-103.87 |
| South | 1.24-1.32 | 103.77-103.87 |
| East | 1.29-1.39 | 103.87-104.05 |
| West | 1.29-1.39 | 103.60-103.77 |
| Central | 1.29-1.39 | 103.77-103.87 |

These are used at runtime to:
- Filter 90 traffic cameras into ~15-20 per region
- Count ~1,500 taxis per region
- Aggregate 62 rainfall stations into regional readings

---

## API Details Table (Confirmed, No Auth Required)

| # | Endpoint | Update Freq | Geo Dimension | Subgraph | Response Size |
|---|---|---|---|---|---|
| 1 | `/v1/environment/pm25` | 1 hour | 5 regions | Air Quality | ~500B |
| 2 | `/v1/environment/psi` | 1 hour | 5 regions, 12 reading types | Air Quality | ~2KB |
| 3 | `/v1/environment/2-hour-weather-forecast` | 30 min | 47 areas | Weather | ~5KB |
| 4 | `/v1/environment/24-hour-weather-forecast` | 12 hours | 5 regions, 3 periods | Weather | ~2KB |
| 5 | `/v1/environment/4-day-weather-forecast` | daily | national | Weather | ~1KB |
| 6 | `/v1/environment/rainfall` | 5 min | 62 stations | Weather | ~8KB |
| 7 | `/v1/environment/wind-direction` | 1 min | 1 station | Weather | ~300B |
| 8 | `/v1/environment/wind-speed` | 1 min | 1 station | Weather | ~300B |
| 9 | `/v1/environment/air-temperature` | 1 min | 1 station | Weather | ~300B |
| 10 | `/v1/environment/relative-humidity` | 1 min | 1 station | Weather | ~300B |
| 11 | `/v1/transport/traffic-images` | 20 sec | 90 cameras | Situational | ~30KB |
| 12 | `/v1/transport/taxi-availability` | 30 sec | ~1,500 coordinates | Situational | ~50KB |
| 13 | `/v1/environment/uv-index` | 1 hour | national, hourly history | Situational | ~500B |

**Total: 13 APIs across 3 subgraphs** (10 environment + 2 transport + 1 UV)

### API Notes

- **Wind direction/speed, temperature, humidity**: Only 1 station each (East Coast Parkway, S107). Treated as national reference values. Limited geo granularity but still useful for haze movement prediction.
- **No dengue/flood APIs**: Checked endpoints for `/v1/dengue`, `/v1/flood`, etc. — all return 403. These datasets exist on data.gov.sg as static downloads but not as real-time APIs.
- **4-day forecast**: Available and useful for extended outlook, but national-level only (no regional breakdown).

---

## Pros vs Option 1

| Dimension | Option 5 (Hazard Monitor) | Option 1 (Plan My Day) |
|---|---|---|
| **Narrative strength** | Strong. Haze season is a real national concern. Audience relates immediately. | Good. "Plan my day" is relatable but generic. |
| **Federation motivation** | Essential. Safety assessment REQUIRES composing air quality + weather + transport. No single API suffices. | Good. Composing weather + transport is useful but optional — you could just check two apps. |
| **Derived fields** | 13 computed fields. The GraphQL layer adds genuine intelligence (hazard levels, haze prediction, safety advisories). | ~3-4 derived fields. Mostly data aggregation. |
| **Demo drama** | High. "PSI is 250 in the west, haze moving northeast, taxis scarce — avoid outdoor activity" is visceral. | Low-medium. "It's sunny in the east, 15 taxis nearby" is informative but not urgent. |
| **Talk thesis alignment** | Perfect. "GraphQL as the execution layer" = the layer that COMPUTES safety, not just proxies data. | Decent. Shows composition but less about computation. |
| **Implementation complexity** | Medium. 13 APIs, geo-mapping logic, derived field computations. | Medium. 14 APIs (includes carpark), similar geo-mapping. |
| **Number of APIs** | 13 (drops carpark-availability, focused on safety) | 14 |
| **Entity design** | Cleaner. Region is the natural entity; areas and stations are nested. | Similar. Region + Area entities. |
| **Risk** | Wind data limited to 1 station — haze movement prediction is directionally useful but not granular. Need to acknowledge this in demo. | Carpark data is huge (1,989) — good for token waste story but slow to fetch. |

### Verdict

Option 5 is stronger for the talk because:
1. The "execution layer" thesis is best demonstrated when the layer COMPUTES something the raw APIs cannot — hazard levels, safety advisories, and haze movement prediction are exactly that.
2. The audience will viscerally understand haze season. It's not abstract.
3. The agent story writes itself: "Is it safe to go outside?" is a question every Singaporean has asked during haze season.

---

## Implementation Notes

### Region-to-Station Mapping
Rainfall stations and traffic cameras must be mapped to regions at runtime using lat/lng bounding boxes. This is a simple point-in-box check. The 5 region label_locations from the PM2.5/PSI APIs provide center points; bounding boxes can be hardcoded or derived.

### Caching Strategy
- PM2.5/PSI: Cache 5 min (updates hourly)
- Rainfall: Cache 1 min (updates every 5 min, but 62 stations = useful to cache)
- Traffic images: Cache 30 sec (updates every 20 sec)
- Taxi availability: Cache 15 sec (updates every 30 sec)
- Forecasts: Cache 15 min (updates every 30 min to 12 hours)

### Live Data Behavior (observed 2026-04-05 15:00 SGT)
- PM2.5: west=19, east=9, central=25, south=8, north=8
- PSI 24hr: west=62, east=58, central=66, south=51, north=54 (all MODERATE)
- UV: 4 (MODERATE, afternoon reading)
- Wind: 186 degrees (S) at 7.4 knots — from the south, typical inter-monsoon pattern
- Rainfall: 0mm across all stations (dry at time of check)
- Taxis: 1,539 available
- Traffic cameras: 90 active
- 24hr forecast: Thundery Showers across all regions (afternoon), Cloudy (evening)
