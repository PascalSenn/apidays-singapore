# URA Master Plan Boundary Datasets - Research Findings

## Data Sources

| Dataset | URL (poll-download) | File | Size |
|---------|---------------------|------|------|
| Planning Area Boundaries | `d_4765db0e87b9c86336792efe8a1f7a66/poll-download` | MasterPlan2019PlanningAreaBoundaryNoSea.geojson | 2.1 MB |
| Region Boundaries | `d_bf4d24df9129d5a8ff8cf82e20959ee0/poll-download` | MasterPlan2019RegionBoundaryNoSeaGEOJSON.geojson | 1.5 MB |
| Subzone Boundaries | `d_8594ae9ff96d0c708bc2af633048edfb/poll-download` | MasterPlan2019SubzoneBoundaryNoSea.geojson | 3.2 MB |

Base URL: `https://api-open.data.gov.sg/v1/public/api/datasets/{dataset_id}/poll-download`

Rate limit: 1 request per 10 seconds without API key. The poll-download endpoint returns a pre-signed S3 URL; follow it to download the actual GeoJSON.

---

## Coordinate System

**WGS84 (EPSG:4326)** — standard GPS coordinates.

- Longitude range: 103.605701 to 104.088483
- Latitude range: 1.158699 to 1.470775
- Precision: ~14-16 decimal places (sub-millimeter, far more than needed)
- No CRS field in GeoJSON (defaults to WGS84 per GeoJSON spec RFC 7946)
- Coordinates are in [longitude, latitude] order (GeoJSON standard)

Sample coordinates from Bedok planning area:
```
[103.93208014493366, 1.3055476965106039]
[103.93208024647315, 1.305547794177842]
[103.9320801548159,  1.305547651292052]
```

**This means all lat/lng data from traffic cameras, rainfall stations, taxis, etc. can be used directly without coordinate conversion.**

---

## Planning Area Boundaries (55 areas)

### GeoJSON Structure

```json
{
  "type": "FeatureCollection",
  "features": [
    {
      "type": "Feature",
      "geometry": {
        "type": "Polygon",          // or "MultiPolygon" for 9 areas
        "coordinates": [[[lng, lat], [lng, lat], ...]]
      },
      "properties": {
        "OBJECTID": 1,              // unique ID
        "PLN_AREA_N": "BEDOK",      // planning area name (UPPERCASE)
        "PLN_AREA_C": "BD",         // planning area code (2-3 chars)
        "CA_IND": "N",              // Central Area indicator (Y/N)
        "REGION_N": "EAST REGION",  // region name
        "REGION_C": "ER",           // region code
        "INC_CRC": "5F00E6FF...",   // checksum
        "FMEL_UPD_D": "20191223..", // last updated
        "SHAPE.AREA": 21733966.96,  // area in sq meters
        "SHAPE.LEN": 21864.23       // perimeter in meters
      }
    }
  ]
}
```

### Geometry Types

- 46 areas: `Polygon` (simple boundary)
- 9 areas: `MultiPolygon` (islands or disconnected parts):
  - CHANGI BAY (4 polygons)
  - JURONG EAST (2 polygons)
  - NORTH-EASTERN ISLANDS (4 polygons)
  - SELETAR (2 polygons)
  - SIMPANG (2 polygons)
  - SOUTHERN ISLANDS (17 polygons)
  - TUAS (3 polygons)
  - WESTERN ISLANDS (18 polygons)
  - WESTERN WATER CATCHMENT (3 polygons)

Total coordinate points: 40,505 (~736 points per area on average)

### All 55 Planning Areas

