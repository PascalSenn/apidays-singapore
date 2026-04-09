# Dengue, Food & Healthcare Datasets - data.gov.sg Research

**Date**: 2026-04-05
**Source**: data.gov.sg Open Data API v1

## API Access Pattern

All datasets follow the same two-step download pattern:
1. **Poll**: `GET https://api-open.data.gov.sg/v1/public/api/datasets/{dataset_id}/poll-download`
2. **Download**: Follow the S3 presigned URL returned in `data.url`

**Rate limit**: Aggressive (~10s cooldown between requests). No API key configured. Signed URLs expire (short-lived S3 presigned URLs).

---

## 1. Dengue Clusters (NEA)

**Dataset ID**: `d_dbfabf16158d1b0e1c420627c0819168`
**File**: `DengueClustersGEOJSON.geojson`
**Size**: ~5.5 KB

### Structure
```json
{
  "type": "FeatureCollection",
  "name": "DENGUE_CLUSTER",
  "features": [
    {
      "type": "Feature",
      "geometry": {
        "type": "Polygon",
        "coordinates": [[[lng, lat], ...]]
      },
      "properties": { ... }
    }
  ]
}
```

### Properties Schema

| Field | Type | Description | Nullable |
|-------|------|-------------|----------|
| OBJECTID | int | Unique identifier | No |
| LOCALITY | string | Human-readable location description (street names, building names) | No |
| CASE_SIZE | int | Number of dengue cases in cluster | No |
| NAME | string | Always "Dengue_Cluster" | No |
| HYPERLINK | string | Link to NEA dengue clusters page | No |
| HOMES | string | Comma-separated list of breeding sites found in homes | Yes (2/3) |
| PUBLIC_PLACES | string | Comma-separated list of breeding sites found in public places | Yes (2/3) |
| CONSTRUCTION_SITES | string | Breeding sites found at construction sites | Yes (3/3 - all null currently) |
| INC_CRC | string | Internal CRC hash | No |
| FMEL_UPD_D | string | Last update timestamp (format: `YYYYMMDDHHmmss`) | No |
| SHAPE.AREA | float | Area of polygon in sq meters (SVY21 projection) | No |
| SHAPE.LEN | float | Perimeter of polygon in meters | No |

### Current Active Clusters (as of 2026-04-05)

**3 active clusters, 13 total cases:**

| Locality | Cases | Area (sq m) |
|----------|-------|-------------|
| Flora Dr (Hedges Pk Condominium, The Inflora) / Flora Rd (Edelweiss Pk Condo) / Mariam Way (Ballota Pk Condo) | 7 | 206,762 |
| Defu South St 1 | 4 | (from data) |
| Loyang St | 2 | 167,626 |

### Geographic Dimension
- **Type**: Polygon (cluster boundary areas)
- **Coordinate format**: WGS84 [longitude, latitude] - standard GeoJSON
- **Note**: Also includes SVY21 area/perimeter in SHAPE.AREA and SHAPE.LEN

### Mapping to Areas/Regions
- LOCALITY field contains street/building names that can be geocoded to planning areas
- Polygon centroids can be computed and used for point-in-polygon lookup against planning area boundaries
- Flora Dr / Flora Rd area = **Pasir Ris** (East Region)
- Loyang St = **Pasir Ris** (East Region)
- Defu South St 1 = **Hougang** (North-East Region)

### Data Quality Issues
- CONSTRUCTION_SITES is null for all 3 current clusters
- HOMES and PUBLIC_PLACES are null for 2 of 3 clusters (only populated for the largest cluster)
- LOCALITY has trailing whitespace in some entries (e.g., "Loyang St ")
- Dataset is dynamic - clusters appear and disappear as outbreaks change
- Very small dataset currently (dengue is seasonal; will grow in warmer months)

### Sample Record
```json
{
  "OBJECTID": 512009,
  "LOCALITY": "Flora Dr (Hedges Pk Condominium, The Inflora) / Flora Rd (Edelweiss Pk Condo) / Mariam Way (Ballota Pk Condo)",
  "CASE_SIZE": 7,
  "NAME": "Dengue_Cluster",
  "HYPERLINK": "https://www.nea.gov.sg/dengue-zika/dengue/dengue-clusters",
  "HOMES": "Domestic container, Plastic container",
  "PUBLIC_PLACES": "Lightning conductor pit, Closed perimeter drain, Gully trap, Telecom chamber keyhole, Scupper drain, Artificial flowerpot, Styrofoam box, Weep hole",
  "CONSTRUCTION_SITES": null,
  "SHAPE.AREA": 206761.871225325,
  "SHAPE.LEN": 2196.07651615913
}
```

