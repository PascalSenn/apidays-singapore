# Implementation Plan: Singapore GraphQL Federation Demo

> 10 subgraphs wrapping data.gov.sg REST APIs, composed via Hot Chocolate Fusion, orchestrated by .NET Aspire.

---

## 1. Solution Architecture

```
apidays-singapore/
├── src/
│   ├── AppHost/                          # .NET Aspire orchestrator
│   │   ├── AppHost.csproj
│   │   └── Program.cs
│   │
│   ├── Gateway/                          # Fusion gateway
│   │   ├── Gateway.csproj
│   │   ├── Program.cs
│   │   ├── Properties/
│   │   │   └── Env.cs
│   │   └── schema-settings.json
│   │
│   ├── Defaults/
│   │   ├── ServiceDefaults/              # Health checks, OTel, resilience
│   │   │   ├── ServiceDefaults.csproj
│   │   │   └── Extensions.cs
│   │   └── SourceSchemaDefaults/         # Shared GraphQL subgraph config
│   │       ├── SourceSchemaDefaults.csproj
│   │       └── Extensions.cs
│   │
│   └── Subgraphs/
│       ├── Weather/                      # OWNS Area + Region
│       │   ├── Weather.csproj
│       │   ├── Program.cs
│       │   ├── Properties/
│       │   │   ├── Env.cs
│       │   │   └── ModuleInfo.cs
│       │   ├── Types/
│       │   │   ├── Area.cs
│       │   │   ├── AreaQueries.cs
│       │   │   ├── Region.cs
│       │   │   ├── RegionQueries.cs
│       │   │   ├── WeatherForecast.cs
│       │   │   ├── RegionForecast.cs
│       │   │   ├── DayForecast.cs
│       │   │   ├── WeatherStation.cs
│       │   │   └── WeatherQueries.cs
│       │   ├── Services/
│       │   │   └── WeatherApiClient.cs
│       │   └── schema-settings.json
│       │
│       ├── AirQuality/                   # EXTENDS Region
│       │   ├── AirQuality.csproj
│       │   ├── Program.cs
│       │   ├── Properties/
│       │   │   ├── Env.cs
│       │   │   └── ModuleInfo.cs
│       │   ├── Types/
│       │   │   ├── Region.cs
│       │   │   ├── RegionQueries.cs
│       │   │   ├── AirQualityReading.cs
│       │   │   ├── PsiReading.cs
│       │   │   ├── UvIndex.cs
│       │   │   └── AirQualityQueries.cs
│       │   ├── Services/
│       │   │   └── AirQualityApiClient.cs
│       │   └── schema-settings.json
│       │
│       ├── Traffic/                      # EXTENDS Area
│       │   ├── Traffic.csproj
│       │   ├── Program.cs
│       │   ├── Properties/
│       │   │   ├── Env.cs
│       │   │   └── ModuleInfo.cs
│       │   ├── Types/
│       │   │   ├── Area.cs
│       │   │   ├── AreaQueries.cs
│       │   │   ├── TrafficCamera.cs
│       │   │   ├── MrtStation.cs
│       │   │   └── TrafficQueries.cs
│       │   ├── Services/
│       │   │   ├── TrafficApiClient.cs
│       │   │   └── TaxiApiClient.cs
│       │   ├── Data/
│       │   │   ├── CameraAreaMapping.cs  # Precomputed camera→area
│       │   │   └── MrtStationData.cs     # Precomputed station→area
│       │   └── schema-settings.json
│       │
│       ├── Parking/                      # EXTENDS Area
│       │   ├── Parking.csproj
│       │   ├── Program.cs
│       │   ├── Properties/
│       │   │   ├── Env.cs
│       │   │   └── ModuleInfo.cs
│       │   ├── Types/
│       │   │   ├── Area.cs
│       │   │   ├── AreaQueries.cs
│       │   │   ├── Carpark.cs
│       │   │   └── ParkingQueries.cs
│       │   ├── Services/
│       │   │   └── ParkingApiClient.cs
│       │   ├── Data/
│       │   │   ├── CarparkAreaMapping.cs # Precomputed carpark→area
│       │   │   └── Svy21.cs             # SVY21→WGS84 conversion
│       │   └── schema-settings.json
│       │
│       ├── Dengue/                       # EXTENDS Area
│       │   ├── Dengue.csproj
│       │   ├── Program.cs
│       │   ├── Properties/
│       │   │   ├── Env.cs
│       │   │   └── ModuleInfo.cs
│       │   ├── Types/
│       │   │   ├── Area.cs
│       │   │   ├── AreaQueries.cs
│       │   │   ├── DengueCluster.cs
│       │   │   └── DengueQueries.cs
│       │   ├── Services/
│       │   │   └── DengueDataStore.cs
│       │   └── schema-settings.json
│       │
│       ├── Food/                         # EXTENDS Area
│       │   ├── Food.csproj
│       │   ├── Program.cs
│       │   ├── Properties/
│       │   │   ├── Env.cs
│       │   │   └── ModuleInfo.cs
│       │   ├── Types/
│       │   │   ├── Area.cs
│       │   │   ├── AreaQueries.cs
│       │   │   ├── HawkerCentre.cs
│       │   │   ├── Supermarket.cs
│       │   │   ├── Restaurant.cs
│       │   │   └── FoodQueries.cs
│       │   ├── Services/
│       │   │   └── FoodDataStore.cs
│       │   └── schema-settings.json
│       │
│       ├── Healthcare/                   # EXTENDS Area
│       │   ├── Healthcare.csproj
│       │   ├── Program.cs
│       │   ├── Properties/
│       │   │   ├── Env.cs
│       │   │   └── ModuleInfo.cs
│       │   ├── Types/
│       │   │   ├── Area.cs
│       │   │   ├── AreaQueries.cs
│       │   │   ├── Clinic.cs
│       │   │   └── HealthcareQueries.cs
│       │   ├── Services/
│       │   │   └── HealthcareDataStore.cs
│       │   └── schema-settings.json
│       │
│       ├── Education/                    # EXTENDS Area
│       │   ├── Education.csproj
│       │   ├── Program.cs
│       │   ├── Properties/
│       │   │   ├── Env.cs
│       │   │   └── ModuleInfo.cs
│       │   ├── Types/
│       │   │   ├── Area.cs
│       │   │   ├── AreaQueries.cs
│       │   │   ├── School.cs
│       │   │   └── EducationQueries.cs
│       │   ├── Services/
│       │   │   └── EducationDataStore.cs
│       │   └── schema-settings.json
│       │
│       ├── Housing/                      # EXTENDS Area
│       │   ├── Housing.csproj
│       │   ├── Program.cs
│       │   ├── Properties/
│       │   │   ├── Env.cs
│       │   │   └── ModuleInfo.cs
│       │   ├── Types/
│       │   │   ├── Area.cs
│       │   │   ├── AreaQueries.cs
│       │   │   ├── ResaleTransaction.cs
│       │   │   ├── ResaleSummary.cs
│       │   │   └── HousingQueries.cs
│       │   ├── Services/
│       │   │   └── HousingDataStore.cs
│       │   └── schema-settings.json
│       │
│       └── Demographics/                 # EXTENDS Area
│           ├── Demographics.csproj
│           ├── Program.cs
│           ├── Properties/
│           │   ├── Env.cs
│           │   └── ModuleInfo.cs
│           ├── Types/
│           │   ├── Area.cs
│           │   ├── AreaQueries.cs
│           │   ├── Population.cs
│           │   └── DemographicsQueries.cs
│           ├── Services/
│           │   └── DemographicsDataStore.cs
│           └── schema-settings.json
│
├── Directory.Build.props                 # TargetFramework: net9.0
├── Directory.Packages.props              # Central package versions
├── global.json                           # SDK: 9.0.x
├── .config/dotnet-tools.json             # nitro CLI
├── Singapore.slnx                        # Solution file
├── .devcontainer/                        # Codespaces config (exists)
└── .work/                                # Research & planning (not shipped)
```