| # | Planning Area | Code | Region | Central Area |
|---|--------------|------|--------|-------------|
| 1 | ANG MO KIO | AMK | NORTH-EAST REGION | N |
| 2 | BEDOK | BD | EAST REGION | N |
| 3 | BISHAN | BS | CENTRAL REGION | N |
| 4 | BOON LAY | BL | WEST REGION | N |
| 5 | BUKIT BATOK | BB | WEST REGION | N |
| 6 | BUKIT MERAH | BM | CENTRAL REGION | N |
| 7 | BUKIT PANJANG | BP | WEST REGION | N |
| 8 | BUKIT TIMAH | BT | CENTRAL REGION | N |
| 9 | CENTRAL WATER CATCHMENT | CW | NORTH REGION | N |
| 10 | CHANGI | CH | EAST REGION | N |
| 11 | CHANGI BAY | CB | EAST REGION | N |
| 12 | CHOA CHU KANG | CC | WEST REGION | N |
| 13 | CLEMENTI | CL | WEST REGION | N |
| 14 | DOWNTOWN CORE | DT | CENTRAL REGION | Y |
| 15 | GEYLANG | GL | CENTRAL REGION | N |
| 16 | HOUGANG | HG | NORTH-EAST REGION | N |
| 17 | JURONG EAST | JE | WEST REGION | N |
| 18 | JURONG WEST | JW | WEST REGION | N |
| 19 | KALLANG | KL | CENTRAL REGION | N |
| 20 | LIM CHU KANG | LC | NORTH REGION | N |
| 21 | MANDAI | MA | NORTH REGION | N |
| 22 | MARINA EAST | ME | CENTRAL REGION | Y |
| 23 | MARINA SOUTH | MS | CENTRAL REGION | Y |
| 24 | MARINE PARADE | MP | CENTRAL REGION | N |
| 25 | MUSEUM | MU | CENTRAL REGION | Y |
| 26 | NEWTON | NW | CENTRAL REGION | Y |
| 27 | NORTH-EASTERN ISLANDS | NI | NORTH-EAST REGION | N |
| 28 | NOVENA | NV | CENTRAL REGION | N |
| 29 | ORCHARD | OR | CENTRAL REGION | Y |
| 30 | OUTRAM | OT | CENTRAL REGION | Y |
| 31 | PASIR RIS | PR | EAST REGION | N |
| 32 | PAYA LEBAR | PL | EAST REGION | N |
| 33 | PIONEER | PN | WEST REGION | N |
| 34 | PUNGGOL | PG | NORTH-EAST REGION | N |
| 35 | QUEENSTOWN | QT | CENTRAL REGION | N |
| 36 | RIVER VALLEY | RV | CENTRAL REGION | Y |
| 37 | ROCHOR | RC | CENTRAL REGION | Y |
| 38 | SELETAR | SL | NORTH-EAST REGION | N |
| 39 | SEMBAWANG | SB | NORTH REGION | N |
| 40 | SENGKANG | SK | NORTH-EAST REGION | N |
| 41 | SERANGOON | SN | NORTH-EAST REGION | N |
| 42 | SIMPANG | SP | NORTH REGION | N |
| 43 | SINGAPORE RIVER | SR | CENTRAL REGION | Y |
| 44 | SOUTHERN ISLANDS | SI | CENTRAL REGION | N |
| 45 | STRAITS VIEW | SV | CENTRAL REGION | Y |
| 46 | SUNGEI KADUT | SD | NORTH REGION | N |
| 47 | TAMPINES | TM | EAST REGION | N |
| 48 | TANGLIN | TG | CENTRAL REGION | N |
| 49 | TENGAH | TH | WEST REGION | N |
| 50 | TOA PAYOH | TP | CENTRAL REGION | N |
| 51 | TUAS | TU | WEST REGION | N |
| 52 | WESTERN ISLANDS | WI | WEST REGION | N |
| 53 | WESTERN WATER CATCHMENT | WC | WEST REGION | N |
| 54 | WOODLANDS | WD | NORTH REGION | N |
| 55 | YISHUN | YS | NORTH REGION | N |

---

## Region Boundaries (5 regions)

### GeoJSON Structure

```json
{
  "type": "FeatureCollection",
  "features": [
    {
      "type": "Feature",
      "geometry": { "type": "MultiPolygon", "coordinates": [...] },
      "properties": {
        "OBJECTID": 1,
        "REGION_N": "WEST REGION",
        "REGION_C": "WR",
        "INC_CRC": "...",
        "FMEL_UPD_D": "20191223...",
        "SHAPE.AREA": 259459626.98,
        "SHAPE.LEN": 254462.51
      }
    }
  ]
}
```

All 5 regions use `MultiPolygon` geometry.

### Region -> Planning Area Mapping