### Suggested GraphQL Type
```graphql
type DengueCluster {
  id: ID!                      # OBJECTID
  locality: String!
  caseSize: Int!
  polygon: [[Float!]!]!        # Array of [lng, lat] coordinate pairs
  breedingSites: DengueBreedingSites
  area: Float!                 # SHAPE.AREA in sq meters
  perimeter: Float!            # SHAPE.LEN in meters
  lastUpdated: DateTime!       # FMEL_UPD_D parsed
  # Derived
  centroid: Coordinate
  planningArea: Area
  region: Region
}

type DengueBreedingSites {
  homes: [String!]
  publicPlaces: [String!]
  constructionSites: [String!]
}
```

---

## 2. Hawker Centres (NEA)

**Dataset ID**: `d_4a086da0a5553be1d89383cd90d07ecd`
**File**: `HawkerCentresGEOJSON.geojson`
**Size**: ~141 KB

### Structure
Standard GeoJSON FeatureCollection with **proper flat properties** (not KML-style HTML).

### Properties Schema

| Field | Type | Description | Nullable |
|-------|------|-------------|----------|
| OBJECTID | int | Unique identifier | No |
| NAME | string | Hawker centre name | No |
| STATUS | string | Operating status | No |
| DESCRIPTION | string | Renovation/construction status | No |
| ADDRESSBLOCKHOUSENUMBER | string | Block/house number | No |
| ADDRESSSTREETNAME | string | Street name | No |
| ADDRESSBUILDINGNAME | string | Building name | Yes (3/129) |
| ADDRESSPOSTALCODE | string | 6-digit postal code | No |
| ADDRESS_MYENV | string | Full formatted address | Yes (17/129) |
| PHOTOURL | string | URL to hawker centre photo | Yes (18/129) |
| NUMBER_OF_COOKED_FOOD_STALLS | int | Number of food stalls | No |
| LANDXADDRESSPOINT | float | X coordinate (SVY21) | No |
| LANDYADDRESSPOINT | float | Y coordinate (SVY21) | No |
| EST_ORIGINAL_COMPLETION_DATE | string | Year of original completion | Yes (1/129) |
| HUP_COMPLETION_DATE | string | Hawker Upgrading Programme completion (DD/MM/YYYY) | Yes (34/129) |
| AWARDED_DATE | string | Contract awarded date | Yes (107/129) |
| IMPLEMENTATION_DATE | string | Implementation date | Yes (106/129) |
| INFO_ON_CO_LOCATORS | string | Co-located facilities info | Yes (109/129) |
| INC_CRC | string | Internal CRC | No |
| FMEL_UPD_D | string | Last update timestamp | No |

### Feature Count: 129 hawker centres

### Status Distribution
| Status | Count |
|--------|-------|
| Existing | 103 |
| Existing (new) | 16 |
| Existing (replacement) | 3 |
| Under Construction | 6 |
| Interim Centre | 1 |

### Geographic Dimension
- **Type**: Point
- **Coordinate format**: WGS84 [longitude, latitude] - standard GeoJSON
- **Also includes**: SVY21 coordinates in LANDXADDRESSPOINT / LANDYADDRESSPOINT
- **All 129 features have geometry** - no missing coordinates

### Mapping to Areas/Regions
- ADDRESSPOSTALCODE can be mapped to planning areas via postal code lookup
- WGS84 Point coordinates can be used for point-in-polygon against planning area boundaries
- ADDRESSSTREETNAME provides secondary context for area mapping

### Data Quality Issues
- ADDRESS_MYENV is null for 17/129 (13%) - new/under-construction centres
- PHOTOURL is null for 18/129 (14%) - newer centres lacking photos
- AWARDED_DATE and IMPLEMENTATION_DATE null for most existing centres (only populated for new/under-construction)
- PHOTOURL uses HTTP not HTTPS (e.g., `http://www.nea.gov.sg/images/...`)
- DATE formats are inconsistent: EST_ORIGINAL_COMPLETION_DATE is just a year ("1965"), HUP_COMPLETION_DATE is "DD/MM/YYYY"