### Dependency Graph

```
                    ┌─────────────────┐
                    │     AppHost     │
                    │  (Aspire Host)  │
                    └────────┬────────┘
                             │ References all projects
          ┌──────────────────┼──────────────────────┐
          │                  │                      │
          ▼                  ▼                      ▼
    ┌──────────┐    ┌────────────────┐    ┌──────────────────┐
    │ Gateway  │    │  10 Subgraphs  │    │     Defaults     │
    │          │    │                │    │  ┌────────────┐  │
    │ Fusion   │    │ Weather        │    │  │ Service    │  │
    │ Gateway  │    │ AirQuality     │    │  │ Defaults   │  │
    │          │    │ Traffic        │    │  └────────────┘  │
    └────┬─────┘    │ Parking        │    │  ┌────────────┐  │
         │          │ Dengue         │    │  │ Source     │  │
         │          │ Food           │    │  │ Schema     │  │
         │          │ Healthcare     │    │  │ Defaults   │  │
         │          │ Education      │    │  └────────────┘  │
         │          │ Housing        │    └──────────────────┘
         │          │ Demographics   │            ▲
         │          └────────┬───────┘            │
         │                   │                    │
         └───────────────────┴────────────────────┘
                     All reference Defaults
```

**Key**: Gateway does NOT reference subgraph projects directly. Aspire handles composition. Each subgraph references both ServiceDefaults and SourceSchemaDefaults.

---

## 2. GraphQL Schema Per Subgraph

### 2.1 Weather (OWNS Area + Region)

```graphql
# --- Entity: Area (owner) ---
type Area {
  name: String!                    # Key — "Ang Mo Kio", "Bedok", etc.
  latitude: Float!
  longitude: Float!
  region: Region!                  # Navigation to parent region
  forecast: String                 # 2-hour text forecast ("Partly Cloudy", etc.)
  nearestStation: WeatherStation   # Nearest weather station readings
}

# --- Entity: Region (owner) ---
enum RegionName {
  NORTH
  SOUTH
  EAST
  WEST
  CENTRAL
}

type Region {
  name: RegionName!                # Key
  latitude: Float!
  longitude: Float!
  areas: [Area!]!                  # Child areas in this region
  forecast: RegionForecast         # 24-hour forecast
}

# --- Supporting types ---
type RegionForecast {
  forecast: String!                # "Thundery Showers"
  temperatureLow: Int!
  temperatureHigh: Int!
  humidityLow: Int!
  humidityHigh: Int!
  windSpeed: String!
  windDirection: String!
}

type DayForecast {
  date: Date!
  forecast: String!
  temperatureLow: Int!
  temperatureHigh: Int!
  humidityLow: Int!
  humidityHigh: Int!
  windSpeed: String!
  windDirection: String!
}

type WeatherStation {
  id: String!
  name: String!
  latitude: Float!
  longitude: Float!
  temperature: Float               # °C (from air-temperature API)
  humidity: Float                  # % (from relative-humidity API)
  rainfall: Float                  # mm (from rainfall API)
  windDirection: Int               # degrees
  windSpeed: Float                 # knots
}

# --- Queries ---
type Query {
  areas: [Area!]!                         # All 47 areas
  areaByName(name: String!): Area         # [Lookup] — entity resolver
  regions: [Region!]!                     # All 5 regions
  regionByName(name: RegionName!): Region # [Lookup] — entity resolver
  fourDayForecast: [DayForecast!]!        # National 4-day outlook
}
```

### 2.2 AirQuality (EXTENDS Region)

```graphql
# --- Entity extension ---
extend type Region {
  airQuality: AirQualityReading    # PM2.5 + PSI composite
  uvIndex: UvIndex                 # National UV (same for all regions)
}

# --- Types ---
type AirQualityReading {
  pm25: Int!                       # PM2.5 one-hourly
  psiTwentyFourHourly: Int!        # 24-hour PSI

  # Sub-indices (from PSI API)
  o3SubIndex: Int!
  pm10SubIndex: Int!
  coSubIndex: Int!
  so2SubIndex: Int!
  no2SubIndex: Int!
  pm25SubIndex: Int!

  # DERIVED FIELDS — the talk's key differentiator
  hazardLevel: HazardLevel!        # Computed from PSI
  dominantPollutant: String!       # Which pollutant has highest sub-index
  outdoorActivitySafe: Boolean!    # PSI < 100 AND UV < 8
}

enum HazardLevel {
  GOOD                             # PSI 0-50
  MODERATE                         # PSI 51-100
  UNHEALTHY                        # PSI 101-200
  VERY_UNHEALTHY                   # PSI 201-300
  HAZARDOUS                        # PSI 300+
}

type UvIndex {
  value: Int!                      # 0-15 scale
  descriptor: String!              # "Low", "Moderate", "High", "Very High", "Extreme"
  timestamp: DateTime!
}

# --- Queries ---
type Query {
  # regionByName(name: RegionName!): Region  # [Lookup, Internal]
  uvIndex: UvIndex                 # National UV index (not per-region)
}
```

