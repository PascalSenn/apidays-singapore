# Option 1: Region-Centric Weather + Environment + Transport Federation

## Theme
"Plan my outdoor day in eastern Singapore" — an agent composes weather, air quality, and traffic data through a shared Region entity.

## Subgraphs (3)

### Weather Subgraph
- **APIs**: 2-hour forecast, 24-hour forecast, 4-day forecast, rainfall
- **Owns**: `Region`, `Area`, `RainfallStation`

### Environment Subgraph
- **APIs**: PM2.5, PSI, UV Index, air temperature, relative humidity
- **Extends**: `Region` with air quality and environmental readings

### Transport Subgraph
- **APIs**: Traffic cameras, taxi availability, carpark availability
- **Extends**: `Region` with traffic cameras, taxi counts, carpark availability

## Federation Entity

**`Region`** (north, south, east, west, central) — used directly by 24-hour forecast, PM2.5, PSI. All other APIs have lat/lng that maps to a region.

```graphql
type Region @key(fields: "name") {
  name: RegionName!
  label: Coordinate!
}

enum RegionName { NORTH SOUTH EAST WEST CENTRAL }
```

**`Area`** (47 named areas) — secondary entity from 2-hour forecast, enriched with nearby cameras/carparks via geo-proximity.

```graphql
type Area @key(fields: "name") {
  name: String!
  location: Coordinate!
  region: Region!
  forecast: String!
  nearbyTrafficCameras: [TrafficCamera!]!
  nearbyCarparks: [Carpark!]!
}
```

## The Money Query

```graphql
query AgentQuery {
  region(name: EAST) {
    forecast24Hour {
      forecast
      temperature { low high }
    }
    pm25
    psi { twentyFourHourly }
    trafficCameras {
      imageUrl
      location { latitude longitude }
    }
    availableTaxiCount
    nearestRainfallStations {
      stationName
      reading
    }
  }
}
```

## Why It Works

| Criterion | Score |
|-----------|-------|
| No auth required | All endpoints are open |
| Real-time data | Updates every 20s to 30min |
| Shared geography | 5 regions + 47 areas = natural federation entities |
| REST overhead visible | 62 rainfall stations, 90 cameras, 1,989 carparks returned in full every time |
| Talk alignment | Singapore government APIs = "3,000+ APIs across 75+ agencies" anchor |
| Agent story | "Plan my outdoor day" is relatable and composable |

## Token Waste Story

- Carpark availability endpoint: returns all 1,989 carparks (~200KB). Agent needs ~10 in one area.
- Rainfall endpoint: returns 62 stations when you need 3.
- Traffic images: returns 90 cameras when you need 5.

## Available APIs (confirmed, no auth)

| Endpoint | Update Freq | Geographic Dimension |
|----------|-------------|---------------------|
| `/v1/environment/2-hour-weather-forecast` | 30 min | 47 named areas |
| `/v1/environment/24-hour-weather-forecast` | daily | 5 regions |
| `/v1/environment/4-day-weather-forecast` | daily | national |
| `/v1/environment/air-temperature` | 1 min | 2 stations |
| `/v1/environment/rainfall` | 5 min | 62 stations |
| `/v1/environment/relative-humidity` | 1 min | 2 stations |
| `/v1/environment/wind-direction` | 1 min | 1 station |
| `/v1/environment/wind-speed` | 1 min | 1 station |
| `/v1/environment/pm25` | 1 hour | 5 regions |
| `/v1/environment/psi` | 1 hour | 5 regions |
| `/v1/environment/uv-index` | 1 hour | national |
| `/v1/transport/carpark-availability` | 1 min | 1,989 carparks |
| `/v1/transport/taxi-availability` | 30 sec | ~1,500 taxi coordinates |
| `/v1/transport/traffic-images` | 20 sec | 90 cameras |
