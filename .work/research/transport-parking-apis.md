# Singapore Transport & Parking APIs - Complete Research

## Overview

All APIs are from data.gov.sg. No API key required. All return JSON. All timestamps are ISO 8601 with Singapore timezone (+08:00).

| Source | Type | Update Freq | Endpoint |
|--------|------|-------------|----------|
| Traffic Images | Real-time | ~1 min | `GET /v1/transport/traffic-images` |
| Taxi Availability | Real-time | ~30 sec | `GET /v1/transport/taxi-availability` |
| Carpark Availability | Real-time | ~1 min | `GET /v1/transport/carpark-availability` |
| MRT Station Exits | Static | Periodic | Poll-download dataset `d_b39d3a0871985372d7e1637193335da5` |
| HDB Carpark Info | Static | Periodic | Poll-download dataset `d_23f946fa557947f93a8043bbef41dd09` |

---

## 1. Traffic Images API

**Endpoint:** `https://api.data.gov.sg/v1/transport/traffic-images`
**Method:** GET (no parameters required; optional `?date_time=YYYY-MM-DDTHH:MM:SS` for historical)

### Response Structure

```json
{
  "items": [
    {
      "timestamp": "2026-04-05T16:51:29+08:00",
      "cameras": [
        {
          "camera_id": "1001",
          "timestamp": "2026-04-05T16:51:29+08:00",
          "image": "https://images.data.gov.sg/api/traffic-images/2026/04/...",
          "location": {
            "latitude": 1.29531332,
            "longitude": 103.871146
          },
          "image_metadata": {
            "height": 240,
            "width": 320,
            "md5": "e0fad6dd4193a26a18a942ae4f209fbb"
          }
        }
      ]
    }
  ],
  "api_info": {
    "status": "healthy"
  }
}
```

### Field Details

| Field | Type | Description |
|-------|------|-------------|
| `camera_id` | string | Unique 4-digit identifier (e.g., "1001", "4703") |
| `timestamp` | string | ISO 8601 with timezone, per-camera capture time |
| `image` | string | Direct URL to JPEG image (320x240 pixels) |
| `location.latitude` | float | WGS84 latitude |
| `location.longitude` | float | WGS84 longitude |
| `image_metadata.height` | int | Always 240 |
| `image_metadata.width` | int | Always 320 |
| `image_metadata.md5` | string | MD5 hash of image content |

### Complete Camera List (90 cameras)

