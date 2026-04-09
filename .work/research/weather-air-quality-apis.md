# Singapore data.gov.sg Weather & Air Quality APIs - Complete Research

> Fetched: 2026-04-05 ~16:50 SGT

## Table of Contents
1. [API Overview](#api-overview)
2. [Weather APIs](#weather-apis)
   - [2-Hour Weather Forecast](#1-2-hour-weather-forecast)
   - [24-Hour Weather Forecast](#2-24-hour-weather-forecast)
   - [4-Day Weather Forecast](#3-4-day-weather-forecast)
   - [Rainfall](#4-rainfall)
   - [Air Temperature](#5-air-temperature)
   - [Relative Humidity](#6-relative-humidity)
   - [Wind Direction](#7-wind-direction)
   - [Wind Speed](#8-wind-speed)
3. [Air Quality APIs](#air-quality-apis)
   - [PM2.5](#9-pm25)
   - [PSI](#10-psi)
   - [UV Index](#11-uv-index)
4. [Geographic Entities](#geographic-entities)
   - [47 Forecast Areas (complete list)](#47-forecast-areas)
   - [5 Regions](#5-regions)
   - [Rainfall Stations (62)](#rainfall-stations-62)
   - [Weather Stations (15)](#weather-stations-15)
5. [Entity Mapping Analysis](#entity-mapping-analysis)
   - [Area-to-Region Mapping](#area-to-region-mapping)
   - [Station-to-Area Proximity](#station-to-area-proximity)

---

## API Overview

Base URL: `https://api.data.gov.sg/v1/environment/`

All endpoints are **GET**, require **no authentication**, and return JSON.

### Common Query Parameters

| Parameter | Format | Description |
|-----------|--------|-------------|
| `date_time` | `YYYY-MM-DDTHH:mm:ss` | Returns single reading closest to the specified timestamp |
| `date` | `YYYY-MM-DD` | Returns all readings for the entire day |

- No parameters: returns the latest available reading
- `date_time` on station-based APIs (temp, humidity, wind, rainfall): returns **1 station** (nearest to some default point)
- `date` on station-based APIs: returns **all stations** with all readings for the day

### Three Geographic Dimensions

| Dimension | Count | Used By |
|-----------|-------|---------|
| **Areas** | 47 named neighborhoods | 2-hour forecast |
| **Regions** | 5 (north/south/east/west/central) | 24-hour forecast, PM2.5, PSI |
| **Stations** | 62 (rainfall) / 15 (weather) | Rainfall, air-temp, humidity, wind |

---

## Weather APIs

### 1. 2-Hour Weather Forecast

**Endpoint:** `GET /2-hour-weather-forecast`
**Update frequency:** Every 30 minutes (valid period = 2 hours)
**Geographic dimension:** 47 named areas

#### Response Structure

```json
{
  "area_metadata": [
    {
      "name": "Ang Mo Kio",                    // string - area name
      "label_location": {
        "latitude": 1.375,                      // number - for map label placement
        "longitude": 103.839                    // number
      }
    }
    // ... 47 areas total
  ],
  "items": [
    {
      "update_timestamp": "2026-04-05T16:46:53+08:00",   // string (ISO 8601)
      "timestamp": "2026-04-05T16:38:00+08:00",          // string (ISO 8601) - data timestamp
      "valid_period": {
        "start": "2026-04-05T16:30:00+08:00",            // string (ISO 8601)
        "end": "2026-04-05T18:30:00+08:00"               // string (ISO 8601)
      },
      "forecasts": [
        {
          "area": "Ang Mo Kio",                           // string - matches area_metadata.name
          "forecast": "Partly Cloudy (Day)"               // string - weather description
        }
        // ... 47 entries (one per area)
      ]
    }
  ],
  "api_info": { "status": "healthy" }                    // string
}
```

**Forecast values observed:** "Partly Cloudy (Day)", "Showers", "Thundery Showers", "Cloudy", "Partly Cloudy (Night)", "Fair (Day)", "Fair (Night)", "Light Showers", "Heavy Thundery Showers", "Light Rain", "Moderate Rain", "Heavy Rain", "Passing Showers", "Windy", "Hazy"

**With `date` parameter:** Returns all ~57 forecast items for the day (one per 30-min update cycle).

---

### 2. 24-Hour Weather Forecast

**Endpoint:** `GET /24-hour-weather-forecast`
**Update frequency:** Multiple times daily (covers 24h from issue time)
**Geographic dimension:** 5 regions

#### Response Structure

```json
{
  "items": [
    {
      "update_timestamp": "2026-04-05T13:00:57+08:00",
      "timestamp": "2026-04-05T12:52:00+08:00",
      "valid_period": {
        "start": "2026-04-05T12:00:00+08:00",
        "end": "2026-04-06T12:00:00+08:00"
      },
      "general": {
        "forecast": "Thundery Showers",                   // string - overall forecast
        "relative_humidity": {
          "low": 60,                                       // number (percentage)
          "high": 95                                       // number (percentage)
        },
        "temperature": {
          "low": 25,                                       // number (deg C)
          "high": 35                                       // number (deg C)
        },
        "wind": {
          "speed": {
            "low": 5,                                      // number (km/h)
            "high": 10                                     // number (km/h)
          },
          "direction": "VARIABLE"                          // string
        }
      },
      "periods": [
        {
          "time": {
            "start": "2026-04-05T12:00:00+08:00",
            "end": "2026-04-05T18:00:00+08:00"
          },
          "regions": {
            "west": "Thundery Showers",                    // string
            "east": "Thundery Showers",                    // string
            "central": "Thundery Showers",                 // string
            "south": "Thundery Showers",                   // string
            "north": "Thundery Showers"                    // string
          }
        }
        // 3 periods: afternoon (12-18), night (18-06), morning (06-12)
      ]
    }
  ],
  "api_info": { "status": "healthy" }
}
```

**Periods:** Typically 3 sub-periods splitting the 24h window:
- Afternoon: 12:00 - 18:00
- Night: 18:00 - 06:00 (next day)
- Morning: 06:00 - 12:00 (next day)

---

### 3. 4-Day Weather Forecast

**Endpoint:** `GET /4-day-weather-forecast`
**Update frequency:** Twice daily (morning and afternoon)
**Geographic dimension:** National (no area/region breakdown)

#### Response Structure

```json
{
  "items": [
    {
      "update_timestamp": "2026-04-05T09:11:16+08:00",
      "timestamp": "2026-04-05T08:58:00+08:00",
      "forecasts": [
        {
          "date": "2026-04-06",                            // string (YYYY-MM-DD)
          "timestamp": "2026-04-06T00:00:00+08:00",        // string (ISO 8601)
          "forecast": "Afternoon thundery showers",        // string - text description
          "temperature": {
            "low": 24,                                      // number (deg C)
            "high": 34                                      // number (deg C)
          },
          "relative_humidity": {
            "low": 60,                                      // number (percentage)
            "high": 95                                      // number (percentage)
          },
          "wind": {
            "speed": {
              "low": 5,                                     // number (km/h)
              "high": 10                                    // number (km/h)
            },
            "direction": "VARIABLE"                        // string
          }
        }
        // 4 forecast entries (one per day, starting from tomorrow)
      ]
    }
  ],
  "api_info": { "status": "healthy" }
}
```

---

### 4. Rainfall

**Endpoint:** `GET /rainfall`
**Update frequency:** Every 5 minutes
**Geographic dimension:** 62 rainfall stations
**Reading type:** `TB1 Rainfall 5 Minute Total F`
**Reading unit:** `mm`

#### Response Structure

```json
{
  "metadata": {
    "stations": [
      {
        "id": "S77",                                       // string - station ID
        "device_id": "S77",                                // string - same as id
        "name": "Alexandra Road",                          // string - station name
        "location": {
          "latitude": 1.2937,                              // number
          "longitude": 103.8125                            // number
        }
      }
      // ... 62 stations total
    ],
    "reading_type": "TB1 Rainfall 5 Minute Total F",      // string
    "reading_unit": "mm"                                   // string
  },
  "items": [
    {
      "timestamp": "2026-04-05T16:45:00+08:00",           // string (ISO 8601)
      "readings": [
        {
          "station_id": "S77",                             // string - matches stations[].id
          "value": 0                                       // number (mm) - 5-min rainfall total
        }
        // ... one per station
      ]
    }
  ],
  "api_info": { "status": "healthy" }
}
```

**With `date` parameter:** Returns ~201 items (one per 5-min interval for the day so far), each with readings from all 62 stations.

---

### 5. Air Temperature

**Endpoint:** `GET /air-temperature`
**Update frequency:** Every 1 minute
**Geographic dimension:** 15 weather stations
**Reading type:** `DBT 1M F`
**Reading unit:** `deg C`

#### Response Structure

```json
{
  "metadata": {
    "stations": [
      {
        "id": "S109",
        "device_id": "S109",
        "name": "Ang Mo Kio Avenue 5",
        "location": { "latitude": 1.3764, "longitude": 103.8492 }
      }
      // ... 15 stations
    ],
    "reading_type": "DBT 1M F",
    "reading_unit": "deg C"
  },
  "items": [
    {
      "timestamp": "2026-04-05T16:50:00+08:00",
      "readings": [
        { "station_id": "S107", "value": 29.6 }           // number (deg C)
        // ... one per station
      ]
    }
  ],
  "api_info": { "status": "healthy" }
}
```

**With `date` parameter:** Returns ~1010 items (one per minute), each with 15 station readings.

**NOTE:** Without `date`, calling with no params or `date_time` returns only **1 station** (nearest to default/specified location). Use `date` param to get **all 15 stations**.

---

### 6. Relative Humidity

**Endpoint:** `GET /relative-humidity`
**Update frequency:** Every 1 minute
**Geographic dimension:** 15 weather stations (same as air-temp)
**Reading type:** `RH 1M F`
**Reading unit:** `percentage`

#### Response Structure

Same structure as air-temperature. Values are percentages (e.g., 78.4).

#### Stations (15 - same as air-temperature)

| ID | Name | Lat | Lon |
|----|------|-----|-----|
| S109 | Ang Mo Kio Avenue 5 | 1.37640 | 103.84920 |
| S117 | Banyan Road | 1.25600 | 103.67900 |
| S50 | Clementi Road | 1.33370 | 103.77680 |
| S107 | East Coast Parkway | 1.31350 | 103.96250 |
| S43 | Kim Chuan Road | 1.33990 | 103.88780 |
| S44 | Nanyang Avenue | 1.34583 | 103.68166 |
| S06 | Paya Lebar Airport | 1.35240 | 103.90070 |
| S106 | Pulau Ubin | 1.41680 | 103.96730 |
| S111 | Scotts Road | 1.31055 | 103.83650 |
| S102 | Semakau Island Landfill | 1.18900 | 103.76800 |
| S60 | Sentosa | 1.25000 | 103.82790 |
| S115 | Tuas South Avenue 3 | 1.29377 | 103.61843 |
| S24 | Upper Changi Road North | 1.36780 | 103.98260 |
| S116 | West Coast Highway | 1.28100 | 103.75400 |
| S104 | Woodlands Avenue 9 | 1.44387 | 103.78538 |

---

### 7. Wind Direction

**Endpoint:** `GET /wind-direction`
**Update frequency:** Every 1 minute
**Geographic dimension:** 15 weather stations (slightly different set)
**Reading type:** `Wind Dir AVG (S) 10M M1M`
**Reading unit:** `degrees` (0-360, compass bearing)

#### Response Structure

Same structure as air-temperature. Values are compass degrees (e.g., 115 = ESE).

#### Stations (15 - differs from air-temp: adds S108, S121; removes S102, S24)

| ID | Name | Lat | Lon |
|----|------|-----|-----|
| S109 | Ang Mo Kio Avenue 5 | 1.37640 | 103.84920 |
| S117 | Banyan Road | 1.25600 | 103.67900 |
| S50 | Clementi Road | 1.33370 | 103.77680 |
| S107 | East Coast Parkway | 1.31350 | 103.96250 |
| S43 | Kim Chuan Road | 1.33990 | 103.88780 |
| S108 | Marina Gardens Drive | 1.27990 | 103.87030 |
| S44 | Nanyang Avenue | 1.34583 | 103.68166 |
| S121 | Old Choa Chu Kang Road | 1.37288 | 103.72244 |
| S06 | Paya Lebar Airport | 1.35240 | 103.90070 |
| S106 | Pulau Ubin | 1.41680 | 103.96730 |
| S111 | Scotts Road | 1.31055 | 103.83650 |
| S60 | Sentosa | 1.25000 | 103.82790 |
| S115 | Tuas South Avenue 3 | 1.29377 | 103.61843 |
| S116 | West Coast Highway | 1.28100 | 103.75400 |
| S104 | Woodlands Avenue 9 | 1.44387 | 103.78538 |

---

### 8. Wind Speed

**Endpoint:** `GET /wind-speed`
**Update frequency:** Every 1 minute
**Geographic dimension:** 15 weather stations (same as wind-direction)
**Reading type:** `Wind Speed AVG(S)10M M1M`
**Reading unit:** `knots`

#### Response Structure

Same structure as air-temperature. Values are in knots (e.g., 4.6).

#### Stations

Same 15 stations as wind-direction.

---

## Air Quality APIs

### 9. PM2.5

**Endpoint:** `GET /pm25`
**Update frequency:** Every 1 hour
**Geographic dimension:** 5 regions

#### Response Structure

```json
{
  "region_metadata": [
    {
      "name": "west",
      "label_location": { "latitude": 1.35735, "longitude": 103.7 }
    },
    {
      "name": "east",
      "label_location": { "latitude": 1.35735, "longitude": 103.94 }
    },
    {
      "name": "central",
      "label_location": { "latitude": 1.35735, "longitude": 103.82 }
    },
    {
      "name": "south",
      "label_location": { "latitude": 1.29587, "longitude": 103.82 }
    },
    {
      "name": "north",
      "label_location": { "latitude": 1.41803, "longitude": 103.82 }
    }
  ],
  "items": [
    {
      "timestamp": "2026-04-05T16:00:00+08:00",
      "update_timestamp": "2026-04-05T16:01:08+08:00",
      "readings": {
        "pm25_one_hourly": {
          "west": 21,                                      // number (ug/m3)
          "east": 15,
          "central": 30,
          "south": 8,
          "north": 12
        }
      }
    }
  ],
  "api_info": { "status": "healthy" }
}
```

**Reading keys:**
- `pm25_one_hourly` - 1-hour average PM2.5 concentration (ug/m3)

---

### 10. PSI

**Endpoint:** `GET /psi`
**Update frequency:** Every 1 hour
**Geographic dimension:** 5 regions (same as PM2.5)

#### Response Structure

```json
{
  "region_metadata": [
    // Same 5 regions as PM2.5 with same label_locations
  ],
  "items": [
    {
      "timestamp": "2026-04-05T16:00:00+08:00",
      "update_timestamp": "2026-04-05T16:01:09+08:00",
      "readings": {
        "o3_sub_index":              { "west": 17, "east": 21, "central": 28, "south": 19, "north": 34 },
        "pm10_twenty_four_hourly":   { "west": 30, "east": 29, "central": 38, "south": 22, "north": 21 },
        "pm10_sub_index":            { "west": 30, "east": 29, "central": 38, "south": 22, "north": 21 },
        "co_sub_index":              { "west": 5,  "east": 5,  "central": 5,  "south": 5,  "north": 2 },
        "pm25_twenty_four_hourly":   { "west": 22, "east": 19, "central": 25, "south": 12, "north": 15 },
        "so2_sub_index":             { "west": 4,  "east": 3,  "central": 2,  "south": 1,  "north": 2 },
        "co_eight_hour_max":         { "west": 0,  "east": 0,  "central": 0,  "south": 0,  "north": 0 },
        "no2_one_hour_max":          { "west": 14, "east": 39, "central": 25, "south": 19, "north": 14 },
        "so2_twenty_four_hourly":    { "west": 7,  "east": 5,  "central": 3,  "south": 2,  "north": 3 },
        "pm25_sub_index":            { "west": 62, "east": 58, "central": 66, "south": 50, "north": 55 },
        "psi_twenty_four_hourly":    { "west": 62, "east": 58, "central": 66, "south": 50, "north": 55 },
        "o3_eight_hour_max":         { "west": 39, "east": 49, "central": 66, "south": 46, "north": 80 }
      }
    }
  ],
  "api_info": { "status": "healthy" }
}
```

**Reading keys (12 total):**
| Key | Type | Description |
|-----|------|-------------|
| `psi_twenty_four_hourly` | number | 24-hour PSI (the headline index) |
| `pm25_twenty_four_hourly` | number | 24h PM2.5 concentration (ug/m3) |
| `pm25_sub_index` | number | PM2.5 sub-index |
| `pm10_twenty_four_hourly` | number | 24h PM10 concentration (ug/m3) |
| `pm10_sub_index` | number | PM10 sub-index |
| `o3_sub_index` | number | Ozone sub-index |
| `o3_eight_hour_max` | number | 8h max ozone |
| `co_sub_index` | number | CO sub-index |
| `co_eight_hour_max` | number | 8h max CO (mg/m3) |
| `so2_sub_index` | number | SO2 sub-index |
| `so2_twenty_four_hourly` | number | 24h SO2 concentration (ug/m3) |
| `no2_one_hour_max` | number | 1h max NO2 (ug/m3) |

---

### 11. UV Index

**Endpoint:** `GET /uv-index`
**Update frequency:** Every 1 hour (during daylight hours ~07:00-19:00)
**Geographic dimension:** National (single value, no area/region breakdown)

#### Response Structure

```json
{
  "items": [
    {
      "timestamp": "2026-04-05T16:00:00+08:00",
      "update_timestamp": "2026-04-05T16:11:11+08:00",
      "index": [
        { "value": 3, "timestamp": "2026-04-05T16:00:00+08:00" },
        { "value": 4, "timestamp": "2026-04-05T15:00:00+08:00" },
        { "value": 6, "timestamp": "2026-04-05T14:00:00+08:00" },
        { "value": 9, "timestamp": "2026-04-05T13:00:00+08:00" },
        { "value": 4, "timestamp": "2026-04-05T12:00:00+08:00" },
        { "value": 3, "timestamp": "2026-04-05T11:00:00+08:00" },
        { "value": 2, "timestamp": "2026-04-05T10:00:00+08:00" },
        { "value": 1, "timestamp": "2026-04-05T09:00:00+08:00" },
        { "value": 0, "timestamp": "2026-04-05T08:00:00+08:00" },
        { "value": 0, "timestamp": "2026-04-05T07:00:00+08:00" }
      ]
    }
  ],
  "api_info": { "status": "healthy" }
}
```

**UV Index scale:** 0-2 Low, 3-5 Moderate, 6-7 High, 8-10 Very High, 11+ Extreme

**Note:** The `index` array contains historical hourly values for the current day (most recent first), not forecasts. Each item contains multiple hourly readings.

---

## Geographic Entities

### 47 Forecast Areas

These are the 47 named neighborhoods used by the 2-hour weather forecast. Each has a `label_location` coordinate for map placement.

| # | Area | Latitude | Longitude |
|---|------|----------|-----------|
| 1 | Ang Mo Kio | 1.375000 | 103.839000 |
| 2 | Bedok | 1.321000 | 103.924000 |
| 3 | Bishan | 1.350772 | 103.839000 |
| 4 | Boon Lay | 1.304000 | 103.701000 |
| 5 | Bukit Batok | 1.353000 | 103.754000 |
| 6 | Bukit Merah | 1.277000 | 103.819000 |
| 7 | Bukit Panjang | 1.362000 | 103.771950 |
| 8 | Bukit Timah | 1.325000 | 103.791000 |
| 9 | Central Water Catchment | 1.380000 | 103.805000 |
| 10 | Changi | 1.357000 | 103.987000 |
| 11 | Choa Chu Kang | 1.377000 | 103.745000 |
| 12 | City | 1.292000 | 103.844000 |
| 13 | Clementi | 1.315000 | 103.760000 |
| 14 | Geylang | 1.318000 | 103.884000 |
| 15 | Hougang | 1.361218 | 103.886000 |
| 16 | Jalan Bahar | 1.347000 | 103.670000 |
| 17 | Jurong East | 1.326000 | 103.737000 |
| 18 | Jurong Island | 1.266000 | 103.699000 |
| 19 | Jurong West | 1.340390 | 103.705000 |
| 20 | Kallang | 1.312000 | 103.862000 |
| 21 | Lim Chu Kang | 1.423000 | 103.717332 |
| 22 | Mandai | 1.419000 | 103.812000 |
| 23 | Marine Parade | 1.297000 | 103.891000 |
| 24 | Novena | 1.327000 | 103.826000 |
| 25 | Pasir Ris | 1.370000 | 103.948000 |
| 26 | Paya Lebar | 1.358000 | 103.914000 |
| 27 | Pioneer | 1.315000 | 103.675000 |
| 28 | Pulau Tekong | 1.403000 | 104.053000 |
| 29 | Pulau Ubin | 1.404000 | 103.960000 |
| 30 | Punggol | 1.401000 | 103.904000 |
| 31 | Queenstown | 1.291000 | 103.785760 |
| 32 | Seletar | 1.404000 | 103.869000 |
| 33 | Sembawang | 1.445000 | 103.818495 |
| 34 | Sengkang | 1.384000 | 103.891443 |
| 35 | Sentosa | 1.243000 | 103.832000 |
| 36 | Serangoon | 1.357000 | 103.865000 |
| 37 | Southern Islands | 1.208000 | 103.842000 |
| 38 | Sungei Kadut | 1.413000 | 103.756000 |
| 39 | Tampines | 1.345000 | 103.944000 |
| 40 | Tanglin | 1.308000 | 103.813000 |
| 41 | Tengah | 1.374000 | 103.715000 |
| 42 | Toa Payoh | 1.334304 | 103.856327 |
| 43 | Tuas | 1.294947 | 103.635000 |
| 44 | Western Islands | 1.205926 | 103.746000 |
| 45 | Western Water Catchment | 1.405000 | 103.689000 |
| 46 | Woodlands | 1.432000 | 103.786528 |
| 47 | Yishun | 1.418000 | 103.839000 |

### 5 Regions

Used by 24-hour forecast, PM2.5, and PSI APIs. All share the same `region_metadata`.

| Region | Latitude | Longitude |
|--------|----------|-----------|
| west | 1.35735 | 103.70000 |
| east | 1.35735 | 103.94000 |
| central | 1.35735 | 103.82000 |
| south | 1.29587 | 103.82000 |
| north | 1.41803 | 103.82000 |

### Rainfall Stations (62)

| ID | Name | Lat | Lon |
|----|------|-----|-----|
| S77 | Alexandra Road | 1.29370 | 103.81250 |
| S216 | Ang Mo Kio Avenue 10 | 1.36019 | 103.85335 |
| S109 | Ang Mo Kio Avenue 5 | 1.37640 | 103.84920 |
| S117 | Banyan Road | 1.25600 | 103.67900 |
| S217 | Bishan Street 13 | 1.35041 | 103.85526 |
| S218 | Bukit Batok Street 34 | 1.36491 | 103.75065 |
| S64 | Bukit Panjang Road | 1.38240 | 103.76030 |
| S90 | Bukit Timah Road | 1.31910 | 103.81910 |
| S208 | Changi East Close | 1.31360 | 104.00317 |
| S201 | Clementi Park | 1.32311 | 103.76714 |
| S50 | Clementi Road | 1.33370 | 103.77680 |
| S220 | Compassvale Lane | 1.38666 | 103.89797 |
| S213 | Coronation Walk | 1.32427 | 103.80970 |
| S107 | East Coast Parkway | 1.31350 | 103.96250 |
| S215 | Geylang East Central | 1.32785 | 103.88899 |
| S222 | Henderson Road | 1.28987 | 103.82364 |
| S120 | Holland Road | 1.30874 | 103.81800 |
| S221 | Hougang Avenue 1 | 1.35691 | 103.89088 |
| S33 | Jurong Pier Road | 1.30810 | 103.71000 |
| S229 | Jurong West Street 42 | 1.35167 | 103.72195 |
| S228 | Jurong West Street 73 | 1.34703 | 103.70073 |
| S71 | Kent Ridge Road | 1.29230 | 103.78150 |
| S43 | Kim Chuan Road | 1.33990 | 103.88780 |
| S211 | Kranji Road | 1.42918 | 103.75711 |
| S66 | Kranji Way | 1.43870 | 103.73630 |
| S112 | Lim Chu Kang Road | 1.43854 | 103.70131 |
| S07 | Lornie Road | 1.34150 | 103.83340 |
| S226 | Malan Road | 1.27472 | 103.80389 |
| S40 | Mandai Lake Road | 1.40440 | 103.78962 |
| S223 | Margaret Drive | 1.29984 | 103.80264 |
| S108 | Marina Gardens Drive | 1.27990 | 103.87030 |
| S113 | Marine Parade Road | 1.30648 | 103.91040 |
| S44 | Nanyang Avenue | 1.34583 | 103.68166 |
| S119 | Nicoll Highway | 1.30105 | 103.86660 |
| S35 | Old Toh Tuck Road | 1.33290 | 103.75560 |
| S203 | Pasir Panjang | 1.29164 | 103.77020 |
| S94 | Pasir Ris Street 51 | 1.36620 | 103.95280 |
| S06 | Paya Lebar Airport | 1.35240 | 103.90070 |
| S78 | Poole Road | 1.30703 | 103.89067 |
| S106 | Pulau Ubin | 1.41680 | 103.96730 |
| S81 | Punggol Central | 1.40290 | 103.90920 |
| S111 | Scotts Road | 1.31055 | 103.83650 |
| S900 | Seletar Aerospace View | 1.41284 | 103.86922 |
| S102 | Semakau Island Landfill | 1.18900 | 103.76800 |
| S60 | Sentosa | 1.25000 | 103.82790 |
| S84 | Simei Avenue | 1.34370 | 103.94440 |
| S79 | Somerset Road | 1.30040 | 103.83720 |
| S92 | South Buona Vista Road | 1.28410 | 103.78860 |
| S214 | Tanjong Rhu | 1.29911 | 103.88289 |
| S88 | Toa Payoh North | 1.34270 | 103.84820 |
| S123 | Towner Road | 1.32140 | 103.85770 |
| S115 | Tuas South Avenue 3 | 1.29377 | 103.61843 |
| S24 | Upper Changi Road North | 1.36780 | 103.98260 |
| S69 | Upper Peirce Reservoir Park | 1.37000 | 103.80500 |
| S08 | Upper Thomson Road | 1.37010 | 103.82710 |
| S116 | West Coast Highway | 1.28100 | 103.75400 |
| S230 | West Coast Road | 1.30167 | 103.76444 |
| S104 | Woodlands Avenue 9 | 1.44387 | 103.78538 |
| S210 | Woodlands Centre | 1.44003 | 103.76904 |
| S227 | Woodlands Drive 62 | 1.43944 | 103.80389 |
| S219 | Yio Chu Kang Road | 1.37999 | 103.87643 |
| S209 | Yishun Ring Road | 1.42111 | 103.84472 |

### Weather Stations (15)

Used by air-temperature and relative-humidity (identical set). Wind direction and wind speed use a slightly different set of 15 (noted below).

| ID | Name | Lat | Lon | Temp/Humidity | Wind |
|----|------|-----|-----|:---:|:---:|
| S109 | Ang Mo Kio Avenue 5 | 1.37640 | 103.84920 | Yes | Yes |
| S117 | Banyan Road | 1.25600 | 103.67900 | Yes | Yes |
| S50 | Clementi Road | 1.33370 | 103.77680 | Yes | Yes |
| S107 | East Coast Parkway | 1.31350 | 103.96250 | Yes | Yes |
| S43 | Kim Chuan Road | 1.33990 | 103.88780 | Yes | Yes |
| S108 | Marina Gardens Drive | 1.27990 | 103.87030 | No | Yes |
| S44 | Nanyang Avenue | 1.34583 | 103.68166 | Yes | Yes |
| S121 | Old Choa Chu Kang Road | 1.37288 | 103.72244 | No | Yes |
| S06 | Paya Lebar Airport | 1.35240 | 103.90070 | Yes | Yes |
| S106 | Pulau Ubin | 1.41680 | 103.96730 | Yes | Yes |
| S111 | Scotts Road | 1.31055 | 103.83650 | Yes | Yes |
| S102 | Semakau Island Landfill | 1.18900 | 103.76800 | Yes | No |
| S60 | Sentosa | 1.25000 | 103.82790 | Yes | Yes |
| S115 | Tuas South Avenue 3 | 1.29377 | 103.61843 | Yes | Yes |
| S24 | Upper Changi Road North | 1.36780 | 103.98260 | Yes | No |
| S116 | West Coast Highway | 1.28100 | 103.75400 | Yes | Yes |
| S104 | Woodlands Avenue 9 | 1.44387 | 103.78538 | Yes | Yes |

**Note:** 17 unique station IDs across all weather endpoints. S108, S121 only report wind. S102, S24 only report temp/humidity.

---

## Entity Mapping Analysis

### Area-to-Region Mapping

Based on geographic coordinates. The 5 regions divide Singapore roughly as:
- **North** (lat > ~1.39): Sembawang, Woodlands, Yishun, Mandai, Lim Chu Kang, Sungei Kadut, Western Water Catchment, Seletar, Punggol, Pulau Ubin, Pulau Tekong
- **South** (lat < ~1.31): City, Bukit Merah, Queenstown, Sentosa, Southern Islands, Marine Parade, Jurong Island, Western Islands, Tuas
- **East** (lon > ~1.88): Bedok, Changi, Pasir Ris, Tampines, Paya Lebar, Geylang
- **West** (lon < ~1.75): Boon Lay, Bukit Batok, Bukit Panjang, Choa Chu Kang, Clementi, Jalan Bahar, Jurong East, Jurong West, Pioneer, Tengah
- **Central** (middle): Ang Mo Kio, Bishan, Bukit Timah, Central Water Catchment, Hougang, Kallang, Novena, Serangoon, Sengkang, Tanglin, Toa Payoh

#### Detailed Area-to-Region Assignment

Classified by longitude (east/west threshold ~103.88) and latitude (north/south threshold ~1.31/1.39):

| Area | Region | Rationale |
|------|--------|-----------|
| **Ang Mo Kio** | north | lat 1.375, lon 103.839 - north-central |
| **Bedok** | east | lat 1.321, lon 103.924 - east |
| **Bishan** | central | lat 1.351, lon 103.839 |
| **Boon Lay** | west | lat 1.304, lon 103.701 |
| **Bukit Batok** | west | lat 1.353, lon 103.754 |
| **Bukit Merah** | south | lat 1.277, lon 103.819 |
| **Bukit Panjang** | west | lat 1.362, lon 103.772 |
| **Bukit Timah** | central | lat 1.325, lon 103.791 |
| **Central Water Catchment** | north | lat 1.380, lon 103.805 |
| **Changi** | east | lat 1.357, lon 103.987 |
| **Choa Chu Kang** | west | lat 1.377, lon 103.745 |
| **City** | south | lat 1.292, lon 103.844 |
| **Clementi** | west | lat 1.315, lon 103.760 |
| **Geylang** | east | lat 1.318, lon 103.884 |
| **Hougang** | east | lat 1.361, lon 103.886 |
| **Jalan Bahar** | west | lat 1.347, lon 103.670 |
| **Jurong East** | west | lat 1.326, lon 103.737 |
| **Jurong Island** | south | lat 1.266, lon 103.699 - offshore south-west |
| **Jurong West** | west | lat 1.340, lon 103.705 |
| **Kallang** | central | lat 1.312, lon 103.862 |
| **Lim Chu Kang** | north | lat 1.423, lon 103.717 - north-west |
| **Mandai** | north | lat 1.419, lon 103.812 |
| **Marine Parade** | south | lat 1.297, lon 103.891 |
| **Novena** | central | lat 1.327, lon 103.826 |
| **Pasir Ris** | east | lat 1.370, lon 103.948 |
| **Paya Lebar** | east | lat 1.358, lon 103.914 |
| **Pioneer** | west | lat 1.315, lon 103.675 |
| **Pulau Tekong** | east | lat 1.403, lon 104.053 - far east |
| **Pulau Ubin** | east | lat 1.404, lon 103.960 - north-east island |
| **Punggol** | north | lat 1.401, lon 103.904 - north-east |
| **Queenstown** | south | lat 1.291, lon 103.786 |
| **Seletar** | north | lat 1.404, lon 103.869 |
| **Sembawang** | north | lat 1.445, lon 103.818 |
| **Sengkang** | north | lat 1.384, lon 103.891 |
| **Sentosa** | south | lat 1.243, lon 103.832 |
| **Serangoon** | central | lat 1.357, lon 103.865 |
| **Southern Islands** | south | lat 1.208, lon 103.842 |
| **Sungei Kadut** | north | lat 1.413, lon 103.756 |
| **Tampines** | east | lat 1.345, lon 103.944 |
| **Tanglin** | central | lat 1.308, lon 103.813 |
| **Tengah** | west | lat 1.374, lon 103.715 |
| **Toa Payoh** | central | lat 1.334, lon 103.856 |
| **Tuas** | west | lat 1.295, lon 103.635 - far west |
| **Western Islands** | south | lat 1.206, lon 103.746 - offshore south-west |
| **Western Water Catchment** | north | lat 1.405, lon 103.689 - north-west |
| **Woodlands** | north | lat 1.432, lon 103.787 |
| **Yishun** | north | lat 1.418, lon 103.839 |

#### Summary Count by Region

| Region | Area Count | Areas |
|--------|-----------|-------|
| **North** | 13 | Ang Mo Kio, Central Water Catchment, Lim Chu Kang, Mandai, Punggol, Seletar, Sembawang, Sengkang, Sungei Kadut, Western Water Catchment, Woodlands, Yishun |
| **South** | 9 | Bukit Merah, City, Jurong Island, Marine Parade, Queenstown, Sentosa, Southern Islands, Western Islands |
| **East** | 10 | Bedok, Changi, Geylang, Hougang, Pasir Ris, Paya Lebar, Pulau Tekong, Pulau Ubin, Tampines |
| **West** | 10 | Boon Lay, Bukit Batok, Bukit Panjang, Choa Chu Kang, Clementi, Jalan Bahar, Jurong East, Jurong West, Pioneer, Tengah, Tuas |
| **Central** | 7 | Bishan, Bukit Timah, Kallang, Novena, Serangoon, Tanglin, Toa Payoh |

**Note:** Some areas sit on region boundaries (e.g., Ang Mo Kio could be central/north, Geylang could be central/east). The above uses the region label_location coordinates as centroids for proximity assignment. The NEA's own 24-hour forecast regions may differ slightly in boundary definitions since they are not published.

### Station-to-Area Proximity

Nearest rainfall station(s) for each of the 47 forecast areas (by Euclidean distance on lat/lon):

| Area | Nearest Rainfall Station | Distance (approx km) |
|------|--------------------------|----------------------|
| Ang Mo Kio | S109 (Ang Mo Kio Ave 5) / S216 (Ang Mo Kio Ave 10) | < 2 km |
| Bedok | S107 (East Coast Parkway) / S84 (Simei Avenue) | ~3 km |
| Bishan | S217 (Bishan Street 13) | < 1 km |
| Boon Lay | S33 (Jurong Pier Road) | ~1.5 km |
| Bukit Batok | S218 (Bukit Batok Street 34) | ~1.5 km |
| Bukit Merah | S222 (Henderson Road) / S226 (Malan Road) | ~1.5 km |
| Bukit Panjang | S64 (Bukit Panjang Road) | ~2.5 km |
| Bukit Timah | S90 (Bukit Timah Road) / S213 (Coronation Walk) | < 1 km |
| Central Water Catchment | S69 (Upper Peirce Reservoir Park) | ~1.2 km |
| Changi | S208 (Changi East Close) / S24 (Upper Changi Rd N) | ~5 km |
| Choa Chu Kang | S229 (Jurong West St 42) | ~2 km |
| City | S119 (Nicoll Highway) / S111 (Scotts Road) | ~2.5 km |
| Clementi | S50 (Clementi Road) / S201 (Clementi Park) | ~2 km |
| Geylang | S215 (Geylang East Central) | ~1.5 km |
| Hougang | S221 (Hougang Avenue 1) | < 1 km |
| Jalan Bahar | S44 (Nanyang Avenue) | ~1.5 km |
| Jurong East | S35 (Old Toh Tuck Road) | ~2 km |
| Jurong Island | S117 (Banyan Road) | ~2 km |
| Jurong West | S228 (Jurong West St 73) / S229 (Jurong West St 42) | ~1.5 km |
| Kallang | S119 (Nicoll Highway) / S123 (Towner Road) | ~1.5 km |
| Lim Chu Kang | S112 (Lim Chu Kang Road) | ~2.2 km |
| Mandai | S40 (Mandai Lake Road) | ~3 km |
| Marine Parade | S113 (Marine Parade Road) | ~2.3 km |
| Novena | S07 (Lornie Road) / S88 (Toa Payoh North) | ~2 km |
| Pasir Ris | S94 (Pasir Ris Street 51) | < 1 km |
| Paya Lebar | S06 (Paya Lebar Airport) / S221 (Hougang Ave 1) | < 1 km |
| Pioneer | S44 (Nanyang Avenue) / S33 (Jurong Pier Road) | ~3.5 km |
| Pulau Tekong | S24 (Upper Changi Road North) | ~8 km |
| Pulau Ubin | S106 (Pulau Ubin) | ~1.5 km |
| Punggol | S81 (Punggol Central) | < 1 km |
| Queenstown | S223 (Margaret Drive) / S71 (Kent Ridge Road) | ~1.5 km |
| Seletar | S900 (Seletar Aerospace View) | ~1.2 km |
| Sembawang | S104 (Woodlands Ave 9) / S227 (Woodlands Dr 62) | ~3.5 km |
| Sengkang | S220 (Compassvale Lane) | < 1 km |
| Sentosa | S60 (Sentosa) | < 1 km |
| Serangoon | S219 (Yio Chu Kang Road) / S221 (Hougang Ave 1) | ~2.5 km |
| Southern Islands | S102 (Semakau Island Landfill) | ~8 km |
| Sungei Kadut | S211 (Kranji Road) | ~2 km |
| Tampines | S84 (Simei Avenue) | ~1 km |
| Tanglin | S120 (Holland Road) / S77 (Alexandra Road) | ~1.5 km |
| Tengah | S229 (Jurong West St 42) / S218 (Bukit Batok St 34) | ~2.5 km |
| Toa Payoh | S88 (Toa Payoh North) | ~1.2 km |
| Tuas | S115 (Tuas South Avenue 3) | ~1.8 km |
| Western Islands | S102 (Semakau Island Landfill) | ~2.5 km |
| Western Water Catchment | S112 (Lim Chu Kang Road) / S66 (Kranji Way) | ~4 km |
| Woodlands | S104 (Woodlands Ave 9) / S210 (Woodlands Centre) | ~1.5 km |
| Yishun | S209 (Yishun Ring Road) | < 1 km |

### Region-to-Area Mapping (for PM2.5/PSI)

PM2.5 and PSI report by the 5 regions. Here is how they map to groups of areas:

**West Region** (lon ~103.70): Boon Lay, Bukit Batok, Bukit Panjang, Choa Chu Kang, Clementi, Jalan Bahar, Jurong East, Jurong West, Pioneer, Tengah, Tuas

**East Region** (lon ~103.94): Bedok, Changi, Geylang, Hougang, Pasir Ris, Paya Lebar, Pulau Tekong, Pulau Ubin, Tampines

**Central Region** (lon ~103.82): Ang Mo Kio, Bishan, Bukit Timah, Central Water Catchment, Kallang, Novena, Serangoon, Tanglin, Toa Payoh

**South Region** (lat ~1.30): Bukit Merah, City, Jurong Island, Marine Parade, Queenstown, Sentosa, Southern Islands, Western Islands

**North Region** (lat ~1.42): Lim Chu Kang, Mandai, Punggol, Seletar, Sembawang, Sengkang, Sungei Kadut, Western Water Catchment, Woodlands, Yishun

---

## API Summary Table

| # | Endpoint | Frequency | Geo Dimension | Key Fields |
|---|----------|-----------|---------------|------------|
| 1 | `/2-hour-weather-forecast` | 30 min | 47 areas | forecast (text) |
| 2 | `/24-hour-weather-forecast` | ~6h | 5 regions + national | forecast, temp, humidity, wind |
| 3 | `/4-day-weather-forecast` | ~12h | national | forecast, temp, humidity, wind |
| 4 | `/rainfall` | 5 min | 62 stations | value (mm, 5-min total) |
| 5 | `/air-temperature` | 1 min | 15 stations | value (deg C) |
| 6 | `/relative-humidity` | 1 min | 15 stations | value (percentage) |
| 7 | `/wind-direction` | 1 min | 15 stations | value (degrees) |
| 8 | `/wind-speed` | 1 min | 15 stations | value (knots) |
| 9 | `/pm25` | 1 hour | 5 regions | pm25_one_hourly (ug/m3) |
| 10 | `/psi` | 1 hour | 5 regions | 12 readings incl. psi_twenty_four_hourly |
| 11 | `/uv-index` | 1 hour | national | value (0-15 index) |