| Region | Code | # Planning Areas | Planning Areas |
|--------|------|-----------------|----------------|
| **CENTRAL REGION** | CR | 22 | BISHAN, BUKIT MERAH, BUKIT TIMAH, DOWNTOWN CORE, GEYLANG, KALLANG, MARINA EAST, MARINA SOUTH, MARINE PARADE, MUSEUM, NEWTON, NOVENA, ORCHARD, OUTRAM, QUEENSTOWN, RIVER VALLEY, ROCHOR, SINGAPORE RIVER, SOUTHERN ISLANDS, STRAITS VIEW, TANGLIN, TOA PAYOH |
| **EAST REGION** | ER | 6 | BEDOK, CHANGI, CHANGI BAY, PASIR RIS, PAYA LEBAR, TAMPINES |
| **NORTH REGION** | NR | 8 | CENTRAL WATER CATCHMENT, LIM CHU KANG, MANDAI, SEMBAWANG, SIMPANG, SUNGEI KADUT, WOODLANDS, YISHUN |
| **NORTH-EAST REGION** | NER | 7 | ANG MO KIO, HOUGANG, NORTH-EASTERN ISLANDS, PUNGGOL, SELETAR, SENGKANG, SERANGOON |
| **WEST REGION** | WR | 12 | BOON LAY, BUKIT BATOK, BUKIT PANJANG, CHOA CHU KANG, CLEMENTI, JURONG EAST, JURONG WEST, PIONEER, TENGAH, TUAS, WESTERN ISLANDS, WESTERN WATER CATCHMENT |

---

## Subzone Boundaries (332 subzones)

### GeoJSON Structure

```json
{
  "type": "FeatureCollection",
  "features": [
    {
      "type": "Feature",
      "geometry": { "type": "Polygon", "coordinates": [...] },
      "properties": {
        "OBJECTID": 676,
        "SUBZONE_NO": 12,
        "SUBZONE_N": "DEPOT ROAD",
        "SUBZONE_C": "BMSZ12",
        "CA_IND": "N",
        "PLN_AREA_N": "BUKIT MERAH",
        "PLN_AREA_C": "BM",
        "REGION_N": "CENTRAL REGION",
        "REGION_C": "CR",
        "INC_CRC": "...",
        "FMEL_UPD_D": "20191223...",
        "SHAPE.AREA": 442297.50,
        "SHAPE.LEN": 4281.66
      }
    }
  ]
}
```

Key: Each subzone has `PLN_AREA_N` (planning area) and `REGION_N` (region), so the subzone dataset alone provides the full hierarchy: **Subzone -> Planning Area -> Region**.

332 subzones across 55 planning areas (average ~6 subzones per area, range 1-17).

---

## Weather Forecast Areas vs Planning Areas Comparison

The 2-hour weather forecast API uses **47 area names**. The Master Plan has **55 planning areas**. They do NOT have a 1:1 mapping.

### 40 areas in common (direct match)

ANG MO KIO, BEDOK, BISHAN, BOON LAY, BUKIT BATOK, BUKIT MERAH, BUKIT PANJANG, BUKIT TIMAH, CENTRAL WATER CATCHMENT, CHANGI, CHOA CHU KANG, CLEMENTI, GEYLANG, HOUGANG, JURONG EAST, JURONG WEST, KALLANG, LIM CHU KANG, MANDAI, MARINE PARADE, NOVENA, PASIR RIS, PAYA LEBAR, PIONEER, PUNGGOL, QUEENSTOWN, SELETAR, SEMBAWANG, SENGKANG, SERANGOON, SOUTHERN ISLANDS, SUNGEI KADUT, TAMPINES, TANGLIN, TENGAH, TOA PAYOH, TUAS, WESTERN WATER CATCHMENT, WOODLANDS, YISHUN

### 7 weather areas NOT in planning areas