| Camera ID | Latitude | Longitude | Approx Area |
|-----------|----------|-----------|-------------|
| 1001 | 1.295313 | 103.871146 | Geylang / Kallang |
| 1002 | 1.319541 | 103.878563 | Geylang |
| 1003 | 1.323957 | 103.872858 | Geylang |
| 1004 | 1.319536 | 103.875067 | Geylang |
| 1005 | 1.363520 | 103.905394 | Hougang |
| 1006 | 1.357099 | 103.902042 | Hougang |
| 1111 | 1.365434 | 103.953997 | Tampines |
| 1112 | 1.360500 | 103.961412 | Tampines |
| 1113 | 1.317036 | 103.988598 | Changi |
| 1501 | 1.274144 | 103.851317 | Downtown Core |
| 1502 | 1.271351 | 103.861828 | Marina South |
| 1503 | 1.270664 | 103.856978 | Marina South |
| 1504 | 1.294099 | 103.876056 | Kallang |
| 1505 | 1.275298 | 103.866390 | Marina East |
| 1701 | 1.323605 | 103.858780 | Novena / Toa Payoh |
| 1702 | 1.343550 | 103.860198 | Toa Payoh / Bishan |
| 1703 | 1.328147 | 103.862203 | Toa Payoh |
| 1704 | 1.285694 | 103.837525 | River Valley |
| 1705 | 1.375925 | 103.858799 | Ang Mo Kio |
| 1706 | 1.388610 | 103.858060 | Ang Mo Kio |
| 1707 | 1.280366 | 103.830451 | Bukit Merah |
| 1709 | 1.313842 | 103.845603 | Novena |
| 1711 | 1.352960 | 103.857190 | Bishan |
| 2701 | 1.447024 | 103.771654 | Woodlands |
| 2702 | 1.445554 | 103.768340 | Woodlands |
| 2703 | 1.350478 | 103.791034 | Bukit Timah |
| 2704 | 1.429589 | 103.769311 | Woodlands |
| 2705 | 1.367286 | 103.779470 | Bukit Panjang |
| 2706 | 1.414142 | 103.771168 | Woodlands |
| 2707 | 1.398300 | 103.774247 | Choa Chu Kang |
| 2708 | 1.386500 | 103.774700 | Bukit Panjang |
| 3702 | 1.338310 | 103.980320 | Pasir Ris |
| 3704 | 1.295855 | 103.880315 | Kallang |
| 3705 | 1.327430 | 103.973830 | Pasir Ris |
| 3793 | 1.309331 | 103.935050 | Bedok |
| 3795 | 1.301451 | 103.910596 | Marine Parade |
| 3796 | 1.297513 | 103.898302 | Marine Parade |
| 3797 | 1.295657 | 103.885283 | Kallang |
| 3798 | 1.291585 | 103.861599 | Kallang |
| 4701 | 1.287100 | 103.796330 | Queenstown |
| 4702 | 1.272370 | 103.832400 | Bukit Merah |
| 4703 | 1.348698 | 103.635041 | Tuas |
| 4704 | 1.278770 | 103.823750 | Bukit Merah |
| 4705 | 1.326180 | 103.730280 | Jurong East |
| 4706 | 1.297920 | 103.782050 | Queenstown |
| 4707 | 1.333446 | 103.652701 | Tuas |
| 4708 | 1.299390 | 103.779900 | Queenstown |
| 4709 | 1.312019 | 103.763002 | Clementi |
| 4710 | 1.321530 | 103.752730 | Bukit Batok |
| 4712 | 1.341244 | 103.643913 | Tuas |
| 4713 | 1.347646 | 103.636696 | Tuas |
| 4714 | 1.310230 | 103.764380 | Clementi |
| 4716 | 1.322270 | 103.674530 | Pioneer / Tuas |
| 4798 | 1.260000 | 103.823611 | Sentosa |
| 4799 | 1.260278 | 103.823889 | Sentosa |
| 5794 | 1.330969 | 103.916862 | Bedok |
| 5795 | 1.326025 | 103.905625 | Bedok |
| 5797 | 1.322875 | 103.891079 | Geylang |
| 5798 | 1.320361 | 103.877174 | Geylang |
| 5799 | 1.328172 | 103.868519 | Toa Payoh |
| 6701 | 1.329334 | 103.858222 | Novena / Toa Payoh |
| 6703 | 1.328899 | 103.841210 | Novena |
| 6704 | 1.326574 | 103.826857 | Bukit Timah |
| 6705 | 1.332124 | 103.817680 | Bukit Timah |
| 6706 | 1.349429 | 103.795280 | Bukit Timah |
| 6708 | 1.345996 | 103.690160 | Pioneer |
| 6710 | 1.344205 | 103.785770 | Bukit Timah |
| 6711 | 1.337710 | 103.977827 | Pasir Ris |
| 6712 | 1.332691 | 103.770278 | Bukit Panjang |
| 6713 | 1.340298 | 103.945652 | Tampines |
| 6714 | 1.361742 | 103.703341 | Jurong West |
| 6715 | 1.356299 | 103.716071 | Jurong West |
| 6716 | 1.322893 | 103.663505 | Tuas |
| 7791 | 1.354245 | 103.963782 | Tampines |
| 7793 | 1.377047 | 103.929470 | Sengkang |
| 7794 | 1.379887 | 103.920092 | Sengkang |
| 7795 | 1.384327 | 103.915857 | Sengkang |
| 7796 | 1.395593 | 103.905157 | Punggol |
| 7797 | 1.400026 | 103.857025 | Ang Mo Kio |
| 7798 | 1.397488 | 103.854005 | Ang Mo Kio |
| 8701 | 1.386470 | 103.741430 | Choa Chu Kang |
| 8702 | 1.390590 | 103.771700 | Bukit Panjang |
| 8704 | 1.389900 | 103.748430 | Choa Chu Kang |
| 8706 | 1.366400 | 103.708990 | Jurong West |
| 9701 | 1.394663 | 103.834746 | Yishun |
| 9702 | 1.394741 | 103.817971 | Mandai |
| 9703 | 1.422857 | 103.773005 | Woodlands |
| 9704 | 1.422143 | 103.795421 | Woodlands |
| 9705 | 1.426277 | 103.787166 | Woodlands |
| 9706 | 1.412701 | 103.806427 | Sembawang |

### Camera Distribution by Region (approximate)

| Region | Camera Count | Camera IDs |
|--------|-------------|------------|
| **Central** | ~30 | 1001-1006, 1501-1505, 1701-1711, 3704, 3797-3798, 5797-5799, 6701, 6703 |
| **East** | ~15 | 1111-1113, 3702, 3705, 3793, 3795-3796, 5794-5795, 6711, 6713, 7791 |
| **North-East** | ~7 | 7793-7796, 7797-7798 |
| **North** | ~13 | 2701-2702, 2704, 2706, 9701-9706 |
| **West** | ~25 | 2703, 2705, 2707-2708, 4701-4716, 4798-4799, 6704-6706, 6708, 6710, 6712, 6714-6716, 8701-8706 |

---

## 2. Taxi Availability API

**Endpoint:** `https://api.data.gov.sg/v1/transport/taxi-availability`
**Method:** GET (optional `?date_time=YYYY-MM-DDTHH:MM:SS`)

### Response Structure

```json
{
  "type": "FeatureCollection",
  "crs": {
    "type": "link",
    "properties": {
      "href": "http://spatialreference.org/ref/epsg/4326/ogcwkt/",
      "type": "ogcwkt"
    }
  },
  "features": [
    {
      "type": "Feature",
      "geometry": {
        "type": "MultiPoint",
        "coordinates": [
          [103.63616, 1.27978],
          [103.65246, 1.31729],
          ...
        ]
      },
      "properties": {
        "timestamp": "2026-04-05T16:53:36+08:00",
        "taxi_count": 1643,
        "api_info": {
          "status": "healthy"
        }
      }
    }
  ]
}
```

### Field Details