### 2.3 Traffic (EXTENDS Area)

```graphql
# --- Entity extension ---
extend type Area {
  trafficCameras: [TrafficCamera!]!   # Cameras in/near this area
  availableTaxis: Int!                # Count of taxis near area centroid
  mrtStations: [MrtStation!]!        # MRT stations in this area
}

# --- Types ---
type TrafficCamera {
  cameraId: String!
  latitude: Float!
  longitude: Float!
  imageUrl: String!                # Live JPEG URL
  timestamp: DateTime!
}

type MrtStation {
  name: String!
  latitude: Float!
  longitude: Float!
  exitCount: Int!                  # Number of exits
}

# --- Queries ---
type Query {
  # areaByName(name: String!): Area  # [Lookup, Internal]
  trafficCameras: [TrafficCamera!]!  # All cameras across Singapore
  totalAvailableTaxis: Int!          # Island-wide taxi count
}
```

### 2.4 Parking (EXTENDS Area)

```graphql
# --- Entity extension ---
extend type Area {
  carparks: [Carpark!]!            # Carparks in this area
  carparkSummary: CarparkSummary!  # Aggregated availability
}

# --- Types ---
type Carpark {
  carparkNumber: String!
  address: String!
  latitude: Float!
  longitude: Float!
  totalLots: Int!
  availableLots: Int!
  lotType: String!                 # C=car, Y=motorcycle, H=heavy
  carparkType: String!             # "MULTI-STOREY CAR PARK", etc.
}

type CarparkSummary {
  totalCarparks: Int!
  totalLots: Int!
  totalAvailable: Int!
  occupancyPercent: Float!         # Derived: (total-available)/total * 100
}

# --- Queries ---
type Query {
  # areaByName(name: String!): Area  # [Lookup, Internal]
}
```

### 2.5 Dengue (EXTENDS Area)

```graphql
# --- Entity extension ---
extend type Area {
  activeDengueClusters: [DengueCluster!]!
  dengueRiskLevel: DengueRiskLevel!  # Derived from cluster proximity
}

# --- Types ---
type DengueCluster {
  locality: String!
  caseCount: Int!
  breedingSitesHomes: Int!
  breedingSitesPublicPlaces: Int!
  breedingSitesConstruction: Int!
}

enum DengueRiskLevel {
  NONE                             # No active clusters in area
  LOW                              # Cluster nearby but < 10 cases
  MODERATE                         # 10-50 cases
  HIGH                             # > 50 cases
}

# --- Queries ---
type Query {
  # areaByName(name: String!): Area   # [Lookup, Internal]
  allDengueClusters: [DengueCluster!]! # All active clusters island-wide
}
```

### 2.6 Food (EXTENDS Area)

```graphql
# --- Entity extension ---
extend type Area {
  hawkerCentres: [HawkerCentre!]!
  supermarkets: [Supermarket!]!
  restaurants(gradeFilter: RestaurantGrade): [Restaurant!]!
}

# --- Types ---
type HawkerCentre {
  name: String!
  latitude: Float!
  longitude: Float!
  status: String!                  # "Existing", "Under Construction"
  cookedFoodStalls: Int!
  photoUrl: String
}

type Supermarket {
  name: String!
  latitude: Float!
  longitude: Float!
  address: String!
}

type Restaurant {
  name: String!
  latitude: Float!
  longitude: Float!
  grade: RestaurantGrade
  demeritPoints: Int
}

enum RestaurantGrade {
  A
  B
  C
}

# --- Queries ---
type Query {
  # areaByName(name: String!): Area  # [Lookup, Internal]
  allHawkerCentres: [HawkerCentre!]!
}
```

### 2.7 Healthcare (EXTENDS Area)

```graphql
# --- Entity extension ---
extend type Area {
  clinics: [Clinic!]!
  clinicCount: Int!                # Convenience derived field
}

# --- Types ---
type Clinic {
  name: String!
  latitude: Float!
  longitude: Float!
  telephone: String
  licenceType: String!             # "Medical Clinic", "Medical/Dental"
  programmes: [String!]!           # "CDMP", "CHAS", "ISP"
}

# --- Queries ---
type Query {
  # areaByName(name: String!): Area  # [Lookup, Internal]
  allClinics: [Clinic!]!
}
```

### 2.8 Education (EXTENDS Area)

```graphql
# --- Entity extension ---
extend type Area {
  schools: [School!]!
  schoolCount: Int!
}

# --- Types ---
type School {
  name: String!
  address: String!
  postalCode: String!
  level: SchoolLevel!
  zone: String!                    # NORTH, SOUTH, EAST, WEST
  specialProgrammes: [String!]!   # "SAP", "Autonomous", "Gifted", "IP"
  website: String
}

enum SchoolLevel {
  PRIMARY
  SECONDARY
  JUNIOR_COLLEGE
  MIXED_LEVELS
}

# --- Queries ---
type Query {
  # areaByName(name: String!): Area  # [Lookup, Internal]
  allSchools: [School!]!
}
```

### 2.9 Housing (EXTENDS Area)

```graphql
# --- Entity extension ---
extend type Area {
  resaleSummary: ResaleSummary          # Aggregated price stats
  recentTransactions(limit: Int = 10): [ResaleTransaction!]!
}

# --- Types ---
type ResaleSummary {
  medianPrice: Float!
  averagePrice: Float!
  transactionCount: Int!
  averagePricePerSqm: Float!
  mostCommonFlatType: String!
  priceRange: PriceRange!
}

type PriceRange {
  min: Float!
  max: Float!
}

type ResaleTransaction {
  month: String!                   # "2026-01"
  flatType: String!                # "4 ROOM", "5 ROOM"
  block: String!
  streetName: String!
  storeyRange: String!
  floorAreaSqm: Float!
  resalePrice: Float!
  remainingLease: String!
}

# --- Queries ---
type Query {
  # areaByName(name: String!): Area  # [Lookup, Internal]
}
```

### 2.10 Demographics (EXTENDS Area)

```graphql
# --- Entity extension ---
extend type Area {
  population: Population
}

# --- Types ---
type Population {
  total: Int!

  # Ethnicity breakdown
  chinese: Int!
  malay: Int!
  indian: Int!
  others: Int!

  # Gender breakdown
  male: Int!
  female: Int!

  # Derived
  densityDescription: String!      # "High density", "Medium density", "Low density"
}

# --- Queries ---
type Query {
  # areaByName(name: String!): Area  # [Lookup, Internal]
  totalPopulation: Int!
}
```

