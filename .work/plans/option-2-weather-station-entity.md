# Option 2: Weather Station as Federation Entity

## Theme / Agent Story

**"Station S50 — What's happening at Clementi Road right now?"**

An AI agent treating weather stations as first-class citizens. Instead of asking about a region, the agent asks about a *specific sensor location* and the gateway assembles rainfall, temperature, humidity, wind, the nearest 2-hour forecast, air quality for the surrounding region, traffic cameras nearby, and local taxi availability — all from a single query.

**The pitch**: A weather station is a physical thing in the real world. It has a location, and that location connects it to everything around it — the forecast area it sits in, the air quality region it belongs to, the traffic cameras on nearby roads, and the taxis driving past. Federation lets each subgraph contribute what it knows about that station without any of them needing to know about each other.

**Agent prompt**: *"I'm planning a cycling route through Clementi. What are conditions like at station S50 right now — temperature, rain, wind? What's the forecast for the next 2 hours? Show me the nearest traffic camera so I can see road conditions."*

---

## API Research Findings

### Station Overlap Across APIs

This is the critical finding that shapes the architecture:

| API | Station Count | Station IDs (sorted) |
|-----|--------------|----------------------|
| **Rainfall** | 62 | S06, S07, S08, S102, S104, S106, S107, S108, S109, S111-S123, S201-S230, S24, S33, S35, S40, S43, S44, S50, S60, S64, S66, S69, S71, S77-S94, S900 |
| **Air Temperature** | 15 | S06, S102, S104, S106, S107, S109, S111, S115, S116, S117, S24, S43, S44, S50, S60 |
| **Relative Humidity** | 15 | S06, S102, S104, S106, S107, S109, S111, S115, S116, S117, S24, S43, S44, S50, S60 |
| **Wind Direction** | 15 | S06, S104, S106, S107, S108, S109, S111, S115, S116, S117, S121, S43, S44, S50, S60 |
| **Wind Speed** | 15 | S06, S104, S106, S107, S108, S109, S111, S115, S116, S117, S121, S43, S44, S50, S60 |
| **2-Hour Forecast** | 47 areas | Area names with lat/lng (no station IDs — spatial join required) |
| **PM2.5** | 5 regions | north, south, east, west, central (with lat/lng centroids) |
| **PSI** | 5 regions | north, south, east, west, central (same as PM2.5) |
| **Traffic Images** | 90 cameras | Camera IDs with lat/lng (spatial join to stations) |
| **Taxi Availability** | ~1,500 GPS points | GeoJSON MultiPoint (spatial density calculation) |

**Key overlap numbers:**
- **13 "core" stations** appear in ALL five weather APIs (rainfall + temp + humidity + wind dir + wind speed): S06, S104, S106, S107, S109, S111, S115, S116, S117, S43, S44, S50, S60
- **16 stations** appear in both rainfall AND at least one atmospheric API
- **46 stations** are rainfall-only (no temperature/humidity/wind data)
- **1 station** (S121) appears in wind APIs but not rainfall

**Important caveat**: The atmospheric APIs (temperature, humidity, wind) return varying station counts depending on time of day. At the current moment they may return as few as 1 station (S107), but at noon they return all 15. The `date_time` parameter controls this. The demo should use `date_time` set to a recent noon for reliable data across all 15 stations.

### Station-to-Forecast-Area Mapping (Spatial)

Stations must be mapped to forecast areas by geographic proximity. Example mappings for core stations:

| Station | Name | Lat/Lng | Nearest Forecast Area |
|---------|------|---------|----------------------|
| S50 | Clementi Road | 1.3337, 103.7768 | Clementi (1.315, 103.76) |
| S109 | Ang Mo Kio Ave 5 | 1.3764, 103.8492 | Ang Mo Kio (1.375, 103.839) |
| S107 | East Coast Parkway | 1.3135, 103.9625 | Bedok (1.321, 103.924) |
| S111 | Scotts Road | 1.31055, 103.8365 | City (1.292, 103.844) |
| S60 | Sentosa | 1.25, 103.8279 | Sentosa (1.243, 103.832) |
| S104 | Woodlands Ave 9 | 1.44387, 103.78538 | Woodlands (1.432, 103.787) |
| S06 | Paya Lebar Airport | 1.3524, 103.9007 | Paya Lebar (1.358, 103.914) |
| S43 | Kim Chuan Road | 1.3399, 103.8878 | Geylang (1.318, 103.884) |

### Station-to-Region Mapping (for PM2.5 / PSI)

Region assignment based on lat/lng proximity to region centroids:

| Region | Centroid | Example Stations |
|--------|----------|-----------------|
| north (1.418, 103.82) | | S104 (Woodlands), S106 (Pulau Ubin) |
| south (1.296, 103.82) | | S111 (Scotts Rd), S60 (Sentosa) |
| east (1.357, 103.94) | | S107 (East Coast), S24 (Upper Changi), S06 (Paya Lebar) |
| west (1.357, 103.70) | | S115 (Tuas South), S116 (West Coast), S117 (Banyan), S44 (Nanyang) |
| central (1.357, 103.82) | | S109 (Ang Mo Kio), S43 (Kim Chuan), S50 (Clementi) |

---

## Subgraph Architecture

### Subgraph 1: Station Registry (owns the entity)

**APIs consumed:**
- Rainfall metadata (`/v1/environment/rainfall` → `metadata.stations`)
- Air Temperature metadata (`/v1/environment/air-temperature` → `metadata.stations`)
- Wind metadata (`/v1/environment/wind-speed` → `metadata.stations`)

This subgraph is the **source of truth** for station identity. It unions station metadata from all weather APIs to build a complete registry of 63 unique stations.

**Responsibilities:**
- Defines `WeatherStation` as a federation entity with `id` as the key
- Provides station name, device ID, and geographic location
- Computes derived spatial mappings: nearest forecast area, enclosing air quality region
- Exposes query entry points: `station(id)`, `stations`, `stationsNear(lat, lng, radius)`

### Subgraph 2: Atmospheric Readings (extends entity)

**APIs consumed:**
- `/v1/environment/air-temperature` (15 stations at noon)
- `/v1/environment/relative-humidity` (15 stations at noon)
- `/v1/environment/wind-direction` (15 stations at noon)
- `/v1/environment/wind-speed` (15 stations at noon)

**Responsibilities:**
- Extends `WeatherStation` with `atmosphere` field
- Returns null for stations that don't have atmospheric sensors (the 46 rainfall-only stations)
- Groups temperature, humidity, and wind into a cohesive `AtmosphericReading` type

### Subgraph 3: Precipitation & Forecast (extends entity)

**APIs consumed:**
- `/v1/environment/rainfall` (62 stations)
- `/v1/environment/2-hour-weather-forecast` (47 areas)
- `/v1/environment/pm25` (5 regions)
- `/v1/environment/psi` (5 regions)

**Responsibilities:**
- Extends `WeatherStation` with `rainfall`, `forecast`, and `airQuality` fields
- Maps station lat/lng to nearest forecast area (spatial join, precomputed)
- Maps station lat/lng to air quality region (north/south/east/west/central)

### Subgraph 4: Nearby Transport (extends entity)

**APIs consumed:**
- `/v1/transport/traffic-images` (90 cameras with lat/lng)
- `/v1/transport/taxi-availability` (~1,500 GPS points)

**Responsibilities:**
- Extends `WeatherStation` with `nearbyTransport` field
- Finds traffic cameras within a configurable radius of the station
- Counts taxis within a radius to give a "taxi density" indicator
- Returns camera images, timestamps, and distance from station

---

## Federation Entity Schema

```graphql
# ============================================
# SUBGRAPH 1: Station Registry
# ============================================

type Query {
  """Look up a single station by its ID (e.g. "S50")"""
  station(id: ID!): WeatherStation

  """List all weather stations, optionally filtered"""
  stations(hasAtmosphericSensors: Boolean): [WeatherStation!]!

  """Find stations near a geographic point"""
  stationsNear(lat: Float!, lng: Float!, radiusKm: Float = 5.0): [WeatherStation!]!
}

type WeatherStation @key(fields: "id") {
  id: ID!
  deviceId: String!
  name: String!
  location: GeoLocation!

  """The nearest 2-hour forecast area for this station"""
  forecastArea: String!

  """The air quality region (north/south/east/west/central)"""
  airQualityRegion: String!
}

type GeoLocation {
  latitude: Float!
  longitude: Float!
}

# ============================================
# SUBGRAPH 2: Atmospheric Readings
# ============================================

type WeatherStation @key(fields: "id") {
  id: ID!
  """Null if this station doesn't have atmospheric sensors"""
  atmosphere: AtmosphericReading
}

type AtmosphericReading {
  temperature: SensorReading
  humidity: SensorReading
  wind: WindReading
  timestamp: String!
}

type SensorReading {
  value: Float!
  unit: String!
}

type WindReading {
  speed: SensorReading!
  direction: SensorReading!
}

# ============================================
# SUBGRAPH 3: Precipitation & Forecast
# ============================================

type WeatherStation @key(fields: "id") {
  id: ID!
  rainfall: RainfallReading
  forecast: AreaForecast
  airQuality: AirQualityReading
}

type RainfallReading {
  """Rainfall in mm over the last 5 minutes"""
  value: Float!
  unit: String!
  timestamp: String!
}

type AreaForecast {
  """The forecast area name this station maps to"""
  area: String!
  """e.g. "Thundery Showers", "Partly Cloudy (Day)" """
  forecast: String!
  validPeriod: TimePeriod!
}

type TimePeriod {
  start: String!
  end: String!
}

type AirQualityReading {
  region: String!
  pm25OneHourly: Int!
  psiTwentyFourHourly: Int!
  pm10TwentyFourHourly: Int!
  timestamp: String!
}

# ============================================
# SUBGRAPH 4: Nearby Transport
# ============================================

type WeatherStation @key(fields: "id") {
  id: ID!
  nearbyTransport(radiusKm: Float = 2.0): NearbyTransport!
}

type NearbyTransport {
  trafficCameras: [TrafficCamera!]!
  taxiDensity: TaxiDensity!
}

type TrafficCamera {
  cameraId: String!
  imageUrl: String!
  distanceKm: Float!
  location: GeoLocation!
  timestamp: String!
}

type TaxiDensity {
  """Number of available taxis within the radius"""
  count: Int!
  radiusKm: Float!
}
```