| Field | Type | Description |
|-------|------|-------------|
| `type` | string | Always "FeatureCollection" |
| `crs.properties.href` | string | EPSG:4326 (WGS84) reference |
| `features` | array | Always contains exactly 1 Feature |
| `features[0].geometry.type` | string | Always "MultiPoint" |
| `features[0].geometry.coordinates` | array | Array of [longitude, latitude] pairs |
| `features[0].properties.timestamp` | string | ISO 8601 with timezone |
| `features[0].properties.taxi_count` | int | Total available taxis (matches coordinate count) |

### Key Notes

- **Coordinate order is [longitude, latitude]** (GeoJSON standard), NOT [lat, lng]
- Each coordinate represents one available taxi
- Coordinate system is WGS84 (EPSG:4326) - no conversion needed
- Typical count: 1,000-5,000 taxis depending on time of day
- Observed sample: 1,643 taxis at 4:53 PM on a Saturday

### Coordinate Ranges (observed)

| Dimension | Min | Max |
|-----------|-----|-----|
| Longitude | 103.636160 | 103.991610 |
| Latitude | 1.254460 | 1.450000 |

### Taxi Distribution by Latitude Band (sample snapshot)

| Latitude Band | Taxi Count | Rough Area |
|---------------|------------|------------|
| 1.25-1.27 | 10 | Sentosa / Southern Islands |
| 1.27-1.29 | 110 | Downtown Core / Bukit Merah |
| 1.29-1.31 | 126 | Kallang / Marine Parade / Queenstown |
| 1.31-1.33 | 232 | Geylang / Toa Payoh / Novena |
| 1.33-1.35 | 232 | Bishan / Bedok / Bukit Timah |
| 1.35-1.37 | 480 | Tampines / Hougang / Ang Mo Kio |
| 1.37-1.39 | 160 | Sengkang / Bukit Panjang |
| 1.39-1.41 | 149 | Punggol / Yishun / CCK |
| 1.41-1.45 | 136 | Woodlands / Sembawang |
| 1.45+ | 8 | North tip |

### Computing "Taxis Near Area X"

To count taxis within a given area, use the **Haversine formula** or a **bounding box** approach:

```python
import math

def haversine_km(lat1, lon1, lat2, lon2):
    R = 6371  # Earth radius in km
    dlat = math.radians(lat2 - lat1)
    dlon = math.radians(lon2 - lon1)
    a = math.sin(dlat/2)**2 + math.cos(math.radians(lat1)) * math.cos(math.radians(lat2)) * math.sin(dlon/2)**2
    return R * 2 * math.asin(math.sqrt(a))

def taxis_near(area_centroid_lat, area_centroid_lng, taxi_coordinates, radius_km=2.0):
    """Count taxis within radius_km of an area centroid.
    taxi_coordinates = list of [lng, lat] from the API."""
    count = 0
    for lng, lat in taxi_coordinates:
        if haversine_km(area_centroid_lat, area_centroid_lng, lat, lng) <= radius_km:
            count += 1
    return count
```

**Recommended approach for 47 areas:**
1. Define centroid (lat, lng) for each of the 47 planning areas
2. For each API poll, iterate over all taxi coordinates
3. Assign each taxi to the nearest area centroid (or use a radius-based count)
4. A 2km radius works well for dense central areas; 3-4km for larger suburban areas

**Performance note:** With ~2,000 taxis and 47 areas, brute-force is fine (~94,000 distance calculations per poll). For higher performance, pre-filter with a bounding box before computing Haversine.

---

## 3. Carpark Availability API

**Endpoint:** `https://api.data.gov.sg/v1/transport/carpark-availability`
**Method:** GET (optional `?date_time=YYYY-MM-DDTHH:MM:SS`)

### Response Structure

```json
{
  "items": [
    {
      "timestamp": "2026-04-05T16:51:37+08:00",
      "carpark_data": [
        {
          "carpark_number": "HE12",
          "update_datetime": "2026-04-05T16:52:04",
          "carpark_info": [
            {
              "total_lots": "105",
              "lot_type": "C",
              "lots_available": "101"
            }
          ]
        }
      ]
    }
  ]
}
```

### Field Details

| Field | Type | Description |
|-------|------|-------------|
| `items[0].timestamp` | string | ISO 8601 response timestamp |
| `carpark_data` | array | All carpark entries |
| `carpark_number` | string | Unique ID (e.g., "HE12", "ACB", "Q81") |
| `update_datetime` | string | Last data update for this carpark |
| `carpark_info` | array | 1 or more lot type entries |
| `carpark_info[].total_lots` | string | Total capacity (as string!) |
| `carpark_info[].lots_available` | string | Available spots (as string!) |
| `carpark_info[].lot_type` | string | Single char: C, Y, H, or S |

### Lot Types

| Code | Description |
|------|-------------|
| C | Car |
| Y | Motorcycle |
| H | Heavy Vehicle |
| S | Season parking (reserved) |

### Key Statistics

| Metric | Value |
|--------|-------|
| Total carparks in real-time API | 1,992 |
| Unique carpark IDs | 1,986 |
| Carparks with multiple lot types | 209 |
| Carparks matched to HDB dataset | 1,982 (99.8%) |
| Non-HDB carparks (no location data) | 4 (ACE, L7, L8, W56L) |

### Important Notes