### Composed Schema (what the agent sees at the gateway)

When all 10 subgraphs compose, the `Area` type becomes:

```graphql
type Area {
  # From Weather (owner)
  name: String!
  latitude: Float!
  longitude: Float!
  region: Region!
  forecast: String
  nearestStation: WeatherStation

  # From Traffic
  trafficCameras: [TrafficCamera!]!
  availableTaxis: Int!
  mrtStations: [MrtStation!]!

  # From Parking
  carparks: [Carpark!]!
  carparkSummary: CarparkSummary!

  # From Dengue
  activeDengueClusters: [DengueCluster!]!
  dengueRiskLevel: DengueRiskLevel!

  # From Food
  hawkerCentres: [HawkerCentre!]!
  supermarkets: [Supermarket!]!
  restaurants(gradeFilter: RestaurantGrade): [Restaurant!]!

  # From Healthcare
  clinics: [Clinic!]!
  clinicCount: Int!

  # From Education
  schools: [School!]!
  schoolCount: Int!

  # From Housing
  resaleSummary: ResaleSummary
  recentTransactions(limit: Int = 10): [ResaleTransaction!]!

  # From Demographics
  population: Population
}
```

This is the "one query, one endpoint" payoff: an AI agent can ask for **any combination** of these fields in a single request.

---

## 3. Entity Resolution Flow

### Area Resolution

```
Agent query:
  { areaByName(name: "Bedok") { forecast population { total } clinics { name } } }

Gateway plan:
  1. Route areaByName(name: "Bedok") → Weather subgraph (owner)
     → Returns: { name: "Bedok", forecast: "Partly Cloudy" }

  2. Entity resolve Area(name: "Bedok") → Demographics subgraph
     → [Lookup, Internal] GetAreaByName("Bedok")
     → Returns: { population: { total: 277000 } }

  3. Entity resolve Area(name: "Bedok") → Healthcare subgraph
     → [Lookup, Internal] GetAreaByName("Bedok")
     → Returns: { clinics: [...] }

  Steps 2+3 execute in parallel.
```

### Region Resolution

```
Agent query:
  { regionByName(name: EAST) { forecast { temperatureHigh } airQuality { hazardLevel } } }

Gateway plan:
  1. Route regionByName(name: EAST) → Weather subgraph (owner)
     → Returns: { name: EAST, forecast: { temperatureHigh: 34 } }

  2. Entity resolve Region(name: EAST) → AirQuality subgraph
     → [Lookup, Internal] GetRegionByName(EAST)
     → Returns: { airQuality: { hazardLevel: GOOD } }
```

### Cross-Entity Navigation (Area → Region)

```
Agent query:
  { areaByName(name: "Bedok") { region { airQuality { pm25 } } } }

Gateway plan:
  1. Weather subgraph: resolve Area("Bedok") → includes region: { name: EAST }
  2. AirQuality subgraph: resolve Region(EAST) → returns airQuality data
```

### Implementation in Code

**Weather subgraph (owner)** — Area entity:

```csharp
// Types/Area.cs
public sealed class Area
{
    public required string Name { get; init; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public required RegionName RegionName { get; init; }
    public string? Forecast { get; init; }
}

// Types/AreaNode.cs
[ObjectType<Area>]
public static partial class AreaNode
{
    [BindMember(nameof(Area.RegionName))]
    public static Region GetRegion([Parent] Area area)
        => new(area.RegionName);
}

// Types/AreaQueries.cs
[QueryType]
public static partial class AreaQueries
{
    [Lookup]
    public static Area? GetAreaByName(
        string name,
        WeatherApiClient client)
        => client.GetArea(name);

    public static IReadOnlyList<Area> GetAreas(WeatherApiClient client)
        => client.GetAllAreas();
}
```

**Traffic subgraph (extends Area)** — reference entity:

```csharp
// Types/Area.cs
public sealed record Area(string Name)
{
    public IReadOnlyList<TrafficCamera> GetTrafficCameras(TrafficApiClient client)
        => client.GetCamerasForArea(Name);

    public int GetAvailableTaxis(TaxiApiClient client)
        => client.GetTaxiCountForArea(Name);

    public IReadOnlyList<MrtStation> GetMrtStations(TrafficApiClient client)
        => client.GetStationsForArea(Name);
}

// Types/AreaQueries.cs
[QueryType]
public static partial class AreaQueries
{
    [Lookup, Internal]
    public static Area? GetAreaByName(string name) => new(name);
}
```

---

## 4. Data Access Patterns

### 4.1 Real-Time Subgraphs (Weather, AirQuality, Traffic, Parking)

Each real-time subgraph uses a typed HTTP client service registered in DI, with `IMemoryCache` for short-TTL caching.

```csharp
// Services/WeatherApiClient.cs (representative pattern)
public sealed class WeatherApiClient
{
    private readonly HttpClient _http;
    private readonly IMemoryCache _cache;

    private const string BaseUrl = "https://api.data.gov.sg/v1/environment";

    public WeatherApiClient(HttpClient http, IMemoryCache cache)
    {
        _http = http;
        _cache = cache;
    }

    public async Task<List<AreaForecast>> GetTwoHourForecastAsync()
    {
        return await _cache.GetOrCreateAsync("2hr-forecast", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            var response = await _http.GetFromJsonAsync<TwoHourResponse>(
                $"{BaseUrl}/2-hour-weather-forecast");
            return MapToAreaForecasts(response);
        }) ?? [];
    }
}

// Registration in Program.cs
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<WeatherApiClient>(client =>
{
    client.BaseAddress = new Uri("https://api.data.gov.sg");
    client.DefaultRequestHeaders.Accept.Add(
        new MediaTypeWithQualityHeaderValue("application/json"));
});
```

**Cache TTLs:**

| Subgraph | Endpoint | TTL |
|----------|----------|-----|
| Weather | 2-hour forecast | 5 min |
| Weather | 24-hour forecast | 30 min |
| Weather | 4-day forecast | 2 hours |
| Weather | Station readings | 2 min |
| AirQuality | PM2.5, PSI | 15 min |
| AirQuality | UV Index | 15 min |
| Traffic | Camera images | 1 min |
| Traffic | Taxi availability | 30 sec |
| Parking | Carpark availability | 2 min |