### Sample Records
```json
{
  "NAME": "Commonwealth Crescent Market",
  "STATUS": "Existing",
  "ADDRESSBLOCKHOUSENUMBER": "31",
  "ADDRESSSTREETNAME": "Commonwealth Crescent",
  "ADDRESSPOSTALCODE": "149644",
  "NUMBER_OF_COOKED_FOOD_STALLS": 39,
  "PHOTOURL": "http://www.nea.gov.sg/images/default-source/Hawker-Centres-Division/resize_1265167388780.jpg",
  "coordinates": [103.80036727142618, 1.3069001323584224]
}

{
  "NAME": "Tiong Bahru Market",
  "STATUS": "Existing",
  "ADDRESSBLOCKHOUSENUMBER": "30",
  "ADDRESSSTREETNAME": "Seng Poh Road",
  "ADDRESSPOSTALCODE": "168898",
  "NUMBER_OF_COOKED_FOOD_STALLS": 83,
  "coordinates": [103.83218154655142, 1.2847855982150984]
}
```

### Suggested GraphQL Type
```graphql
type HawkerCentre {
  id: ID!                        # OBJECTID
  name: String!
  status: HawkerStatus!
  description: String
  address: Address!
  photoUrl: String
  cookedFoodStalls: Int!
  completionYear: String
  lastUpdated: DateTime!
  coordinates: Coordinate!
  # Derived
  planningArea: Area
  region: Region
}

enum HawkerStatus {
  EXISTING
  EXISTING_NEW
  EXISTING_REPLACEMENT
  UNDER_CONSTRUCTION
  INTERIM
}
```

---

## 3. Supermarkets (SFA)

**Dataset ID**: `d_cac2c32f01960a3ad7202a99c27268a0`
**File**: `SupermarketsGEOJSON.geojson`
**Size**: ~438 KB

### Structure
GeoJSON FeatureCollection with **KML-style HTML in Description** field. Properties are embedded as an HTML table in `Description`, not as flat JSON properties.

```json
{
  "type": "Feature",
  "geometry": { "type": "Point", "coordinates": [lng, lat, 0.0] },
  "properties": {
    "Name": "kml_1",
    "Description": "<center><table>...<th>LIC_NAME</th><td>...</td>...</table></center>"
  }
}
```

### Parsed Fields (from HTML Description)

| Field | Type | Description | Empty Count |
|-------|------|-------------|-------------|
| LIC_NAME | string | Licensee/company name | 0 |
| BLK_HOUSE | string | Block/house number | 0 |
| STR_NAME | string | Street name (uppercase) | 0 |
| UNIT_NO | string | Unit number | 75/526 empty |
| POSTCODE | string | 6-digit postal code | 0 |
| LIC_NO | string | Licence number | 0 |
| INC_CRC | string | Internal CRC | 0 |
| FMEL_UPD_D | string | Last update timestamp | 0 |

### Feature Count: 526 supermarkets

### Geographic Dimension
- **Type**: Point
- **Coordinate format**: WGS84 [longitude, latitude, altitude] - 3D (altitude always 0.0)
- **All 526 features have geometry** - no missing coordinates

### Mapping to Areas/Regions
- POSTCODE can be mapped to planning areas
- WGS84 coordinates for point-in-polygon
- STR_NAME provides secondary context

### Data Quality Issues
- **KML-style HTML encoding**: Actual data is embedded in HTML table within `Description` field - requires HTML parsing
- `Name` field is meaningless ("kml_1", "kml_2", etc.)
- UNIT_NO is empty for 75/526 (14%) - standalone shops without unit numbers
- STR_NAME is all uppercase
- Coordinates are 3D with useless altitude (always 0.0)
- FMEL_UPD_D shows `20171129183653` for many records - data may be stale (2017!)