- `total_lots` and `lots_available` are **strings**, must be parsed to int
- A single carpark can have multiple `carpark_info` entries (e.g., car + motorcycle)
- The real-time API does NOT include location coordinates - must join with HDB Carpark Info dataset
- The `carpark_number` field is the join key between real-time and static datasets
- 284 HDB carparks exist in the static dataset but not in real-time (may be offline or decommissioned)

### Sample Carpark Numbers by Area Prefix Pattern

| Prefix | Area | Examples |
|--------|------|---------|
| A, AK | Ang Mo Kio | A1, AK19, AK31 |
| AM | Ang Mo Kio | AM14, AM46 |
| B, BM | Bukit Merah | B9, BM29 |
| BE | Bedok | BE39, BE45 |
| C, CK | Clementi / Choa Chu Kang | C6, C20, CK1 |
| HE, HG | Hougang | HE12, HG44 |
| J | Jurong | J56, J57 |
| KB, KL | Kallang-Bahru | KB7, KLM |
| PM | Pasir Ris | PM27, PM28 |
| Q | Queenstown | Q81 |
| SE | Sengkang | SE31, SE34 |
| T, TM | Tampines / Toa Payoh | T50, TM36 |
| W | Woodlands | W74, W92 |
| Y | Yishun | Y79M |

---

## 4. MRT Station Exits (Static GeoJSON)

**Dataset ID:** `d_b39d3a0871985372d7e1637193335da5`
**Access:** Two-step poll-download:
```
GET https://api-open.data.gov.sg/v1/public/api/datasets/d_b39d3a0871985372d7e1637193335da5/poll-download
→ Returns { "code": 0, "data": { "url": "<S3 presigned URL>" } }
→ GET the presigned URL to download the GeoJSON file
```

### Response Structure (GeoJSON FeatureCollection)

```json
{
  "type": "FeatureCollection",
  "features": [
    {
      "type": "Feature",
      "geometry": {
        "type": "Point",
        "coordinates": [103.83363541399386, 1.3640371821656152]
      },
      "properties": {
        "OBJECTID": 17885,
        "STATION_NA": "BRIGHT HILL MRT STATION",
        "EXIT_CODE": "Exit 1",
        "INC_CRC": "CFB9350F44E8991A",
        "FMEL_UPD_D": "20251202172807"
      }
    }
  ]
}
```

### Field Details

| Field | Type | Description |
|-------|------|-------------|
| `geometry.type` | string | Always "Point" |
| `geometry.coordinates` | array | [longitude, latitude] in WGS84 |
| `properties.OBJECTID` | int | Unique feature ID |
| `properties.STATION_NA` | string | Station name (UPPERCASE, includes "MRT STATION" or "LRT STATION") |
| `properties.EXIT_CODE` | string | Exit identifier (e.g., "Exit 1", "Exit A") |
| `properties.INC_CRC` | string | Checksum |
| `properties.FMEL_UPD_D` | string | Last update datetime (YYYYMMDDHHmmss) |

### Key Statistics

| Metric | Value |
|--------|-------|
| Total exit points | 597 |
| Unique stations | 186 |
| MRT stations | ~150 |
| LRT stations | ~36 |
| Coordinate system | WGS84 (no conversion needed) |
| Exits per station | 1-13 (Orchard MRT has most) |

### All 186 Stations with Centroids

Coordinates below are the centroid of all exits for each station. Use these as representative station locations for area mapping.