---

## Example "Money Query"

This is the query the demo builds towards — a single GraphQL query that hits all 4 subgraphs and 8+ REST APIs:

```graphql
query StationBriefing {
  station(id: "S50") {
    # --- Subgraph 1: Station Registry ---
    name                    # "Clementi Road"
    location {
      latitude              # 1.3337
      longitude             # 103.7768
    }
    forecastArea            # "Clementi"
    airQualityRegion        # "central"

    # --- Subgraph 2: Atmospheric ---
    atmosphere {
      temperature { value unit }   # 33.2 "celsius"
      humidity { value unit }      # 68.5 "%"
      wind {
        speed { value unit }       # 7.4 "knots"
        direction { value unit }   # 190 "degrees"
      }
      timestamp
    }

    # --- Subgraph 3: Precipitation & Forecast ---
    rainfall { value unit timestamp }   # 0 "mm"
    forecast {
      area                  # "Clementi"
      forecast              # "Thundery Showers"
    }
    airQuality {
      region                # "central"
      pm25OneHourly         # 25
      psiTwentyFourHourly   # 66
    }

    # --- Subgraph 4: Nearby Transport ---
    nearbyTransport(radiusKm: 3.0) {
      trafficCameras {
        cameraId
        imageUrl
        distanceKm
      }
      taxiDensity {
        count               # 47
        radiusKm            # 3.0
      }
    }
  }
}
```

**What the agent does with this**: *"At Clementi Road station it's 33.2C with 68.5% humidity and a south wind at 7.4 knots. No rain currently but thundery showers are forecast for the next 2 hours. Air quality is moderate (PSI 66, PM2.5 25). There are 3 traffic cameras nearby and 47 available taxis within 3km."*

---

## Pros vs Option 1 (Region-Based Entity)

### Pros of Weather Station Entity

| Advantage | Detail |
|-----------|--------|
| **Natural entity** | A station is a real physical thing with a unique ID — more intuitive than an abstract "region" |
| **Shared IDs across APIs** | 13 core stations share the exact same `station_id` across 5 different REST APIs — this is genuine real-world federation, not synthetic |
| **Richer spatial story** | Station location enables "what's nearby?" queries — traffic cameras, taxis, forecast areas — demonstrating geo-spatial federation |
| **More subgraph boundaries** | 4 subgraphs with clear domain ownership vs what might feel like 2-3 for regions |
| **Agent-friendly** | "Tell me about station S50" is a more natural agent query than "Tell me about the west region" — stations map to specific places people care about |
| **Demonstrates nullable federation** | 46 of 62 stations have no atmospheric data — shows how federation handles partial data gracefully (atmosphere: null) |
| **Good demo pacing** | Can start simple (just station + rainfall) and layer on subgraphs one at a time |

### Cons of Weather Station Entity

| Disadvantage | Detail |
|--------------|--------|
| **Spatial joins are hand-wavy** | Mapping stations to forecast areas and traffic cameras requires haversine distance calculation — works, but is baked-in logic rather than a true API join |
| **Atmospheric API instability** | Temperature/humidity/wind APIs return varying station counts by time of day (1 station at some times, 15 at noon). Demo must pin `date_time` to noon or use cached data |
| **PM2.5/PSI don't use station IDs** | Air quality data is at the region level (5 regions), not station level. The mapping is a geo lookup, not a shared key |
| **62 stations is a lot** | For a demo, you need to pick a small handful of "hero" stations to focus on. The audience won't care about all 62 |
| **Traffic/taxi is proximity-based** | The transport subgraph doesn't share any keys with weather — it's purely geo-spatial. Less of a "federation join" and more of a "computed field" |