### Sample Parsed Records
```
Feature 1:
  LIC_NAME: LI LI CHENG SUPERMARKET (PUNGGOL) PTE. LTD.
  BLK_HOUSE: 273C
  STR_NAME: PUNGGOL PLACE
  UNIT_NO: 884
  POSTCODE: 823273
  LIC_NO: NE12I65N000
  Coordinates: [103.901262, 1.402303, 0.0]

Feature 2:
  LIC_NAME: SHENG SIONG SUPERMARKET PTE LTD
  BLK_HOUSE: 11
  STR_NAME: UPPER BOON KENG ROAD
  UNIT_NO: 901
  POSTCODE: 380011
  LIC_NO: E73010V000
  Coordinates: [103.870914, 1.314239, 0.0]
```

### Suggested GraphQL Type
```graphql
type Supermarket {
  id: ID!                       # LIC_NO (licence number is unique)
  name: String!                 # LIC_NAME
  address: Address!             # BLK_HOUSE + STR_NAME + UNIT_NO + POSTCODE
  licenceNumber: String!
  coordinates: Coordinate!
  lastUpdated: DateTime!
  # Derived
  planningArea: Area
  region: Region
}
```

---

## 4. Licensed Eating Establishments with Grading (SFA)

**Dataset ID**: `d_546a95c5e6a0a264a82247ec107a0629`
**File**: `CertificateGradingInfoofLicensedEatingEstablishmentsGEOJSON.geojson`
**Size**: ~48 MB (largest dataset by far)

### Structure
Same KML-style HTML Description pattern as supermarkets.

### Parsed Fields (from HTML Description)

| Field | Type | Description |
|-------|------|-------------|
| LICENSEE_NAME | string | Business/company name |
| LICENCE_NUMBER | string | SFA licence number |
| PREMISES_ADDRESS | string | Full address string |
| GRADE | string | Food hygiene grade (A/B/C/NA/empty) |
| DEMERIT_POINTS | string | Demerit points (often empty) |
| SUSPENSION_START_DATE | string | Suspension start (usually empty) |
| SUSPENSION_END_DATE | string | Suspension end (usually empty) |
| POSTAL_CODE | string | 6-digit postal code |
| ADDR_TYPE | string | Address type identifier |
| X | string | X coordinate (SVY21, as string) |
| Y | string | Y coordinate (SVY21, as string) |
| INC_CRC | string | Internal CRC |
| FMEL_UPD_D | string | Last update timestamp |

### Feature Count: 39,192 eating establishments

### Grade Distribution
| Grade | Count | Percentage |
|-------|-------|------------|
| A | 18,025 | 46.0% |
| B | 13,901 | 35.5% |
| NA | 3,963 | 10.1% |
| (empty) | 3,140 | 8.0% |
| C | 163 | 0.4% |

### Geographic Dimension
- **Type**: Point
- **Coordinate format**: WGS84 [longitude, latitude, altitude] - 3D (altitude always 0.0)
- **Also includes**: SVY21 coordinates as strings in X/Y fields
- **All 39,192 features have geometry**

### Coordinate Clustering
Many establishments share the same coordinates (same building/mall):
- Most common location: ~211 establishments at one coordinate (likely a large mall)
- 6,816 unique coordinate positions for 39,192 features
- Average ~5.7 establishments per unique location

### Mapping to Areas/Regions
- POSTAL_CODE maps to planning areas
- WGS84 coordinates for point-in-polygon
- PREMISES_ADDRESS contains full address text

### Data Quality Issues
- **KML-style HTML encoding** requires parsing
- **Massive file** (48 MB, 39K features) - may need pagination/caching strategy
- Grade is empty for 3,140 (8%) establishments, "NA" for 3,963 (10.1%)
- DEMERIT_POINTS mostly empty
- SUSPENSION dates mostly empty
- X/Y (SVY21) coordinates stored as strings, not numbers
- FMEL_UPD_D shows `20190208131515` for many records - data may be from 2019
- Many establishments share identical coordinates (building-level, not unit-level geocoding)
- `Name` field is meaningless ("kml_1", "kml_2", etc.)