| Station | Exits | Lat | Lng |
|---------|-------|-----|-----|
| ADMIRALTY MRT STATION | 4 | 1.440407 | 103.800857 |
| ALJUNIED MRT STATION | 2 | 1.316363 | 103.882485 |
| ANG MO KIO MRT STATION | 4 | 1.369618 | 103.849676 |
| BAKAU LRT STATION | 2 | 1.388013 | 103.905464 |
| BANGKIT LRT STATION | 1 | 1.379853 | 103.772591 |
| BARTLEY MRT STATION | 2 | 1.342875 | 103.879582 |
| BAYFRONT MRT STATION | 5 | 1.282089 | 103.859205 |
| BAYSHORE MRT STATION | 5 | 1.312815 | 103.941583 |
| BEAUTY WORLD MRT STATION | 3 | 1.341087 | 103.775732 |
| BEDOK MRT STATION | 3 | 1.323971 | 103.929412 |
| BEDOK NORTH MRT STATION | 4 | 1.334522 | 103.918514 |
| BEDOK RESERVOIR MRT STATION | 2 | 1.336451 | 103.933187 |
| BENCOOLEN MRT STATION | 3 | 1.298365 | 103.849892 |
| BENDEMEER MRT STATION | 2 | 1.313667 | 103.863147 |
| BISHAN MRT STATION | 5 | 1.350863 | 103.848692 |
| BOON KENG MRT STATION | 3 | 1.319086 | 103.861371 |
| BOON LAY MRT STATION | 6 | 1.338476 | 103.705718 |
| BOTANIC GARDENS MRT STATION | 2 | 1.322610 | 103.815446 |
| BRADDELL MRT STATION | 3 | 1.340828 | 103.846759 |
| BRAS BASAH MRT STATION | 5 | 1.297001 | 103.850526 |
| BRIGHT HILL MRT STATION | 4 | 1.363167 | 103.832869 |
| BUANGKOK MRT STATION | 2 | 1.383030 | 103.893173 |
| BUGIS MRT STATION | 4 | 1.300268 | 103.856209 |
| BUKIT BATOK MRT STATION | 4 | 1.349219 | 103.749699 |
| BUKIT GOMBAK MRT STATION | 4 | 1.359032 | 103.751962 |
| BUKIT PANJANG LRT STATION | 4 | 1.377959 | 103.763054 |
| BUKIT PANJANG MRT STATION | 4 | 1.379285 | 103.761231 |
| BUONA VISTA MRT STATION | 4 | 1.306929 | 103.790659 |
| CALDECOTT MRT STATION | 4 | 1.337487 | 103.840035 |
| CANBERRA MRT STATION | 5 | 1.443227 | 103.829712 |
| CASHEW MRT STATION | 1 | 1.369833 | 103.764234 |
| CHANGI AIRPORT MRT STATION | 2 | 1.356781 | 103.988291 |
| CHENG LIM LRT STATION | 2 | 1.396280 | 103.893803 |
| CHINATOWN MRT STATION | 6 | 1.284642 | 103.844073 |
| CHINESE GARDEN MRT STATION | 3 | 1.341996 | 103.732785 |
| CHOA CHU KANG LRT STATION | 2 | 1.384990 | 103.744608 |
| CHOA CHU KANG MRT STATION | 7 | 1.385425 | 103.744416 |
| CITY HALL MRT STATION | 4 | 1.293206 | 103.852441 |
| CLARKE QUAY MRT STATION | 6 | 1.288616 | 103.846565 |
| CLEMENTI MRT STATION | 4 | 1.314771 | 103.765372 |
| COMMONWEALTH MRT STATION | 4 | 1.302373 | 103.798379 |
| COMPASSVALE LRT STATION | 2 | 1.394431 | 103.900662 |
| CORAL EDGE LRT STATION | 2 | 1.393828 | 103.912680 |
| COVE LRT STATION | 2 | 1.399214 | 103.906052 |
| DAKOTA MRT STATION | 2 | 1.308455 | 103.888643 |
| DAMAI LRT STATION | 2 | 1.405165 | 103.908703 |
| DHOBY GHAUT MRT STATION | 6 | 1.299411 | 103.845502 |
| DOVER MRT STATION | 2 | 1.311554 | 103.778385 |
| DOWNTOWN MRT STATION | 6 | 1.279553 | 103.852771 |
| ESPLANADE MRT STATION | 7 | 1.293194 | 103.855680 |
| EUNOS MRT STATION | 3 | 1.319537 | 103.902897 |
| EXPO MRT STATION | 8 | 1.335180 | 103.962394 |
| FAJAR LRT STATION | 1 | 1.384465 | 103.770676 |
| FARMWAY LRT STATION | 2 | 1.397167 | 103.889261 |
| FARRER PARK MRT STATION | 9 | 1.312161 | 103.854337 |
| FARRER ROAD MRT STATION | 2 | 1.317523 | 103.807677 |
| FERNVALE LRT STATION | 1 | 1.392158 | 103.876262 |
| FORT CANNING MRT STATION | 2 | 1.292618 | 103.844298 |
| GARDENS BY THE BAY MRT STATION | 3 | 1.279167 | 103.867903 |
| GEYLANG BAHRU MRT STATION | 2 | 1.321335 | 103.871675 |
| GREAT WORLD MRT STATION | 6 | 1.294296 | 103.833092 |
| GUL CIRCLE MRT STATION | 2 | 1.318935 | 103.659940 |
| HARBOURFRONT MRT STATION | 6 | 1.265411 | 103.821500 |
| HAVELOCK MRT STATION | 5 | 1.288438 | 103.833734 |
| HAW PAR VILLA MRT STATION | 1 | 1.283055 | 103.782006 |
| HILLVIEW MRT STATION | 2 | 1.362279 | 103.767398 |
| HOLLAND VILLAGE MRT STATION | 3 | 1.311000 | 103.795887 |
| HOUGANG MRT STATION | 3 | 1.371432 | 103.892464 |
| JALAN BESAR MRT STATION | 2 | 1.305179 | 103.855270 |
| JELAPANG LRT STATION | 1 | 1.386833 | 103.764677 |
| JOO KOON MRT STATION | 2 | 1.327729 | 103.678582 |
| JURONG EAST MRT STATION | 4 | 1.333211 | 103.742365 |
| KADALOOR LRT STATION | 2 | 1.399610 | 103.916452 |
| KAKI BUKIT MRT STATION | 2 | 1.335117 | 103.909276 |
| KALLANG MRT STATION | 2 | 1.311661 | 103.871659 |
| KANGKAR LRT STATION | 2 | 1.383920 | 103.902212 |
| KATONG PARK MRT STATION | 2 | 1.297959 | 103.886081 |
| KEAT HONG LRT STATION | 1 | 1.378465 | 103.749227 |
| KEMBANGAN MRT STATION | 2 | 1.321038 | 103.912920 |
| KENT RIDGE MRT STATION | 4 | 1.293487 | 103.784575 |
| KHATIB MRT STATION | 4 | 1.417404 | 103.832937 |
| KING ALBERT PARK MRT STATION | 2 | 1.335757 | 103.783796 |
| KOVAN MRT STATION | 3 | 1.359980 | 103.884827 |
| KRANJI MRT STATION | 4 | 1.424961 | 103.762053 |
| KUPANG LRT STATION | 2 | 1.398221 | 103.881139 |
| LABRADOR PARK MRT STATION | 1 | 1.272107 | 103.802356 |
| LAKESIDE MRT STATION | 3 | 1.344123 | 103.721079 |
| LAVENDER MRT STATION | 2 | 1.307394 | 103.862847 |
| LAYAR LRT STATION | 2 | 1.392085 | 103.880151 |
| LENTOR MRT STATION | 5 | 1.384739 | 103.836552 |
| LITTLE INDIA MRT STATION | 6 | 1.306748 | 103.849279 |
| LORONG CHUAN MRT STATION | 2 | 1.351589 | 103.863926 |
| MACPHERSON MRT STATION | 5 | 1.325871 | 103.889558 |
| MARINA BAY MRT STATION | 5 | 1.275451 | 103.855131 |
| MARINA SOUTH MRT STATION | 4 | 1.274020 | 103.862211 |
| MARINA SOUTH PIER MRT STATION | 2 | 1.270984 | 103.862955 |
| MARINE PARADE MRT STATION | 6 | 1.303777 | 103.906844 |
| MARINE TERRACE MRT STATION | 6 | 1.306694 | 103.915074 |
| MARSILING MRT STATION | 4 | 1.432693 | 103.774110 |
| MARYMOUNT MRT STATION | 2 | 1.348423 | 103.839573 |
| MATTAR MRT STATION | 2 | 1.326857 | 103.883240 |
| MAXWELL MRT STATION | 3 | 1.280715 | 103.843992 |
| MAYFLOWER MRT STATION | 7 | 1.372040 | 103.836766 |
| MERIDIAN LRT STATION | 2 | 1.396901 | 103.908918 |
| MOUNTBATTEN MRT STATION | 2 | 1.306399 | 103.882923 |
| NAPIER MRT STATION | 2 | 1.306640 | 103.819495 |
| NEWTON MRT STATION | 3 | 1.312764 | 103.838114 |
| NIBONG LRT STATION | 2 | 1.411842 | 103.900303 |
| NICOLL HIGHWAY MRT STATION | 2 | 1.299915 | 103.863829 |
| NOVENA MRT STATION | 2 | 1.320495 | 103.843865 |
| OASIS LRT STATION | 2 | 1.402305 | 103.912700 |
| ONE-NORTH MRT STATION | 4 | 1.299794 | 103.787546 |
| ORCHARD BOULEVARD MRT STATION | 2 | 1.303044 | 103.823767 |
| ORCHARD MRT STATION | 13 | 1.303789 | 103.831860 |
| OUTRAM PARK MRT STATION | 8 | 1.280728 | 103.839077 |
| PASIR PANJANG MRT STATION | 1 | 1.276003 | 103.792030 |
| PASIR RIS MRT STATION | 2 | 1.372864 | 103.949235 |
| PAYA LEBAR MRT STATION | 4 | 1.317825 | 103.892201 |
| PENDING LRT STATION | 1 | 1.376297 | 103.771328 |
| PETIR LRT STATION | 1 | 1.377603 | 103.766793 |
| PHOENIX LRT STATION | 1 | 1.378614 | 103.758252 |
| PIONEER MRT STATION | 2 | 1.337588 | 103.697142 |
| POTONG PASIR MRT STATION | 3 | 1.331672 | 103.869001 |
| PROMENADE MRT STATION | 3 | 1.293226 | 103.860349 |
| PUNGGOL LRT STATION | 2 | 1.404369 | 103.901957 |
| PUNGGOL MRT STATION | 2 | 1.405263 | 103.902452 |
| PUNGGOL POINT LRT STATION | 2 | 1.416789 | 103.906756 |
| QUEENSTOWN MRT STATION | 4 | 1.294852 | 103.805893 |
| RAFFLES PLACE MRT STATION | 10 | 1.283704 | 103.851415 |
| RANGGUNG LRT STATION | 2 | 1.384141 | 103.897273 |
| REDHILL MRT STATION | 2 | 1.289428 | 103.817122 |
| RENJONG LRT STATION | 2 | 1.386756 | 103.890424 |
| RIVIERA LRT STATION | 2 | 1.394442 | 103.916099 |
| ROCHOR MRT STATION | 2 | 1.303809 | 103.852740 |
| RUMBIA LRT STATION | 2 | 1.391377 | 103.906062 |
| SAM KEE LRT STATION | 2 | 1.409765 | 103.904915 |
| SAMUDERA LRT STATION | 2 | 1.415886 | 103.902137 |
| SEGAR LRT STATION | 1 | 1.387812 | 103.769410 |
| SEMBAWANG MRT STATION | 4 | 1.448922 | 103.820015 |
| SENGKANG MRT STATION | 4 | 1.391719 | 103.895489 |
| SENJA LRT STATION | 1 | 1.382875 | 103.762326 |
| SERANGOON MRT STATION | 8 | 1.350262 | 103.873297 |
| SHENTON WAY MRT STATION | 6 | 1.277471 | 103.850936 |
| SIGLAP MRT STATION | 4 | 1.309854 | 103.929979 |
| SIMEI MRT STATION | 1 | 1.342662 | 103.953819 |
| SIXTH AVENUE MRT STATION | 2 | 1.331151 | 103.796707 |
| SOMERSET MRT STATION | 4 | 1.300368 | 103.838840 |
| SOO TECK LRT STATION | 2 | 1.405130 | 103.897219 |
| SOUTH VIEW LRT STATION | 1 | 1.380318 | 103.745101 |
| SPRINGLEAF MRT STATION | 3 | 1.398097 | 103.818159 |
| STADIUM MRT STATION | 2 | 1.302941 | 103.875313 |
| STEVENS MRT STATION | 5 | 1.320142 | 103.825788 |
| SUMANG LRT STATION | 2 | 1.408428 | 103.898546 |
| TAI SENG MRT STATION | 2 | 1.335267 | 103.887921 |
| TAMPINES EAST MRT STATION | 4 | 1.356143 | 103.955283 |
| TAMPINES MRT STATION | 7 | 1.354317 | 103.943782 |
| TAMPINES WEST MRT STATION | 2 | 1.345315 | 103.938573 |
| TAN KAH KEE MRT STATION | 2 | 1.325740 | 103.807800 |
| TANAH MERAH MRT STATION | 2 | 1.326960 | 103.945759 |
| TANJONG KATONG MRT STATION | 3 | 1.299428 | 103.897485 |
| TANJONG PAGAR MRT STATION | 9 | 1.276506 | 103.846433 |
| TANJONG RHU MRT STATION | 2 | 1.297330 | 103.873540 |
| TECK LEE LRT STATION | 2 | 1.412902 | 103.906646 |
| TECK WHYE LRT STATION | 1 | 1.376564 | 103.753826 |
| TELOK AYER MRT STATION | 3 | 1.282212 | 103.848707 |
| TELOK BLANGAH MRT STATION | 1 | 1.270721 | 103.809884 |
| THANGGAM LRT STATION | 2 | 1.397195 | 103.875627 |
| TIONG BAHRU MRT STATION | 2 | 1.286061 | 103.827244 |
| TOA PAYOH MRT STATION | 4 | 1.332741 | 103.847285 |
| TONGKANG LRT STATION | 2 | 1.389280 | 103.886023 |
| TUAS CRESCENT MRT STATION | 2 | 1.321004 | 103.649123 |
| TUAS LINK MRT STATION | 2 | 1.340683 | 103.637043 |
| TUAS WEST ROAD MRT STATION | 2 | 1.330027 | 103.639538 |
| UBI MRT STATION | 2 | 1.329891 | 103.899231 |
| UPPER CHANGI MRT STATION | 5 | 1.341548 | 103.961285 |
| UPPER THOMSON MRT STATION | 5 | 1.354527 | 103.832821 |
| WOODLANDS MRT STATION | 7 | 1.436187 | 103.787627 |
| WOODLANDS NORTH MRT STATION | 2 | 1.448492 | 103.785266 |
| WOODLANDS SOUTH MRT STATION | 5 | 1.426972 | 103.793958 |
| WOODLEIGH MRT STATION | 3 | 1.338987 | 103.870834 |
| YEW TEE MRT STATION | 4 | 1.397499 | 103.747267 |
| YIO CHU KANG MRT STATION | 3 | 1.381715 | 103.844809 |
| YISHUN MRT STATION | 5 | 1.429384 | 103.835049 |