### vs Option 1 (Region Entity)

| Dimension | Option 1 (Region) | Option 2 (Station) |
|-----------|-------------------|---------------------|
| Entity naturalness | Abstract (5 regions) | Physical (62 stations) |
| Federation key sharing | PM2.5 + PSI share region names | 5 APIs share station IDs |
| Number of useful subgraphs | 2-3 | 4 |
| Spatial complexity | Low (5 fixed regions) | Higher (lat/lng joins) |
| Agent story strength | "How's the west?" (vague) | "How's Clementi Road?" (specific) |
| Demo reliability | Stable (regions always have data) | Needs `date_time` pinning for atmospheric |
| Audience wow factor | Moderate | Higher — maps, cameras, taxis |

---

## API Details Table

| API Endpoint | Response Shape | Key Fields | Update Frequency | Notes |
|---|---|---|---|---|
| `/v1/environment/rainfall` | `metadata.stations[]` + `items[].readings[]` | `station_id`, `value` (mm) | Every 5 min | 62 stations, very reliable |
| `/v1/environment/air-temperature` | `metadata.stations[]` + `items[].readings[]` | `station_id`, `value` (celsius) | Every 1 min | 15 stations at noon, as few as 1 off-peak. Use `date_time` param |
| `/v1/environment/relative-humidity` | `metadata.stations[]` + `items[].readings[]` | `station_id`, `value` (%) | Every 1 min | Same 15 stations as temperature |
| `/v1/environment/wind-direction` | `metadata.stations[]` + `items[].readings[]` | `station_id`, `value` (degrees) | Every 1 min | 15 stations, slightly different set (includes S108, S121; excludes S24, S102) |
| `/v1/environment/wind-speed` | `metadata.stations[]` + `items[].readings[]` | `station_id`, `value` (knots) | Every 1 min | Same stations as wind-direction |
| `/v1/environment/2-hour-weather-forecast` | `area_metadata[]` + `items[].forecasts[]` | `area` (name), `forecast` (text) | Every 30 min | 47 named areas with lat/lng. Spatial join to stations |
| `/v1/environment/pm25` | `region_metadata[]` + `items[].readings.pm25_one_hourly` | Region names (n/s/e/w/central), value | Every 1 hour | 5 regions. Map station to nearest region |
| `/v1/environment/psi` | `region_metadata[]` + `items[].readings.*` | Region names, multiple indices | Every 1 hour | Same 5 regions. Rich data: O3, PM10, PM2.5, CO, SO2, NO2, PSI |
| `/v1/transport/traffic-images` | `items[].cameras[]` | `camera_id`, `image` (URL), `location` | Every 1-5 min | 90 cameras with lat/lng. Spatial proximity to stations |
| `/v1/transport/taxi-availability` | GeoJSON `FeatureCollection` with `MultiPoint` | `coordinates[]` ([lng, lat] pairs) | Every 30 sec | ~1,500 GPS points. Count within radius of station |

---

## Implementation Notes

### Demo Hero Stations

For the talk, focus on these 5 stations that have rich data across all APIs and map well to recognizable Singapore locations:

1. **S50 — Clementi Road** (1.3337, 103.7768) — near NUS, maps to "Clementi" forecast area, "central" region
2. **S107 — East Coast Parkway** (1.3135, 103.9625) — always has data (even off-peak), maps to "Bedok", "east" region
3. **S109 — Ang Mo Kio Ave 5** (1.3764, 103.8492) — heartland, maps to "Ang Mo Kio", "central" region
4. **S111 — Scotts Road** (1.31055, 103.8365) — Orchard area, maps to "City"/"Tanglin", "south" region
5. **S104 — Woodlands Ave 9** (1.44387, 103.78538) — north, maps to "Woodlands", "north" region

### Handling the `date_time` Quirk

The atmospheric APIs return fewer stations outside peak hours. Two approaches:
1. **Pin to noon**: Always query with `date_time=2026-04-05T12:00:00` for demo reliability
2. **Graceful nulls**: Let the schema handle it — `atmosphere` is nullable, so stations that don't report just return `null`. This actually *strengthens* the federation story ("not every subgraph has data for every entity, and that's fine")

### Spatial Join Strategy

For mapping stations to forecast areas, traffic cameras, and regions:
- **Precompute at startup**: Load all 47 forecast area locations and 5 region centroids; for each of 63 stations, compute nearest forecast area and containing region using haversine distance
- **Traffic cameras at query time**: The 90 camera positions change slowly; filter by distance at query time (haversine within radius)
- **Taxi density at query time**: Count GPS points within radius; this data is real-time so must be computed per-request