### Sample Parsed Records
```
Feature 1:
  LICENSEE_NAME: CANTON PARADISE PTE. LTD.
  LICENCE_NUMBER: CE16G95X000
  PREMISES_ADDRESS: 10 BAYFRONT AVENUE  #01-02 MARINA BAY SANDS  SINGAPORE 018956
  GRADE: A
  POSTAL_CODE: 018956
  Coordinates: [103.858308, 1.282333, 0.0]

Feature 2:
  LICENSEE_NAME: ROYAL T GROUP PTE. LTD.
  LICENCE_NUMBER: CE11H51K000
  PREMISES_ADDRESS: 10 BAYFRONT AVENUE  #01-72 MARINA BAY SANDS  SINGAPORE 018956
  GRADE: A
  POSTAL_CODE: 018956
  Coordinates: [103.858308, 1.282333, 0.0]
```

### Suggested GraphQL Type
```graphql
type EatingEstablishment {
  id: ID!                        # LICENCE_NUMBER
  name: String!                  # LICENSEE_NAME
  address: String!               # PREMISES_ADDRESS
  postalCode: String!
  grade: FoodGrade
  demeritPoints: Int
  isSuspended: Boolean!
  suspensionPeriod: DateRange
  coordinates: Coordinate!
  lastUpdated: DateTime!
  # Derived
  planningArea: Area
  region: Region
}

enum FoodGrade {
  A
  B
  C
  NA
}
```

---

## 5. CHAS Clinics (MOH)

**Dataset ID**: `d_548c33ea2d99e29ec63a7cc9edcccedc`
**File**: `CHASClinics.geojson`
**Size**: ~1.6 MB

### Structure
Same KML-style HTML Description pattern.

### Parsed Fields (from HTML Description)

| Field | Type | Description |
|-------|------|-------------|
| HCI_CODE | string | Healthcare institution code |
| HCI_NAME | string | Clinic name |
| LICENCE_TYPE | string | MC (Medical Clinic) or MD (Medical/Dental) |
| HCI_TEL | string | Phone number (8 digits, no prefix) |
| POSTAL_CD | string | 6-digit postal code |
| ADDR_TYPE | string | Address type (always "B") |
| BLK_HSE_NO | string | Block/house number |
| FLOOR_NO | string | Floor number |
| UNIT_NO | string | Unit number |
| STREET_NAME | string | Street name (uppercase) |
| BUILDING_NAME | string | Building name (uppercase) |
| CLINIC_PROGRAMME_CODE | string | Comma-separated programme codes |
| X_COORDINATE | string | X coordinate (SVY21, as string) |
| Y_COORDINATE | string | Y coordinate (SVY21, as string) |
| INC_CRC | string | Internal CRC |
| FMEL_UPD_D | string | Last update timestamp |

### Feature Count: 1,193 CHAS clinics

### Licence Type Distribution
| Type | Count | Description |
|------|-------|-------------|
| MC | 1,053 | Medical Clinic |
| MD | 140 | Medical/Dental |

### Programme Code Distribution
| Programme | Count | Description |
|-----------|-------|-------------|
| CDMP,CHAS | 574 | Chronic Disease Management + CHAS |
| CDMP,CHAS,ISP | 475 | CDMP + CHAS + Integrated Screening |
| CHAS | 144 | CHAS only |

### Geographic Dimension
- **Type**: Point
- **Coordinate format**: WGS84 [longitude, latitude, altitude] - 3D (altitude always 0.0)
- **Also includes**: SVY21 coordinates as strings in X_COORDINATE/Y_COORDINATE
- **All 1,193 features have geometry**

### Mapping to Areas/Regions
- POSTAL_CD maps to planning areas
- WGS84 coordinates for point-in-polygon
- STREET_NAME + BUILDING_NAME for secondary context

### Data Quality Issues
- **KML-style HTML encoding** requires parsing
- `Name` field is meaningless ("kml_1", etc.)
- STREET_NAME and BUILDING_NAME in all uppercase
- HCI_TEL has no country code prefix
- X_COORDINATE/Y_COORDINATE stored as strings
- FMEL_UPD_D shows `20210926121846` for all records - dataset from Sept 2021, potentially stale
- Coordinates are 3D with useless altitude (always 0.0)
- Some clinics appear multiple times under the same HCI_NAME but different HCI_CODE (branches)