**Note:** Two entries use line codes instead of names: CC9 (Mountbatten area), DT4 (Hillview area), DT18 (Telok Ayer area). These appear to be stations with missing name mappings in the dataset.

---

## 5. HDB Carpark Information (Static CSV)

**Dataset ID:** `d_23f946fa557947f93a8043bbef41dd09`
**Access:** Same two-step poll-download as MRT dataset (returns CSV, not GeoJSON)
**File:** `HDBCarparkInformation.csv`

### CSV Structure

| Column | Type | Description |
|--------|------|-------------|
| `car_park_no` | string | Unique ID - **join key to real-time API** |
| `address` | string | Human-readable address (e.g., "BLK 270/271 ALBERT CENTRE BASEMENT CAR PARK") |
| `x_coord` | float | SVY21 Easting (meters) |
| `y_coord` | float | SVY21 Northing (meters) |
| `car_park_type` | string | Physical type of carpark |
| `type_of_parking_system` | string | ELECTRONIC PARKING or COUPON PARKING |
| `short_term_parking` | string | Hours available (e.g., "WHOLE DAY", "7AM-7PM") |
| `free_parking` | string | Free parking availability |
| `night_parking` | string | YES/NO |
| `car_park_decks` | int | Number of decks (0 for surface) |
| `gantry_height` | float | Height clearance in meters |
| `car_park_basement` | string | Y/N |