| Weather Area | Likely Corresponding Planning Area(s) | Notes |
|-------------|---------------------------------------|-------|
| **City** | DOWNTOWN CORE, MUSEUM, SINGAPORE RIVER, ROCHOR | Generic "City" covers the CBD/civic district |
| **Dhoby Ghaut** | MUSEUM, ROCHOR, NEWTON | Dhoby Ghaut MRT is at the intersection of these 3 |
| **Jalan Bahar** | WESTERN WATER CATCHMENT, LIM CHU KANG | Rural west area |
| **Jurong Island** | WESTERN ISLANDS | Jurong Island is in the Western Islands planning area |
| **Pulau Tekong** | NORTH-EASTERN ISLANDS | Military island, NE of mainland |
| **Pulau Ubin** | NORTH-EASTERN ISLANDS | Island NE of mainland |
| **Sentosa** | SOUTHERN ISLANDS | Sentosa is a subzone of Southern Islands |

### 15 planning areas NOT in weather forecast

| Planning Area | Best Weather Area Match | Rationale |
|--------------|------------------------|-----------|
| CHANGI BAY | Changi | Adjacent to Changi |
| DOWNTOWN CORE | City | CBD area |
| MARINA EAST | City | Adjacent to Downtown Core |
| MARINA SOUTH | City | Adjacent to Downtown Core |
| MUSEUM | City / Dhoby Ghaut | Civic district |
| NEWTON | Novena | Adjacent, small area |
| NORTH-EASTERN ISLANDS | Pulau Ubin / Pulau Tekong | Islands covered by weather areas |
| ORCHARD | Tanglin | Adjacent shopping belt |
| OUTRAM | Bukit Merah | Adjacent, Chinatown area |
| RIVER VALLEY | Tanglin | Adjacent, small area |
| ROCHOR | City / Dhoby Ghaut | Adjacent to Downtown Core |
| SIMPANG | Seletar | Adjacent, NE area |
| SINGAPORE RIVER | City | River area through CBD |
| STRAITS VIEW | City | Small area at Marina Bay |
| WESTERN ISLANDS | Jurong Island | Islands off Jurong |

---

## Point-in-Polygon Lookup

### How It Works

Given a lat/lng coordinate, iterate through all 55 planning area features and test if the point falls inside the polygon using the **ray casting algorithm**:

```python
def point_in_polygon(lon, lat, polygon_ring):
    """Ray casting: count intersections of a ray from point to infinity."""
    n = len(polygon_ring)
    inside = False
    j = n - 1
    for i in range(n):
        xi, yi = polygon_ring[i]
        xj, yj = polygon_ring[j]
        if ((yi > lat) != (yj > lat)) and \
           (lon < (xj - xi) * (lat - yi) / (yj - yi) + xi):
            inside = not inside
        j = i
    return inside

def find_planning_area(lon, lat, features):
    for feat in features:
        geom = feat['geometry']
        if geom['type'] == 'Polygon':
            if point_in_polygon(lon, lat, geom['coordinates'][0]):
                return feat['properties']['PLN_AREA_N'], feat['properties']['REGION_N']
        elif geom['type'] == 'MultiPolygon':
            for poly in geom['coordinates']:
                if point_in_polygon(lon, lat, poly[0]):
                    return feat['properties']['PLN_AREA_N'], feat['properties']['REGION_N']
    return None, None
```

### Performance (Python, unoptimized)

- Single lookup: ~0.7ms
- 200 lookups: ~159ms (0.79ms each)
- 55 features with 40,505 total coordinate points

### Verified Test Results

| Location | Coordinates | Planning Area | Region |
|----------|------------|---------------|--------|
| Marina Bay Sands | 103.8607, 1.2834 | DOWNTOWN CORE | CENTRAL REGION |
| Raffles Place | 103.8522, 1.2902 | DOWNTOWN CORE | CENTRAL REGION |
| Changi Airport area | 103.9458, 1.3721 | PASIR RIS | EAST REGION |
| Ang Mo Kio | 103.8458, 1.3691 | ANG MO KIO | NORTH-EAST REGION |
| Orchard Road | 103.8325, 1.3118 | NEWTON | CENTRAL REGION |

---

## Recommended Approach: Precomputed Mapping Table

### Why Precompute?

For entities with **fixed locations** (traffic cameras, rainfall stations, hawker centres, clinics, schools), point-in-polygon is overkill at query time. These locations don't move.

**Recommended approach:**