### Sample Parsed Records
```
Feature 1:
  HCI_CODE: 15M0211
  HCI_NAME: Acumed Medical Group
  LICENCE_TYPE: MC
  HCI_TEL: 68615755
  POSTAL_CD: 629117
  BLK_HSE_NO: 1
  FLOOR_NO: 01
  UNIT_NO: 23
  STREET_NAME: JOO KOON CIRCLE
  BUILDING_NAME: FAIRPRICE HUB
  CLINIC_PROGRAMME_CODE: CDMP,CHAS
  Coordinates: [103.678410, 1.325618, 0.0]

Feature 2:
  HCI_CODE: 21M0229
  HCI_NAME: Advantage Medical Clinic
  LICENCE_TYPE: MC
  HCI_TEL: 87840093
  POSTAL_CD: 268802
  BLK_HSE_NO: 1
  FLOOR_NO: 03
  UNIT_NO: 12
  STREET_NAME: FIFTH AVENUE
  BUILDING_NAME: GUTHRIE HOUSE
  CLINIC_PROGRAMME_CODE: CHAS
  Coordinates: [103.795692, 1.330817, 0.0]
```

### Suggested GraphQL Type
```graphql
type ChasClinics {
  id: ID!                        # HCI_CODE
  name: String!                  # HCI_NAME
  licenceType: ClinicLicenceType!
  telephone: String
  address: Address!
  programmes: [ClinicProgramme!]!
  coordinates: Coordinate!
  lastUpdated: DateTime!
  # Derived
  planningArea: Area
  region: Region
}

enum ClinicLicenceType {
  MC    # Medical Clinic
  MD    # Medical/Dental
}

enum ClinicProgramme {
  CHAS  # Community Health Assist Scheme
  CDMP  # Chronic Disease Management Programme
  ISP   # Integrated Screening Programme
}
```

---

## Cross-Cutting Concerns

### Shared Types
```graphql
type Coordinate {
  longitude: Float!
  latitude: Float!
}

type Address {
  block: String
  street: String!
  building: String
  floor: String
  unit: String
  postalCode: String!
}
```

### Area/Region Mapping Strategy

All datasets contain WGS84 coordinates. Two approaches for mapping to the 47 planning areas and 5 regions:

1. **Point-in-polygon** (most accurate): Use planning area boundary polygons (available from URA Master Plan datasets on data.gov.sg) and do spatial containment checks against each feature's coordinates. For dengue clusters (polygons), use the centroid.

2. **Postal code lookup** (simpler): Map 6-digit postal codes to planning areas. All datasets except Dengue Clusters include postal codes. Requires a postal code → planning area mapping table.

**Recommendation**: Use point-in-polygon as primary method (all datasets have coordinates), with postal code as fallback validation.

### HTML Description Parsing

Three datasets (Supermarkets, Eating Establishments, CHAS Clinics) use the KML-to-GeoJSON conversion pattern where actual fields are embedded in HTML tables within the `Description` property. Parsing approach:

```python
import re

def parse_kml_description(description: str) -> dict:
    fields = re.findall(r'<th>(.*?)</th>', description)
    values = re.findall(r'<td>(.*?)</td>', description)
    return dict(zip(fields, values))
```

This affects the data ingestion layer - these need HTML parsing at import time.

### Dataset Size Summary

| Dataset | Features | File Size | Geometry | Proper JSON Props |
|---------|----------|-----------|----------|-------------------|
| Dengue Clusters | 3 (dynamic) | 5.5 KB | Polygon | Yes |
| Hawker Centres | 129 | 141 KB | Point | Yes |
| Supermarkets | 526 | 438 KB | Point (3D) | No (HTML) |
| Eating Establishments | 39,192 | 48 MB | Point (3D) | No (HTML) |
| CHAS Clinics | 1,193 | 1.6 MB | Point (3D) | No (HTML) |

### Staleness Concerns
- **Dengue Clusters**: Live/dynamic data, updated frequently (last update dates in April 2026)
- **Hawker Centres**: Updated Dec 2024 - reasonably current
- **Supermarkets**: FMEL_UPD_D shows 2017 dates - potentially very stale
- **Eating Establishments**: FMEL_UPD_D shows 2019 dates - moderately stale
- **CHAS Clinics**: FMEL_UPD_D shows Sept 2021 - moderately stale

### 3D Coordinate Cleanup
All KML-derived datasets (Supermarkets, Eating, CHAS) have 3D coordinates with `[lng, lat, 0.0]`. The altitude component (always 0.0) should be stripped during ingestion.