### 4.2 Semi-Static Subgraphs (Dengue, Food, Healthcare, Education, Housing, Demographics)

Each semi-static subgraph follows the **poll-download + in-memory store** pattern:

```csharp
// Services/FoodDataStore.cs (representative pattern)
public sealed class FoodDataStore : BackgroundService
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<FoodDataStore> _logger;

    // Thread-safe in-memory data — read by resolvers
    private volatile IReadOnlyList<HawkerCentre> _hawkerCentres = [];
    private volatile IReadOnlyList<Supermarket> _supermarkets = [];
    private volatile IReadOnlyList<Restaurant> _restaurants = [];

    // Area → items lookup (precomputed from nearest-centroid)
    private volatile IReadOnlyDictionary<string, List<HawkerCentre>> _hawkersByArea =
        new Dictionary<string, List<HawkerCentre>>();
    // ... same for supermarkets, restaurants

    public IReadOnlyList<HawkerCentre> GetHawkerCentresForArea(string areaName)
        => _hawkersByArea.TryGetValue(areaName, out var list) ? list : [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RefreshDataAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to refresh food data");
            }
            await Task.Delay(TimeSpan.FromHours(6), stoppingToken);
        }
    }

    private async Task RefreshDataAsync(CancellationToken ct)
    {
        using var client = _httpFactory.CreateClient();

        // Step 1: Get pre-signed URL
        var poll = await client.GetFromJsonAsync<PollResponse>(
            "https://api-open.data.gov.sg/v1/public/api/datasets/{id}/poll-download", ct);

        // Step 2: Download actual data
        var data = await client.GetFromJsonAsync<GeoJsonFeatureCollection>(
            poll!.Data.Url, ct);

        // Step 3: Parse and map to areas
        var hawkers = ParseHawkerCentres(data);
        _hawkerCentres = hawkers;
        _hawkersByArea = MapToAreas(hawkers);
    }
}
```

**Refresh intervals:**

| Subgraph | Refresh | Notes |
|----------|---------|-------|
| Dengue | 1 hour | Clusters change frequently during outbreaks |
| Food | 6 hours | Hawker/restaurant data changes rarely |
| Healthcare | 24 hours | Clinic data is essentially static |
| Education | 24 hours | School data changes annually |
| Housing | 6 hours | Resale transactions update monthly |
| Demographics | Never (startup only) | Census 2020 data, static |

### 4.3 Poll-Download Response Format

```json
{
  "code": 0,
  "errMsg": "",
  "data": {
    "url": "https://s3-ap-southeast-1.amazonaws.com/..."
  }
}
```

### 4.4 Geographic Mapping: Nearest-Centroid

All 47 area centroids are hardcoded (from the research document). For each entity with lat/lng, find the nearest area by Haversine distance.

```csharp
// Shared utility (in SourceSchemaDefaults or duplicated per subgraph)
public static class GeoMapping
{
    private static readonly IReadOnlyList<(string Name, double Lat, double Lng)> AreaCentroids = [
        ("Ang Mo Kio", 1.3750, 103.8500),
        ("Bedok", 1.3210, 103.9240),
        // ... all 47
    ];

    public static string FindNearestArea(double lat, double lng)
    {
        string nearest = AreaCentroids[0].Name;
        double minDist = double.MaxValue;

        foreach (var (name, aLat, aLng) in AreaCentroids)
        {
            var dist = Haversine(lat, lng, aLat, aLng);
            if (dist < minDist)
            {
                minDist = dist;
                nearest = name;
            }
        }
        return nearest;
    }

    private static double Haversine(double lat1, double lng1, double lat2, double lng2)
    {
        const double R = 6371e3; // metres
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLng = (lng2 - lng1) * Math.PI / 180;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) *
                Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}
```