### Key Statistics

| Metric | Value |
|--------|-------|
| Total carparks | 2,266 |
| Matched to real-time API | 1,982 (87.5%) |
| Coordinate system | SVY21 (must convert to WGS84) |

### Carpark Types Distribution

| Type | Count |
|------|-------|
| MULTI-STOREY CAR PARK | 1,124 |
| SURFACE CAR PARK | 1,072 |
| BASEMENT CAR PARK | 46 |
| SURFACE/MULTI-STOREY CAR PARK | 11 |
| COVERED CAR PARK | 10 |
| MECHANISED AND SURFACE CAR PARK | 2 |
| MECHANISED CAR PARK | 1 |

### Parking System Distribution

| System | Count |
|--------|-------|
| ELECTRONIC PARKING | 2,127 |
| COUPON PARKING | 139 |

### SVY21 Coordinate Ranges

| Dimension | Min | Max |
|-----------|-----|-----|
| x_coord (Easting) | 11,539.1 | 45,264.6 |
| y_coord (Northing) | 28,123.4 | 48,691.4 |

---

## SVY21 to WGS84 Coordinate Conversion

The HDB carpark dataset uses **SVY21** (Singapore's official projected coordinate system) while all other APIs use **WGS84** (lat/lng). Conversion is required.

### SVY21 Parameters

| Parameter | Value |
|-----------|-------|
| Projection | Transverse Mercator |
| Ellipsoid | WGS84 |
| Origin Latitude | 1.366666° N |
| Origin Longitude | 103.833333° E |
| False Northing | 38,744.572 m |
| False Easting | 28,001.642 m |
| Scale Factor | 1.0 |

### Conversion Algorithm (Python)

```python
import math

def svy21_to_wgs84(northing, easting):
    """Convert SVY21 (N, E) to WGS84 (lat, lng).
    NOTE: Input is (y_coord, x_coord) from CSV."""
    a = 6378137.0
    f = 1 / 298.257223563
    oLat = 1.366666 * math.pi / 180
    oLon = 103.833333 * math.pi / 180
    No = 38744.572
    Eo = 28001.642
    k = 1.0

    b = a * (1 - f)
    e2 = 2 * f - f * f
    e4, e6 = e2**2, e2**3

    A0 = 1 - e2/4 - 3*e4/64 - 5*e6/256
    A2 = 3/8 * (e2 + e4/4 + 15*e6/128)
    A4 = 15/256 * (e4 + 3*e6/4)
    A6 = 35*e6/3072

    M0 = a * (A0*oLat - A2*math.sin(2*oLat) + A4*math.sin(4*oLat) - A6*math.sin(6*oLat))
    Mprime = M0 + (northing - No) / k

    # Iterative footpoint latitude
    sigma = Mprime / (a * A0)
    for _ in range(10):
        prev = sigma
        sigma = Mprime/(a*A0) + A2/A0*math.sin(2*sigma) - A4/A0*math.sin(4*sigma) + A6/A0*math.sin(6*sigma)
        if abs(sigma - prev) < 1e-15:
            break

    sinlat, coslat = math.sin(sigma), math.cos(sigma)
    tanlat = sinlat / coslat
    T = tanlat**2
    ep2 = e2 / (1 - e2)
    C = ep2 * coslat**2
    N_val = a / math.sqrt(1 - e2 * sinlat**2)
    R = a * (1 - e2) / (1 - e2 * sinlat**2)**1.5
    D = (easting - Eo) / (N_val * k)

    lat = sigma - (N_val*tanlat/R) * (D**2/2 - (5+3*T+10*C-4*C**2-9*ep2)*D**4/24 + (61+90*T+298*C+45*T**2-252*ep2-3*C**2)*D**6/720)
    lon = oLon + (D - (1+2*T+C)*D**3/6 + (5-2*C+28*T-3*C**2+8*ep2+24*T**2)*D**5/120) / coslat

    return (lat * 180/math.pi, lon * 180/math.pi)

# Usage: svy21_to_wgs84(y_coord, x_coord) -> (lat, lng)
```

### Conversion Validation

| Carpark | SVY21 (x, y) | WGS84 (lat, lng) | Address |
|---------|-------------|-------------------|---------|
| ACB | (30314.8, 31490.5) | (1.301063, 103.854118) | Albert Centre |
| ACM | (33758.4, 33695.5) | (1.321004, 103.885061) | Aljunied Crescent |
| AH1 | (29257.7, 34500.4) | (1.328283, 103.844620) | Jalan Dusun |
| AK19 | (28185.4, 39012.7) | (1.369091, 103.834985) | Ang Mo Kio St 21 |

Converted ranges: Lat 1.270612-1.456622, Lng 103.685407-103.988454 (matches Singapore bounds).

---

## Mapping Data to Areas and Regions

### Strategy: Point-in-Polygon or Nearest Centroid

All data sources provide or can be converted to WGS84 lat/lng coordinates. To map each data point to one of the 47 URA planning areas:

1. **Best approach:** Use planning area boundary polygons (available from URA) for point-in-polygon tests
2. **Simpler approach:** Define centroid for each planning area and assign points to nearest centroid

### Linking Carpark Real-time to Location

```
Real-time API (carpark_number)
    → JOIN on car_park_no →
HDB CSV (x_coord, y_coord)
    → SVY21→WGS84 conversion →
(lat, lng)
    → Point-in-area mapping →
Area/Region assignment
```

**Coverage:** 1,982 of 1,986 real-time carparks (99.8%) have location data via HDB join. Only 4 carpark IDs (ACE, L7, L8, W56L) lack location data.

### Data Freshness Summary

| Data | Poll Frequency | Staleness Risk |
|------|---------------|----------------|
| Traffic images | Every 1 min | Low (images refresh frequently) |
| Taxi positions | Every 30 sec | Low (real-time GPS) |
| Carpark availability | Every 1 min | Low (sensor-based) |
| MRT exits | Static | None (infrastructure doesn't move) |
| HDB carpark info | Static | Very low (new carparks added occasionally) |
