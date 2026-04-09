# Option 3: Traffic Camera as Entity + Situational Awareness

## Theme / Agent Story

**"Street-Level Intelligence"** — An AI agent is monitoring Singapore's road network. It picks a traffic camera, sees the live image, and instantly knows the weather, air quality, rainfall, parking availability, and taxi density at that exact location. The agent can answer: *"Camera 1701 on CTE shows heavy traffic — is it raining there? Is the air safe? Are there carparks nearby with space? How many taxis are in the area?"*

This is compelling because:
- **Traffic cameras have IMAGES** — the most tangible, visual data in the entire data.gov.sg catalog
- Every camera has precise lat/lng, making it a natural spatial anchor for cross-API enrichment
- The "situational awareness" framing maps directly to how autonomous agents reason about the physical world
- Federation adds real value: no single API owns "conditions at this location"

---

## API Details Table

| API Endpoint | Records | Has Lat/Lng | Update Freq | Key Fields |
|---|---|---|---|---|
| `/transport/traffic-images` | 90 cameras | Yes (per camera) | ~1 min | `camera_id`, `location.{latitude,longitude}`, `image` (URL), `image_metadata.{width,height}`, `timestamp` |
| `/environment/2-hour-weather-forecast` | 47 areas | Yes (per area centroid) | 30 min | `area`, `forecast` (text like "Thundery Showers"), `area_metadata[].label_location` |
| `/environment/rainfall` | 62 stations | Yes (per station) | 5 min | `station_id`, `name`, `location`, `readings[].value` (mm) |
| `/environment/pm25` | 5 regions | Yes (region centroids) | 1 hour | `readings.pm25_one_hourly.{north,south,east,west,central}` |
| `/environment/psi` | 5 regions | Yes (region centroids) | 1 hour | 12 reading types incl. `psi_twenty_four_hourly`, `pm25_sub_index`, `o3_sub_index`, etc. |
| `/transport/carpark-availability` | ~1,991 carparks | **No** | 1 min | `carpark_number`, `carpark_info[].{total_lots,lots_available,lot_type}` |
| `/transport/taxi-availability` | ~1,500 taxis | Yes (GeoJSON MultiPoint) | 30 sec | Array of `[lng, lat]` coordinates |

### Critical Note: Carpark Location Gap

The carpark-availability API returns `carpark_number` (e.g., "HE12", "HLM") but **no lat/lng coordinates**. To place carparks on a map and compute proximity to cameras, we need a static cross-reference dataset:

- **Option A (Recommended)**: Use the [HDB Carpark Information dataset](https://data.gov.sg/datasets?query=carpark+information) which maps carpark numbers to SVY21 coordinates (x_coord, y_coord). Convert SVY21 to WGS84 lat/lng at build time. This covers HDB carparks (~1,600 of the ~2,000).
- **Option B**: Pre-build a lookup table of the ~50 carparks nearest to each camera (computed offline). Ship as static data in the subgraph.
- **Option C**: Drop carparks from the demo and focus on taxis (which have perfect lat/lng data). This simplifies the demo at the cost of one less federation feature.

**Recommendation**: Use Option B for the demo — a static lookup keeps it self-contained and avoids a second dataset dependency. Show 5 nearest carparks per camera.

---

## Subgraph Breakdown

### Subgraph 1: Traffic (Entity Owner)

**API**: `/transport/traffic-images`

Owns the `TrafficCamera` entity. This is the anchor — every other subgraph extends it.

**Responsibilities**:
- Serve all 90 cameras with ID, location, image URL, timestamp
- Support queries: all cameras, single camera by ID, cameras filtered by bounding box
- The `image` field is a URL to a live JPEG (1920x1080) — agents/UIs fetch it directly

### Subgraph 2: Local Weather

**APIs**: `/environment/2-hour-weather-forecast` + `/environment/rainfall`

Extends `TrafficCamera` with hyperlocal weather conditions at that camera's location.

**Responsibilities**:
- Map each camera's lat/lng to the **nearest forecast area** (47 areas, nearest by haversine distance — typically < 3km)
- Map each camera's lat/lng to the **nearest rainfall station** (62 stations with precise lat/lng)
- Return forecast text + rainfall reading in mm

**Mapping strategy**: Pure nearest-neighbor by haversine distance. Pre-computed at startup or computed per-request (47 areas + 62 stations is trivially fast to scan).

### Subgraph 3: Air Quality

**APIs**: `/environment/pm25` + `/environment/psi`

Extends `TrafficCamera` with air quality data for the region containing that camera.

**Responsibilities**:
- Map each camera to one of 5 regions: north, south, east, west, central
- Region assignment: nearest region centroid by haversine (the 5 centroids are well-distributed)
- Return PM2.5 hourly reading + PSI 24-hour reading + sub-indices

**Mapping strategy**: The 5 regions have fixed centroids. Each camera maps to exactly one region. This is coarser than weather (5 regions vs 47 areas) but matches how the government publishes air quality data.

### Subgraph 4: Nearby Transport

**APIs**: `/transport/taxi-availability` + `/transport/carpark-availability` (+ static carpark location data)

Extends `TrafficCamera` with transport options near that camera.

**Responsibilities**:
- Count taxis within a configurable radius (default 1km) of the camera's lat/lng
- Find N nearest carparks and their availability (lots available / total lots)
- Taxi data is real-time GeoJSON with ~1,500 coordinate pairs — filter by bounding box then haversine

**Mapping strategy**:
- Taxis: Bounding-box pre-filter on the ~1,500 coordinates, then exact haversine for candidates within the box. O(n) scan but n=1,500 is trivial.
- Carparks: Static lookup table mapping each camera_id to its 5 nearest carpark_numbers (pre-computed from HDB dataset). At runtime, just filter the carpark-availability response by those numbers.

---

## Federation Entity Schema

```graphql
# ============================================================
# Subgraph 1: Traffic (entity owner)
# ============================================================

type Query {
  """All traffic cameras, optionally filtered by bounding box"""
  trafficCameras(bounds: BoundingBoxInput): [TrafficCamera!]!

  """Single camera by ID"""
  trafficCamera(id: ID!): TrafficCamera
}

type TrafficCamera @key(fields: "id") {
  id: ID!                        # e.g. "1701"
  location: Location!
  imageUrl: String!              # Live JPEG URL (1920x1080)
  timestamp: DateTime!           # When the image was captured
  imageMetadata: ImageMetadata
}

type Location {
  latitude: Float!
  longitude: Float!
}

type ImageMetadata {
  width: Int!
  height: Int!
}

input BoundingBoxInput {
  north: Float!
  south: Float!
  east: Float!
  west: Float!
}

scalar DateTime

# ============================================================
# Subgraph 2: Local Weather
# ============================================================

type TrafficCamera @key(fields: "id") @extends {
  id: ID! @external
  weather: CameraWeather
}

type CameraWeather {
  """2-hour forecast for the nearest area (e.g. "Thundery Showers")"""
  forecast: String!

  """Name of the nearest forecast area"""
  forecastArea: String!

  """Distance from camera to forecast area centroid in km"""
  forecastDistanceKm: Float!

  """Rainfall at nearest station"""
  rainfall: RainfallReading
}

type RainfallReading {
  """Rainfall in mm (0 = no rain)"""
  value: Float!

  """Name of the nearest rainfall station"""
  stationName: String!

  """Station ID"""
  stationId: String!

  """Distance from camera to station in km"""
  distanceKm: Float!
}

# ============================================================
# Subgraph 3: Air Quality
# ============================================================

type TrafficCamera @key(fields: "id") @extends {
  id: ID! @external
  airQuality: CameraAirQuality
}

type CameraAirQuality {
  """Which region this camera falls in"""
  region: Region!

  """PM2.5 one-hourly reading (micrograms/m3)"""
  pm25: Int!

  """PSI 24-hour reading"""
  psi: Int!

  """Health advisory based on PSI"""
  healthAdvisory: String!

  """Detailed PSI sub-indices"""
  subIndices: PSISubIndices
}

type PSISubIndices {
  o3SubIndex: Int
  pm10SubIndex: Int
  pm25SubIndex: Int
  coSubIndex: Int
  so2SubIndex: Int
  no2OneHourMax: Int
}

enum Region {
  NORTH
  SOUTH
  EAST
  WEST
  CENTRAL
}

# ============================================================
# Subgraph 4: Nearby Transport
# ============================================================

type TrafficCamera @key(fields: "id") @extends {
  id: ID! @external
  nearbyTransport: NearbyTransport
}

type NearbyTransport {
  """Taxis within radius of this camera"""
  taxis: TaxiDensity!

  """Nearest carparks with availability"""
  carparks: [NearbyCarpark!]!
}

type TaxiDensity {
  """Number of available taxis within the radius"""
  count: Int!

  """Search radius in km"""
  radiusKm: Float!

  """Individual taxi locations (capped at 50 for performance)"""
  positions: [Location!]!
}

type NearbyCarpark {
  """Carpark identifier (e.g. "HE12")"""
  carparkNumber: String!

  """Distance from camera in km"""
  distanceKm: Float!

  """Available parking lots"""
  lotsAvailable: Int!

  """Total parking lots"""
  totalLots: Int!

  """Lot type: C=Car, Y=Motorcycle, H=Heavy Vehicle"""
  lotType: String!

  """Availability as percentage"""
  availabilityPercent: Float!
}
```

---

## Example "Money Query"

This is the query an AI agent would run to get full situational awareness at a camera:

```graphql
query SituationalAwareness($cameraId: ID!) {
  trafficCamera(id: $cameraId) {
    id
    imageUrl
    timestamp
    location {
      latitude
      longitude
    }

    # From Subgraph 2: Local Weather
    weather {
      forecast
      forecastArea
      rainfall {
        value
        stationName
        distanceKm
      }
    }

    # From Subgraph 3: Air Quality
    airQuality {
      region
      pm25
      psi
      healthAdvisory
    }

    # From Subgraph 4: Nearby Transport
    nearbyTransport {
      taxis {
        count
        radiusKm
      }
      carparks {
        carparkNumber
        lotsAvailable
        totalLots
        availabilityPercent
        distanceKm
      }
    }
  }
}
```

**Variables**: `{ "cameraId": "1701" }`

**Expected response** (illustrative):
```json
{
  "data": {
    "trafficCamera": {
      "id": "1701",
      "imageUrl": "https://images.data.gov.sg/api/traffic-images/2026/04/xxx.jpg",
      "timestamp": "2026-04-05T15:36:28+08:00",
      "location": { "latitude": 1.323604823, "longitude": 103.8587802 },
      "weather": {
        "forecast": "Thundery Showers",
        "forecastArea": "Toa Payoh",
        "rainfall": {
          "value": 0.0,
          "stationName": "Towner Road",
          "distanceKm": 0.3
        }
      },
      "airQuality": {
        "region": "CENTRAL",
        "pm25": 25,
        "psi": 52,
        "healthAdvisory": "Moderate - Reduce prolonged outdoor exertion"
      },
      "nearbyTransport": {
        "taxis": { "count": 23, "radiusKm": 1.0 },
        "carparks": [
          {
            "carparkNumber": "TG2",
            "lotsAvailable": 131,
            "totalLots": 200,
            "availabilityPercent": 65.5,
            "distanceKm": 0.4
          }
        ]
      }
    }
  }
}
```

### Multi-Camera Overview Query

An agent monitoring a highway segment:

```graphql
query HighwayConditions($bounds: BoundingBoxInput!) {
  trafficCameras(bounds: $bounds) {
    id
    imageUrl
    weather { forecast rainfall { value } }
    airQuality { pm25 psi }
    nearbyTransport { taxis { count } }
  }
}
```

---

## Data Mapping Details

### Camera -> Weather Area (Subgraph 2)

Each camera maps to the nearest of 47 forecast areas by haversine distance. Verified distances for sample cameras:

| Camera | Nearest Area | Distance |
|---|---|---|
| 1701 | Toa Payoh | 1.2 km |
| 1702 | Toa Payoh | 1.1 km |
| 1705 | Ang Mo Kio | 2.2 km |
| 1707 | City | 2.0 km |
| 1112 | Tampines | 2.6 km |
| 1113 | Changi | 4.4 km |
| 2702 | Woodlands | 2.5 km |

All cameras map to an area within 5.3 km. The 47 areas provide good coverage.

### Camera -> Rainfall Station (Subgraph 2)

62 rainfall stations with precise coordinates. Most cameras will have a station within 1-2 km. Both datasets cover Singapore evenly.

### Camera -> Region (Subgraph 3)

5 regions with centroids. Assignment by nearest centroid:

| Region | Centroid | Typical Cameras |
|---|---|---|
| north | 1.418, 103.82 | Woodlands, Seletar expressway cams |
| south | 1.296, 103.82 | City, MCE, AYE southern cams |
| east | 1.357, 103.94 | ECP, TPE east, Changi cams |
| west | 1.357, 103.70 | PIE west, Tuas cams |
| central | 1.357, 103.82 | CTE, PIE central, Bishan cams |

### Camera -> Taxis (Subgraph 4)

~1,500 taxi positions as `[lng, lat]` pairs. Lat range: 1.25-1.45, Lng range: 103.62-103.99 (all within Singapore). Filter by bounding box first, then haversine for exact radius. A 1km radius around a camera in a busy area typically captures 10-30 taxis.

### Camera -> Carparks (Subgraph 4)

Carpark API has no coordinates — only `carpark_number`. Two approaches:
1. **Pre-computed static map**: Use HDB Carpark Information dataset to get SVY21 coords, convert to WGS84, compute 5 nearest per camera. Ship as JSON in the subgraph.
2. **Skip carparks**: If demo time is tight, drop carparks and keep only taxis. The subgraph still demonstrates federation with taxi density alone.

---

## Agent Interaction Scenarios

### Scenario 1: "What's happening at Camera 1701?"
Single camera deep-dive. Agent fetches the money query, renders the image, narrates conditions: *"Camera 1701 on CTE near Toa Payoh shows moderate traffic. Thundery showers are forecast for this area, though no rainfall recorded yet. Air quality is moderate (PM2.5: 25, PSI: 52). There are 23 available taxis nearby and 131 parking spaces at TG2 carpark."*

### Scenario 2: "Find me cameras where it's raining"
Agent queries all cameras, filters by `rainfall.value > 0`, returns cameras with images showing wet roads — visually verifiable.

### Scenario 3: "Is it safe to be outdoors near Camera 2702?"
Agent checks air quality + weather: *"PSI is 45 (Good) and PM2.5 is 8 in the north region. Forecast is partly cloudy. Safe for outdoor activities."*

### Scenario 4: "I need a taxi near the CTE"
Agent queries cameras on CTE, checks `nearbyTransport.taxis.count`, suggests the camera location with highest taxi density.

---

## Pros vs Option 1 (Region-Centric)

### Advantages of Option 3 (Traffic Camera)

| Aspect | Option 3: Traffic Camera | Option 1: Region |
|---|---|---|
| **Visual appeal** | Cameras have LIVE IMAGES — the demo shows actual photos of Singapore roads | No visual component — abstract data only |
| **Entity concreteness** | A camera is a real, physical thing with an ID you can point to on a map | "Region" is an administrative abstraction |
| **Spatial precision** | Each camera has exact lat/lng — enrichment is precise | Region-level aggregation loses local detail |
| **Agent story** | Visceral: "look at this camera, what are conditions there?" | Abstract: "tell me about this region" |
| **Federation value-add** | 4 independent APIs enriching a single point location — clearly couldn't be one API | Some overlap between weather/air quality APIs |
| **Audience engagement** | Show a traffic image on screen + overlay data = instant understanding | Tables of numbers require more explanation |
| **Demo memorability** | People remember seeing real camera images with data overlays | Data federation is harder to remember without visuals |

### Disadvantages of Option 3

| Aspect | Concern | Mitigation |
|---|---|---|
| **Carpark complexity** | Carpark API lacks coordinates — needs cross-reference or static data | Use pre-computed lookup or drop carparks |
| **Coarse air quality** | Only 5 regions — many cameras share identical PM2.5/PSI values | Honest about this in the demo; reflects real data granularity |
| **90 entities only** | Fewer entities than Option 1's regions × time combinations | 90 is plenty for a demo; quality over quantity |
| **Image loading** | Camera image URLs are external — could be slow or fail in demo | Cache a few images as fallback; show URL regardless |
| **Nearest-neighbor mapping** | "Nearest forecast area" is an approximation, not a precise boundary match | Distances are typically < 3km — accurate enough for practical use |

### Verdict

Option 3 is **significantly stronger for a live demo** because of the visual element. The traffic camera image makes federation tangible — the audience sees a photo of a road and immediately understands why you'd want weather, air quality, and transport data overlaid on it. Option 1 is more "correct" architecturally but harder to make exciting on stage.

---

## Implementation Complexity Estimate

| Subgraph | APIs | Mapping Logic | Complexity |
|---|---|---|---|
| Traffic (owner) | 1 | None (direct pass-through) | Low |
| Local Weather | 2 | Nearest-neighbor (47 areas + 62 stations) | Low |
| Air Quality | 2 | Region assignment (5 regions) | Low |
| Nearby Transport | 2 | Radius search (taxis) + static lookup (carparks) | Medium |

**Total**: 7 API integrations across 4 subgraphs. The spatial mapping logic (haversine distance) is shared utility code. The hardest part is the carpark coordinate cross-reference, which can be pre-computed or dropped.

---

## Secondary Entities

Beyond `TrafficCamera`, these entities could emerge if the demo needs more depth:

- **ForecastArea**: The 47 weather areas as their own entity — cameras reference them, but they could also be queried directly
- **RainfallStation**: The 62 stations as entities — useful if showing "which station is this reading from?"
- **CameraCluster**: A grouping of cameras along a highway segment (e.g., "CTE Northbound") — for monitoring an entire route
- **Region**: The 5 air quality regions — shared between PM2.5 and PSI subgraphs

For the demo, keeping `TrafficCamera` as the sole entity is cleaner. Secondary entities add complexity without proportional value in a 30-minute talk.