1. **At build time**, run point-in-polygon once for every fixed-location entity
2. **Store the result** as a precomputed mapping: `{ camera_id -> { planning_area, region } }`
3. **Bake into the subgraph** as static data or a lookup table

### What to precompute

| Entity | Count | Location Source | Move? |
|--------|-------|----------------|-------|
| Traffic cameras | ~90 | lat/lng from LTA API | No (fixed) |
| Rainfall stations | ~62 | lat/lng from NEA API | No (fixed) |
| Hawker centres | ~100+ | lat/lng from NEA API | No (fixed) |
| Clinics / pharmacies | varies | address/lat/lng | No (fixed) |
| Schools | varies | address/lat/lng | No (fixed) |

### What needs runtime lookup

| Entity | Notes |
|--------|-------|
| Taxi positions | Taxis move in real time - need runtime point-in-polygon |
| Any user-provided lat/lng | Ad hoc queries |

### Implementation Options

**Option A: Precomputed JSON mapping file (simplest)**
```json
{
  "cameras": {
    "1001": { "planning_area": "ANG MO KIO", "region": "NORTH-EAST REGION" },
    "1002": { "planning_area": "WOODLANDS", "region": "NORTH REGION" }
  },
  "rainfall_stations": {
    "S01": { "planning_area": "CHANGI", "region": "EAST REGION" }
  }
}
```

**Option B: Build-time script that enriches entity data**
- Fetch entities from API
- Run point-in-polygon for each
- Output enriched data with planning_area and region fields
- Bake into subgraph schema/resolvers

**Option C: Runtime point-in-polygon for taxis**
- Load the 2.1MB planning area GeoJSON once at startup
- For each taxi position query, run ray casting (~0.7ms per lookup)
- For 1000 taxis: ~700ms in Python (could optimize with spatial indexing)
- In Rust/Go/compiled language: 10-100x faster

### Optimization: Bounding Box Pre-filter

Before running full ray casting, check if the point is within the feature's bounding box. This eliminates most candidates cheaply:

```python
# Pre-calculate bounding boxes for each planning area
# Skip full polygon test if point is outside bounding box
# Reduces average polygon tests from 55 to ~3-5
```

### Alternative: Use Weather Area Names Directly

For weather-related data, we could skip polygon lookup entirely and use the weather API's own area names:
- Weather forecast already provides area-level forecasts for 47 areas
- Map weather area names to planning areas using the mapping table above
- This is simpler but only works for weather data, not for cameras/stations/taxis

---

## Key Property Fields Summary

| Field | Dataset(s) | Description | Example |
|-------|-----------|-------------|---------|
| `PLN_AREA_N` | Planning Areas, Subzones | Planning area name (UPPERCASE) | `"BEDOK"` |
| `PLN_AREA_C` | Planning Areas, Subzones | Planning area code | `"BD"` |
| `REGION_N` | All three | Region name (UPPERCASE) | `"EAST REGION"` |
| `REGION_C` | All three | Region code | `"ER"` |
| `SUBZONE_N` | Subzones only | Subzone name | `"BAYSHORE"` |
| `SUBZONE_C` | Subzones only | Subzone code | `"BDSZ01"` |
| `CA_IND` | Planning Areas, Subzones | Central Area indicator | `"Y"` or `"N"` |
| `SHAPE.AREA` | All three | Area in square meters | `21733966.96` |
| `SHAPE.LEN` | All three | Perimeter in meters | `21864.23` |

---

## Central Area (CBD) Detail

11 planning areas form the Central Area (CA_IND = "Y"):
DOWNTOWN CORE, MARINA EAST, MARINA SOUTH, MUSEUM, NEWTON, ORCHARD, OUTRAM, RIVER VALLEY, ROCHOR, SINGAPORE RIVER, STRAITS VIEW

These are all small, dense areas in the city center. The weather API lumps many of these into "City" or "Dhoby Ghaut".

---

## Files Downloaded

- `/workspaces/apidays-signapore/.work/research/planning-areas.geojson` (2.1 MB, 55 features)
- `/workspaces/apidays-signapore/.work/research/regions.geojson` (1.5 MB, 5 features)
- `/workspaces/apidays-signapore/.work/research/subzones.geojson` (3.2 MB, 332 features)