For semi-static subgraphs, this mapping is computed once at data load time and stored in a `Dictionary<string, List<T>>`. For traffic cameras and MRT stations, the mapping is precomputed and hardcoded in `Data/` classes (cameras don't move).

For **taxis** (the only runtime case): count taxis within 2km radius of the area centroid using Haversine on each request. The taxi API returns ~1,500 points — iterating all of them is fast enough.

---

## 5. Shared Projects

### 5.1 Directory.Build.props

```xml
<Project>
    <PropertyGroup>
        <Nullable>enable</Nullable>
        <LangVersion>preview</LangVersion>
        <IsPackable>false</IsPackable>
        <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
        <TargetFramework>net9.0</TargetFramework>
        <ImplicitUsings>enable</ImplicitUsings>
        <NoWarn>$(NoWarn);AD0001</NoWarn>
    </PropertyGroup>
</Project>
```

### 5.2 Directory.Packages.props

```xml
<Project>
    <PropertyGroup>
        <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
    </PropertyGroup>
    <ItemGroup>
        <!-- Hot Chocolate 16.0.0 preview -->
        <PackageVersion Include="HotChocolate.AspNetCore" Version="16.0.0-p.11.36" />
        <PackageVersion Include="HotChocolate.AspNetCore.CommandLine" Version="16.0.0-p.11.36" />
        <PackageVersion Include="HotChocolate.Types.Analyzers" Version="16.0.0-p.11.36" />
        <PackageVersion Include="HotChocolate.Fusion.AspNetCore" Version="16.0.0-p.11.36" />
        <PackageVersion Include="HotChocolate.Fusion.Aspire" Version="16.0.0-p.11.36" />
        <PackageVersion Include="HotChocolate.Diagnostics" Version="16.0.0-p.11.36" />

        <!-- Aspire -->
        <PackageVersion Include="Aspire.Hosting.AppHost" Version="9.2.0" />

        <!-- Nitro CLI -->
        <PackageVersion Include="ChilliCream.Nitro" Version="16.0.0-p.11.36" />

        <!-- Standard -->
        <PackageVersion Include="Microsoft.Extensions.Caching.Memory" Version="9.0.0" />
        <PackageVersion Include="Microsoft.Extensions.Http" Version="9.0.0" />
    </ItemGroup>
</Project>
```

**Note on versions**: The fusion-demo repo uses `16.0.0-rc.1.23` on .NET 10. We target .NET 9 so we use the latest preview available for .NET 9 — `16.0.0-p.11.36` as documented in the research. If the actual latest differs at build time, adjust. The Aspire SDK should use `9.2.0` (latest stable for .NET 9 Aspire).

### 5.3 global.json

```json
{
    "sdk": {
        "version": "9.0.200",
        "rollForward": "latestFeature"
    }
}
```

### 5.4 .config/dotnet-tools.json

```json
{
    "version": 1,
    "isRoot": true,
    "tools": {
        "chillicream.nitro.commandline": {
            "version": "16.0.0-p.11.36",
            "commands": ["nitro"]
        }
    }
}
```

### 5.5 ServiceDefaults

```csharp
// Extensions.cs
public static class Extensions
{
    public static WebApplicationBuilder AddServiceDefaults(
        this WebApplicationBuilder builder, string serviceName)
    {
        builder.Services.AddHealthChecks();
        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddStandardResilienceHandler();
            http.AddServiceDiscovery();
        });

        return builder;
    }

    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        app.MapHealthChecks("/health");
        app.MapHealthChecks("/alive", new() { Predicate = _ => false });
        return app;
    }
}
```

### 5.6 SourceSchemaDefaults

```csharp
// Extensions.cs
public static class Extensions
{
    public static IRequestExecutorBuilder AddDefaultSettings(
        this IRequestExecutorBuilder builder)
    {
        builder.AddInstrumentation();
        builder.ModifyCostOptions(x => x.EnforceCostLimits = false);
        builder.ExportSchemaOnStartup();
        return builder;
    }
}
```

**No auth, no mutation conventions, no EF, no Relay node interface** — keeping it minimal for a demo that's pure read-only API proxy.

---

## 6. Subgraph Program.cs Template

Every subgraph follows this pattern (no databases, no auth):

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("weather-api");

builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<WeatherApiClient>();

builder
    .AddGraphQL("weather-api")        // Named schema = Aspire resource name
    .AddDefaultSettings()              // From SourceSchemaDefaults
    .AddWeatherTypes();                // Source-generated from [assembly: Module("WeatherTypes")]

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGraphQL();
app.RunWithGraphQLCommands(args);
```

### Subgraph .csproj Template

```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
    <ItemGroup>
        <PackageReference Include="HotChocolate.AspNetCore" />
        <PackageReference Include="HotChocolate.AspNetCore.CommandLine" />
        <PackageReference Include="HotChocolate.Types.Analyzers" />
    </ItemGroup>
    <ItemGroup>
        <ProjectReference Include="..\..\Defaults\ServiceDefaults\ServiceDefaults.csproj" />
        <ProjectReference Include="..\..\Defaults\SourceSchemaDefaults\SourceSchemaDefaults.csproj" />
    </ItemGroup>
</Project>
```

### schema-settings.json Template

```json
{
    "name": "weather-api",
    "transports": {
        "http": {
            "clientName": "fusion",
            "url": "{{API_URL}}"
        }
    },
    "environments": {
        "aspire": {
            "API_URL": "http://localhost:5110/graphql"
        }
    }
}
```

Each subgraph gets a unique port (5110-5119).

---

## 7. AppHost (Aspire Orchestrator)

```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.AddGraphQLOrchestrator();

// --- Subgraphs ---
var weatherApi = builder.AddProject<Projects.Weather>("weather-api")
    .WithGraphQLSchemaEndpoint();

var airQualityApi = builder.AddProject<Projects.AirQuality>("airquality-api")
    .WithGraphQLSchemaEndpoint();

var trafficApi = builder.AddProject<Projects.Traffic>("traffic-api")
    .WithGraphQLSchemaEndpoint();

var parkingApi = builder.AddProject<Projects.Parking>("parking-api")
    .WithGraphQLSchemaEndpoint();

var dengueApi = builder.AddProject<Projects.Dengue>("dengue-api")
    .WithGraphQLSchemaEndpoint();

var foodApi = builder.AddProject<Projects.Food>("food-api")
    .WithGraphQLSchemaEndpoint();

var healthcareApi = builder.AddProject<Projects.Healthcare>("healthcare-api")
    .WithGraphQLSchemaEndpoint();

var educationApi = builder.AddProject<Projects.Education>("education-api")
    .WithGraphQLSchemaEndpoint();

var housingApi = builder.AddProject<Projects.Housing>("housing-api")
    .WithGraphQLSchemaEndpoint();

var demographicsApi = builder.AddProject<Projects.Demographics>("demographics-api")
    .WithGraphQLSchemaEndpoint();

// --- Gateway ---
builder.AddProject<Projects.Gateway>("gateway-api")
    .WithGraphQLSchemaComposition(
        settings: new GraphQLCompositionSettings
        {
            EnvironmentName = "aspire"
        })
    .WithReference(weatherApi)
    .WithReference(airQualityApi)
    .WithReference(trafficApi)
    .WithReference(parkingApi)
    .WithReference(dengueApi)
    .WithReference(foodApi)
    .WithReference(healthcareApi)
    .WithReference(educationApi)
    .WithReference(housingApi)
    .WithReference(demographicsApi);

builder.Build().Run();
```

### Gateway Program.cs

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults("gateway-api");

builder.Services.AddHttpClient("fusion");

builder
    .AddGraphQLGateway()
    .ModifyCostOptions(o => o.EnforceCostLimits = false)
    .AddInstrumentation();

var app = builder.Build();

app.MapDefaultEndpoints();
app.MapGraphQL();
app.RunWithGraphQLCommands(args);
```

---

## 8. Derived Fields (The Talk's Key Differentiator)

These fields don't exist in any REST API — they're intelligence computed by the GraphQL layer.

### AirQuality: hazardLevel

```csharp
public HazardLevel HazardLevel => PsiTwentyFourHourly switch
{
    <= 50 => HazardLevel.GOOD,
    <= 100 => HazardLevel.MODERATE,
    <= 200 => HazardLevel.UNHEALTHY,
    <= 300 => HazardLevel.VERY_UNHEALTHY,
    _ => HazardLevel.HAZARDOUS
};
```

### AirQuality: dominantPollutant

```csharp
public string DominantPollutant
{
    get
    {
        var indices = new (string Name, int Value)[]
        {
            ("O3", O3SubIndex),
            ("PM10", Pm10SubIndex),
            ("CO", CoSubIndex),
            ("SO2", So2SubIndex),
            ("NO2", No2SubIndex),
            ("PM2.5", Pm25SubIndex),
        };
        return indices.MaxBy(x => x.Value).Name;
    }
}
```

### AirQuality: outdoorActivitySafe

```csharp
public bool OutdoorActivitySafe => PsiTwentyFourHourly < 100 && UvValue < 8;
```

This requires the UV value — either pass it in at construction time or fetch it from the UV cache.

### Dengue: dengueRiskLevel

```csharp
public DengueRiskLevel DengueRiskLevel
{
    get
    {
        if (ActiveDengueClusters.Count == 0) return DengueRiskLevel.NONE;
        var maxCases = ActiveDengueClusters.Max(c => c.CaseCount);
        return maxCases switch
        {
            < 10 => DengueRiskLevel.LOW,
            < 50 => DengueRiskLevel.MODERATE,
            _ => DengueRiskLevel.HIGH
        };
    }
}
```

### Parking: occupancyPercent

```csharp
public float OccupancyPercent => TotalLots > 0
    ? (float)(TotalLots - TotalAvailable) / TotalLots * 100
    : 0;
```

### Why These Matter for the Talk

The REST APIs return raw numbers. An agent calling the PSI endpoint gets `{ "pm25_one_hourly": { "east": 12 } }` — it then needs to know the thresholds, compute the hazard level, cross-reference UV, and decide if outdoor activity is safe. That's reasoning tokens the agent wastes on every call.

The GraphQL layer pre-computes this: `{ outdoorActivitySafe: true, hazardLevel: GOOD }`. Zero reasoning required. This is the **precision** argument made concrete — the schema doesn't just reduce structural overhead, it delivers intelligence.

---

## 9. Build & Run

### Local Development

```bash
# 1. Restore tools
dotnet tool restore

# 2. Run everything via Aspire
dotnet run --project src/AppHost

# 3. Open Aspire dashboard (shown in terminal output)
# 4. Navigate to gateway-api endpoint → /graphql for Banana Cake Pop
```

### Individual Subgraph

```bash
# Run a single subgraph for development
dotnet run --project src/Subgraphs/Weather

# Export schema (for manual composition)
dotnet run --project src/Subgraphs/Weather -- schema export
```

### Codespaces

The existing `.devcontainer/backend/devcontainer.json` already has:
- .NET SDK (8, 9, 10)
- Docker-in-Docker (needed for Aspire)
- Aspire devcontainer feature

Only change needed: ensure the `postCreateCommand` runs `dotnet tool restore`.

### Port Assignments

| Service | Port |
|---------|------|
| Gateway | 5100 |
| Weather | 5110 |
| AirQuality | 5111 |
| Traffic | 5112 |
| Parking | 5113 |
| Dengue | 5114 |
| Food | 5115 |
| Healthcare | 5116 |
| Education | 5117 |
| Housing | 5118 |
| Demographics | 5119 |

---

## 10. Implementation Phases

### Phase 1: Skeleton (Gateway + Weather + AirQuality)

**Goal**: Prove the entity model, composition, and Aspire orchestration work end-to-end.

1. Create solution file, Directory.Build.props, Directory.Packages.props, global.json
2. Create ServiceDefaults and SourceSchemaDefaults projects
3. Create Weather subgraph — OWNS Area (47 areas, hardcoded data) + Region (5 regions, enum)
   - Implement 2-hour forecast API integration
   - Implement 24-hour regional forecast
   - Implement Area → Region navigation
4. Create AirQuality subgraph — EXTENDS Region
   - Implement PM2.5 + PSI + UV integration
   - Implement all derived fields (hazardLevel, dominantPollutant, outdoorActivitySafe)
5. Create Gateway project
6. Create AppHost project with Weather + AirQuality + Gateway
7. Verify: `dotnet run --project src/AppHost` → query gateway → get weather + air quality in one query

**Exit criteria**: This query works at the gateway:
```graphql
{
  areaByName(name: "Bedok") {
    forecast
    region {
      airQuality {
        hazardLevel
        outdoorActivitySafe
      }
    }
  }
}
```

### Phase 2: Real-Time Subgraphs (Traffic + Parking)

1. Create Traffic subgraph — camera images, taxi count, MRT stations
   - Precompute camera→area and station→area mappings
   - Runtime taxi count via Haversine
2. Create Parking subgraph — carpark availability
   - Implement SVY21→WGS84 conversion
   - Precompute carpark→area mapping
   - Join availability API with static carpark info
3. Add both to AppHost, verify at gateway

**Exit criteria**:
```graphql
{
  areaByName(name: "Bedok") {
    forecast
    trafficCameras { imageUrl }
    availableTaxis
    carparkSummary { availableLots occupancyPercent }
  }
}
```

### Phase 3: Semi-Static Subgraphs (Dengue + Food + Healthcare)

1. Create Dengue subgraph — poll-download + point-in-polygon proximity
2. Create Food subgraph — hawker centres, supermarkets, restaurants
   - Handle KML HTML parsing for supermarkets/restaurants
3. Create Healthcare subgraph — CHAS clinics
4. Add all to AppHost

### Phase 4: Remaining Subgraphs (Education + Housing + Demographics)

1. Create Education subgraph — schools with dgp_code→Area mapping
2. Create Housing subgraph — HDB resale with town→Area mapping, aggregation
3. Create Demographics subgraph — population with planning_area→Area mapping
4. Add all to AppHost

### Phase 5: Polish & Demo Prep

1. Verify all 10 subgraphs compose cleanly
2. Test the full demo query (see Section 11)
3. Cache tuning — ensure queries return within 2 seconds
4. Error handling — graceful degradation if data.gov.sg is down
5. Codespaces testing — verify cold start time, port forwarding

---

## 11. Demo Script

### The "Wow" Query

This single query hits all 10 subgraphs. Run it on stage during Q&A or as a visual backing for Section 2 (Composability):

```graphql
query AreaIntelligence {
  areaByName(name: "Bedok") {
    name
    latitude
    longitude

    # Weather (subgraph 1)
    forecast
    nearestStation {
      temperature
      humidity
      rainfall
    }

    # Traffic (subgraph 3)
    trafficCameras { cameraId imageUrl }
    availableTaxis
    mrtStations { name }

    # Parking (subgraph 4)
    carparkSummary {
      totalCarparks
      availableLots
      occupancyPercent
    }

    # Dengue (subgraph 5)
    dengueRiskLevel
    activeDengueClusters { locality caseCount }

    # Food (subgraph 6)
    hawkerCentres { name cookedFoodStalls }

    # Healthcare (subgraph 7)
    clinicCount

    # Education (subgraph 8)
    schoolCount

    # Housing (subgraph 9)
    resaleSummary {
      medianPrice
      mostCommonFlatType
    }

    # Demographics (subgraph 10)
    population { total }

    # Navigation to Region (cross-entity)
    region {
      name

      # Air Quality (subgraph 2)
      airQuality {
        hazardLevel
        dominantPollutant
        outdoorActivitySafe
        pm25
      }
      uvIndex { value descriptor }

      # Regional weather
      forecast {
        temperatureHigh
        temperatureLow
      }
    }
  }
}
```

**What the audience sees**: One endpoint, one query, real-time data from 10 independent services, composed into exactly the shape the agent asked for. No over-fetching. No orchestration logic. No wasted tokens.

### Quick Demo Queries (for building up)

**Query 1: Simple weather** (Property 2 — Precision)
```graphql
{ areaByName(name: "Marina Parade") { forecast } }
```
"One field. One response. Zero waste."

**Query 2: Cross-entity** (Property 3 — Composability)
```graphql
{
  areaByName(name: "City") {
    forecast
    region {
      airQuality { hazardLevel outdoorActivitySafe }
    }
  }
}
```
"Two subgraphs, one query, one round-trip. The agent doesn't know or care that weather and air quality are different services."

**Query 3: The full area** (the wow moment)
```graphql
{ areaByName(name: "Bedok") { ...everything above... } }
```

### Comparison Slide Data

For the S.T.A.R. moment (Property 2: Precision), tokenize these:

**REST approach** — agent needs to call:
1. `GET /v1/environment/2-hour-weather-forecast` → ~4KB JSON for all 47 areas (agent needs 1)
2. `GET /v1/environment/pm25` → ~1KB JSON for all 5 regions
3. `GET /v1/environment/psi` → ~3KB JSON for all regions with 12 sub-indices each
4. `GET /v1/environment/uv-index` → ~0.5KB
5. Agent must compute hazardLevel, dominantPollutant, outdoorActivitySafe from raw values

**GraphQL approach** — agent sends one query, gets:
```json
{
  "data": {
    "areaByName": {
      "forecast": "Partly Cloudy",
      "region": {
        "airQuality": {
          "hazardLevel": "GOOD",
          "outdoorActivitySafe": true,
          "dominantPollutant": "PM2.5"
        }
      }
    }
  }
}
```

REST: ~8.5KB → ~3,400 tokens. GraphQL: ~200 bytes → ~80 tokens. **96% reduction.**

---

## 12. Name Mapping Tables

These mappings handle the cases where source data doesn't exactly match the 47 Area names.

### HDB Resale `town` → Area Name

```csharp
private static readonly Dictionary<string, string> TownToArea = new(StringComparer.OrdinalIgnoreCase)
{
    ["CENTRAL AREA"] = "City",
    ["KALLANG/WHAMPOA"] = "Kallang",
    // All other 24 towns match directly (case-insensitive, title case)
};
```

### MOE Schools `dgp_code` → Area Name

```csharp
private static readonly Dictionary<string, string> DgpToArea = new(StringComparer.OrdinalIgnoreCase)
{
    ["CENTRAL"] = "City",
    ["SENG KANG"] = "Sengkang",
    // All other 26 codes match directly
};
```

### Demographics `planning_area` → Area Name

```csharp
// Downtown Core, Outram, Rochor, Museum, etc. all map to "City"
private static readonly Dictionary<string, string> PlanningAreaToArea = new(StringComparer.OrdinalIgnoreCase)
{
    ["DOWNTOWN CORE"] = "City",
    ["OUTRAM"] = "City",
    ["ROCHOR"] = "City",
    ["MUSEUM"] = "City",
    ["SINGAPORE RIVER"] = "City",
    ["STRAITS VIEW"] = "City",
    // Several others that are sub-zones of existing areas
};
```

---

## 13. SVY21 to WGS84 Conversion (Parking Subgraph)

The HDB carpark information CSV uses SVY21 (Singapore's local coordinate system). Conversion formula:

```csharp
public static class Svy21
{
    // SVY21 projection parameters
    private const double A = 6378137.0;           // Semi-major axis
    private const double F = 1 / 298.257223563;   // Flattening
    private const double OriginLat = 1.366666667;  // degrees
    private const double OriginLon = 103.8333333;  // degrees
    private const double FalseNorthing = 38744.572;
    private const double FalseEasting = 28001.642;
    private const double K0 = 1.0;

    public static (double Lat, double Lng) ToWgs84(double northing, double easting)
    {
        // Transverse Mercator reverse projection
        // (well-documented algorithm, ~40 lines of math)
        // ...
    }
}
```

This is a known algorithm. The implementation is ~40 lines of trigonometry. Multiple C# implementations exist as reference.

---

## 14. Error Handling Strategy

Since this is a demo, keep it simple:

1. **API unavailable**: Return `null` for nullable fields, empty lists for list fields. The gateway naturally handles partial results — if one subgraph fails, others still return data.

2. **Stale cache**: If refresh fails, serve the last known good data. The `BackgroundService` pattern handles this naturally — `_hawkerCentres` retains its previous value if refresh throws.

3. **No data for area**: Some areas (Jurong Island, Pulau Tekong, etc.) have no data in most datasets. Return empty lists / null. This is correct behavior, not an error.

4. **Rate limiting**: The data.gov.sg API allows 6 requests per 10 seconds without a key. With 4 real-time subgraphs making cached calls, we stay well within limits. Semi-static subgraphs only call at startup/refresh.

---

## 15. Key Design Decisions Summary

| Decision | Choice | Rationale |
|----------|--------|-----------|
| .NET version | 9.0 | Stable SDK for demo reliability |
| HC version | 16.0.0 preview | Latest available, needed for Fusion |
| Database | None | Pure API proxy — demo simplicity |
| Auth | None | Demo simplicity |
| Area key type | `string` | Human-readable, LLM-friendly |
| Region key type | `enum` | 5 fixed values, type-safe |
| Geo mapping | Nearest-centroid | Simple, fast, good enough for demo |
| Caching | IMemoryCache | No external dependencies |
| Static data | BackgroundService + volatile fields | Simple, thread-safe |
| Project naming | No prefix | `Weather.csproj` not `Singapore.Weather.csproj` — minimal noise |
| Entity ownership | Weather owns both Area + Region | Natural home — weather defines the geography |
| Relay node interface | No | Adds complexity, not needed for demo |
| Mutations | None | Read-only demo |
| Subscriptions | None | Not needed for talk |
| MCP adapter | Consider for gateway | Natural fit for the talk's thesis — the graph IS the agent's tool |
