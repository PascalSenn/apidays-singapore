# Education, Housing & Demographics — data.gov.sg Datasets

## 1. Schools General Information (MOE)

**Source**: data.gov.sg dataset `d_688b934f82c1059ed0a6993d2a829089`
**File**: `Generalinformationofschools.csv`
**Total Records**: 337 schools
**Poll-download URL**: `https://api-open.data.gov.sg/v1/public/api/datasets/d_688b934f82c1059ed0a6993d2a829089/poll-download`

### Schema (31 columns)

| Column | Type | Description | Example |
|--------|------|-------------|---------|
| `school_name` | string | Full school name (uppercase) | `ADMIRALTY PRIMARY SCHOOL` |
| `url_address` | string | School website URL | `https://admiraltypri.moe.edu.sg/` |
| `address` | string | Street address | `11 WOODLANDS CIRCLE` |
| `postal_code` | string | 6-digit Singapore postal code | `738907` |
| `telephone_no` | string | Primary phone | `63620598` |
| `telephone_no_2` | string | Secondary phone (or `na`) | `na` |
| `fax_no` | string | Primary fax | `63627512` |
| `fax_no_2` | string | Secondary fax (or `na`) | `na` |
| `email_address` | string | School email | `ADMIRALTY_PS@MOE.EDU.SG` |
| `mrt_desc` | string | Nearest MRT station(s) | `Admiralty Station` |
| `bus_desc` | string | Nearby bus services | `TIBS 965, 964, 913` |
| `principal_name` | string | Current principal | `MR CHEN ZHONGYI` |
| `first_vp_name` | string | 1st Vice Principal (or `na`) | `MADAM CHUA MUI LING` |
| `second_vp_name` | string | 2nd Vice Principal (or `na`) | `MR HAMRI BIN A JALIL` |
| `third_vp_name` | string | 3rd VP (or `na`) | `na` |
| `fourth_vp_name` | string | 4th VP (or `na`) | `na` |
| `fifth_vp_name` | string | 5th VP (or `na`) | `na` |
| `sixth_vp_name` | string | 6th VP (or `na`) | `na` |
| `dgp_code` | string | **Area/Town name** (28 unique values) | `WOODLANDS` |
| `zone_code` | string | **MOE Zone** (4 values: NORTH, SOUTH, EAST, WEST) | `NORTH` |
| `type_code` | string | School type | `GOVERNMENT SCHOOL` |
| `nature_code` | string | Co-ed or single-sex | `CO-ED SCHOOL` |
| `session_code` | string | School session | `FULL DAY` |
| `mainlevel_code` | string | Education level | `PRIMARY` |
| `sap_ind` | string | Special Assistance Plan school | `Yes` / `No` |
| `autonomous_ind` | string | Autonomous school | `Yes` / `No` |
| `gifted_ind` | string | Gifted Education Programme | `Yes` / `No` |
| `ip_ind` | string | Integrated Programme | `Yes` / `No` |
| `mothertongue1_code` | string | Primary mother tongue | `CHINESE` |
| `mothertongue2_code` | string | Second mother tongue (or `na`) | `MALAY` |
| `mothertongue3_code` | string | Third mother tongue (or `na`) | `TAMIL` |

### Sample Records

```
Record 1:
  school_name: ADMIRALTY PRIMARY SCHOOL
  address: 11 WOODLANDS CIRCLE
  dgp_code: WOODLANDS
  zone_code: NORTH
  type_code: GOVERNMENT SCHOOL
  nature_code: CO-ED SCHOOL
  mainlevel_code: PRIMARY
  sap_ind: No, autonomous_ind: No, gifted_ind: No, ip_ind: No

Record 2:
  school_name: ADMIRALTY SECONDARY SCHOOL
  address: 31 WOODLANDS CRESCENT
  dgp_code: WOODLANDS
  zone_code: NORTH
  type_code: GOVERNMENT SCHOOL
  mainlevel_code: SECONDARY (S1-S5)

Record 3:
  school_name: AHMAD IBRAHIM PRIMARY SCHOOL
  address: 10 YISHUN STREET 11
  dgp_code: YISHUN
  zone_code: NORTH
  type_code: GOVERNMENT SCHOOL
  mainlevel_code: PRIMARY
```

### Distribution by Zone (zone_code)

| Zone | Schools |
|------|---------|
| SOUTH | 85 |
| EAST | 85 |
| WEST | 84 |
| NORTH | 83 |

### Distribution by Area (dgp_code) — 28 unique areas

| Area (dgp_code) | Schools |
|------------------|---------|
| WOODLANDS | 22 |
| BEDOK | 21 |
| TAMPINES | 21 |
| JURONG WEST | 20 |
| YISHUN | 19 |
| SENG KANG | 18 |
| HOUGANG | 18 |
| TOA PAYOH | 15 |
| PUNGGOL | 15 |
| CHOA CHU KANG | 14 |
| ANG MO KIO | 13 |
| BUKIT PANJANG | 12 |
| BUKIT BATOK | 12 |
| BUKIT MERAH | 11 |
| BUKIT TIMAH | 11 |
| PASIR RIS | 11 |
| SERANGOON | 10 |
| BISHAN | 9 |
| QUEENSTOWN | 9 |
| CLEMENTI | 9 |
| GEYLANG | 8 |
| NOVENA | 7 |
| SEMBAWANG | 7 |
| MARINE PARADE | 7 |
| KALLANG | 6 |
| JURONG EAST | 6 |
| CENTRAL | 5 |
| TENGAH | 1 |

### Distribution by Type

| Type | Count |
|------|-------|
| GOVERNMENT SCHOOL | 243 |
| GOVERNMENT-AIDED SCH | 78 |
| INDEPENDENT SCHOOL | 8 |
| SPECIALISED SCHOOL | 4 |
| SPECIALISED INDEPENDENT SCHOOL | 4 |

### Distribution by Level

| Level | Count |
|-------|-------|
| PRIMARY | 179 |
| SECONDARY (S1-S5) | 117 |
| SECONDARY (S1-S4) | 16 |
| JUNIOR COLLEGE | 10 |
| MIXED LEVEL (S1-JC2) | 10 |
| MIXED LEVEL (P1-S4) | 3 |
| CENTRALISED INSTITUTE | 1 |
| MIXED LEVEL (S1-S5, JC1-JC2) | 1 |

### Special Programme Indicators

| Indicator | Yes | No |
|-----------|-----|----|
| SAP (Special Assistance Plan) | 23 | 314 |
| Autonomous | 28 | 309 |
| Gifted Education Programme | 16 | 321 |
| Integrated Programme | 19 | 318 |

### Zone-to-Area Mapping (zone_code -> dgp_code)

**NORTH** (10 areas): ANG MO KIO, BISHAN, HOUGANG, PUNGGOL, SEMBAWANG, SENG KANG, SERANGOON, TOA PAYOH, WOODLANDS, YISHUN

**SOUTH** (11 areas): ANG MO KIO, BISHAN, BUKIT MERAH, BUKIT TIMAH, CENTRAL, HOUGANG, KALLANG, NOVENA, QUEENSTOWN, SERANGOON, TOA PAYOH

**EAST** (8 areas): BEDOK, GEYLANG, HOUGANG, KALLANG, MARINE PARADE, PASIR RIS, PUNGGOL, TAMPINES

**WEST** (9 areas): BUKIT BATOK, BUKIT PANJANG, BUKIT TIMAH, CHOA CHU KANG, CLEMENTI, JURONG EAST, JURONG WEST, QUEENSTOWN, TENGAH

> **Note**: Some areas (HOUGANG, BISHAN, etc.) appear in multiple zones. MOE zone assignment is per-school, not per-area. The zone_code represents administrative MOE zones, NOT geographic regions.

### Geographic Dimension

- **`zone_code`** maps to MOE's 4 administrative zones (NORTH, SOUTH, EAST, WEST) — this is similar but NOT identical to the 5 weather forecast regions
- **`dgp_code`** maps to 28 area/town names, most of which directly match the 47 weather forecast areas (see mapping below)

---

## 2. HDB Resale Flat Prices

**Source**: data.gov.sg dataset `d_8b84c4ee58e3cfc0ece0d773c8ca6abc`
**File**: `ResaleflatpricesbasedonregistrationdatefromJan2017onwards.csv`
**Total Records**: 228,225 transactions
**Date Range**: January 2017 to April 2026
**Poll-download URL**: `https://api-open.data.gov.sg/v1/public/api/datasets/d_8b84c4ee58e3cfc0ece0d773c8ca6abc/poll-download`

### Schema (11 columns)

| Column | Type | Description | Example |
|--------|------|-------------|---------|
| `month` | string | Transaction month (YYYY-MM) | `2017-01` |
| `town` | string | **HDB town name** (26 unique values) | `ANG MO KIO` |
| `flat_type` | string | Flat type category | `4 ROOM` |
| `block` | string | HDB block number | `406` |
| `street_name` | string | Street name | `ANG MO KIO AVE 10` |
| `storey_range` | string | Floor range (e.g., 01 TO 03) | `10 TO 12` |
| `floor_area_sqm` | number | Floor area in sqm | `44` |
| `flat_model` | string | HDB flat model | `Improved` |
| `lease_commence_date` | number | Year lease started | `1979` |
| `remaining_lease` | string | Remaining lease duration | `61 years 04 months` |
| `resale_price` | number | Transaction price in SGD | `232000` |

### Sample Records

```
Record 1: 2017-01, ANG MO KIO, 2 ROOM, Block 406, ANG MO KIO AVE 10, 10 TO 12, 44sqm, Improved, 1979, 61yr 4mo, $232,000
Record 2: 2017-01, ANG MO KIO, 3 ROOM, Block 108, ANG MO KIO AVE 4, 01 TO 03, 67sqm, New Generation, 1978, 60yr 7mo, $250,000
Record 3: 2017-01, ANG MO KIO, 3 ROOM, Block 602, ANG MO KIO AVE 5, 01 TO 03, 67sqm, New Generation, 1980, 62yr 5mo, $262,000
```

### All 26 Town Values

ANG MO KIO, BEDOK, BISHAN, BUKIT BATOK, BUKIT MERAH, BUKIT PANJANG, BUKIT TIMAH, CENTRAL AREA, CHOA CHU KANG, CLEMENTI, GEYLANG, HOUGANG, JURONG EAST, JURONG WEST, KALLANG/WHAMPOA, MARINE PARADE, PASIR RIS, PUNGGOL, QUEENSTOWN, SEMBAWANG, SENGKANG, SERANGOON, TAMPINES, TOA PAYOH, WOODLANDS, YISHUN

### Distribution by Flat Type

| Flat Type | Count | % |
|-----------|-------|---|
| 4 ROOM | 96,818 | 42.4% |
| 5 ROOM | 55,911 | 24.5% |
| 3 ROOM | 54,335 | 23.8% |
| EXECUTIVE | 16,305 | 7.1% |
| 2 ROOM | 4,688 | 2.1% |
| MULTI-GENERATION | 85 | 0.04% |
| 1 ROOM | 83 | 0.04% |

### Flat Models (21 types)

Model A (81,807), Improved (55,730), New Generation (27,884), Premium Apartment (25,114), Simplified (8,739), Apartment (8,182), Maisonette (6,248), Standard (6,088), DBSS (3,650), Model A2 (2,583), 2-room (406), Model A-Maisonette (395), Adjoined flat (386), Type S1 (368), Type S2 (189), Premium Apartment Loft (130), Terrace (116), Multi Generation (85), 3Gen (74), Improved-Maisonette (31), Premium Maisonette (20)

### Storey Range Values (17 ranges)

01 TO 03, 04 TO 06, 07 TO 09, 10 TO 12, 13 TO 15, 16 TO 18, 19 TO 21, 22 TO 24, 25 TO 27, 28 TO 30, 31 TO 33, 34 TO 36, 37 TO 39, 40 TO 42, 43 TO 45, 46 TO 48, 49 TO 51

### Average Resale Price by Town (Jan-Mar 2026)

| Town | Avg Price (SGD) | Min | Max | Transactions |
|------|----------------|-----|-----|-------------|
| BUKIT TIMAH | $951,571 | $445,000 | $1,428,000 | 14 |
| BISHAN | $852,960 | $300,000 | $1,580,000 | 88 |
| CENTRAL AREA | $803,805 | $455,000 | $1,560,000 | 45 |
| QUEENSTOWN | $785,810 | $280,000 | $1,700,000 | 183 |
| BUKIT MERAH | $764,067 | $238,888 | $1,648,888 | 226 |
| KALLANG/WHAMPOA | $754,484 | $315,000 | $1,480,000 | 167 |
| TOA PAYOH | $742,830 | $270,000 | $1,550,000 | 238 |
| PASIR RIS | $736,815 | $339,000 | $1,260,000 | 194 |
| SERANGOON | $720,833 | $380,000 | $1,240,000 | 87 |
| TAMPINES | $717,435 | $405,000 | $1,210,000 | 448 |
| CLEMENTI | $701,862 | $340,888 | $1,510,000 | 124 |
| SENGKANG | $676,827 | $360,000 | $1,128,888 | 422 |
| ANG MO KIO | $675,105 | $325,000 | $1,350,000 | 209 |
| PUNGGOL | $672,536 | $340,000 | $1,470,000 | 403 |
| GEYLANG | $648,521 | $290,288 | $1,360,000 | 168 |
| HOUGANG | $642,174 | $335,000 | $1,170,000 | 292 |
| MARINE PARADE | $629,204 | $363,000 | $1,130,000 | 29 |
| BUKIT BATOK | $626,638 | $320,000 | $1,180,000 | 338 |
| BUKIT PANJANG | $616,865 | $325,000 | $975,000 | 202 |
| CHOA CHU KANG | $611,520 | $340,000 | $900,000 | 262 |
| SEMBAWANG | $610,394 | $322,000 | $945,000 | 238 |
| BEDOK | $607,482 | $318,888 | $1,100,000 | 303 |
| WOODLANDS | $597,305 | $315,000 | $1,150,000 | 466 |
| JURONG WEST | $567,008 | $300,000 | $915,000 | 380 |
| YISHUN | $562,417 | $330,000 | $1,100,000 | 407 |
| JURONG EAST | $558,685 | $300,000 | $1,148,000 | 125 |

### Data Quality Issues

- **Large dataset**: 228K+ records; useful for aggregation but heavy for full-download queries
- **Date range**: Jan 2017 onwards (no historical data before that)
- **`remaining_lease`** is a text field like "61 years 04 months" — needs parsing
- **`KALLANG/WHAMPOA`** is a combined town name — needs special handling for mapping to weather areas
- **`CENTRAL AREA`** is a catch-all for downtown — doesn't directly match any single weather area
- **No latitude/longitude** — only block + street name for geocoding

### Geographic Dimension

The `town` field maps to 26 HDB planning towns. Most match weather forecast areas directly (see full mapping below).

---

## 3. Population by Planning Area (Census 2020)

**Source**: data.gov.sg dataset `d_e7ae90176a68945837ad67892b898466`
**File**: `ResidentPopulationbyPlanningAreaSubzoneofResidenceEthnicGroupandSexCensusofPopulation2020.csv`
**Total Records**: 388 rows (1 total + 54 planning area totals + 333 subzone rows)
**Census Year**: 2020
**Poll-download URL**: `https://api-open.data.gov.sg/v1/public/api/datasets/d_e7ae90176a68945837ad67892b898466/poll-download`

### Schema (16 columns)

| Column | Type | Description | Example |
|--------|------|-------------|---------|
| `Number` | string | Area name or "Area - Total" | `Ang Mo Kio - Total` |
| `Total_Total` | number | Total resident population | `162280` |
| `Total_Males` | number | Total male population | `77570` |
| `Total_Females` | number | Total female population | `84700` |
| `Chinese_Total` | number | Chinese population total | `134350` |
| `Chinese_Males` | number | Chinese males | `64050` |
| `Chinese_Females` | number | Chinese females | `70300` |
| `Malays_Total` | number | Malay population total | `11140` |
| `Malays_Males` | number | Malay males | `5480` |
| `Malays_Females` | number | Malay females | `5660` |
| `Indians_Total` | number | Indian population total | `12810` |
| `Indians_Males` | number | Indian males | `6350` |
| `Indians_Females` | number | Indian females | `6470` |
| `Others_Total` | number | Other ethnicity total | `3970` |
| `Others_Males` | number | Other ethnicity males | `1690` |
| `Others_Females` | number | Other ethnicity females | `2280` |

> **Note**: Values can be `-` for areas with zero or undisclosed population. The `Number` column uses "Area - Total" for area-level aggregates and plain names for subzones.

### National Totals

| Metric | Value |
|--------|-------|
| Total Resident Population | 4,044,210 |
| Males | 1,977,560 |
| Females | 2,066,650 |
| Chinese | 3,006,770 (74.3%) |
| Malays | 545,500 (13.5%) |
| Indians | 362,270 (9.0%) |
| Others | 129,670 (3.2%) |

### Population by Planning Area (54 areas, sorted by population)

| Planning Area | Population | Chinese | Malay | Indian | Others |
|---------------|-----------|---------|-------|--------|--------|
| Bedok | 276,990 | | | | |
| Jurong West | 262,730 | | | | |
| Tampines | 259,900 | | | | |
| Woodlands | 255,130 | | | | |
| Sengkang | 249,370 | | | | |
| Hougang | 227,560 | | | | |
| Yishun | 221,610 | | | | |
| Choa Chu Kang | 192,070 | | | | |
| Punggol | 174,450 | | | | |
| Ang Mo Kio | 162,280 | | | | |
| Bukit Batok | 158,030 | | | | |
| Bukit Merah | 151,250 | | | | |
| Pasir Ris | 147,110 | | | | |
| Bukit Panjang | 138,270 | | | | |
| Toa Payoh | 121,850 | | | | |
| Serangoon | 116,900 | | | | |
| Geylang | 110,110 | | | | |
| Sembawang | 102,640 | | | | |
| Kallang | 101,290 | | | | |
| Queenstown | 95,930 | | | | |
| Clementi | 91,990 | | | | |
| Bishan | 87,320 | | | | |
| Jurong East | 78,600 | | | | |
| Bukit Timah | 77,860 | | | | |
| Novena | 49,330 | | | | |
| Marine Parade | 46,220 | | | | |
| Tanglin | 21,810 | | | | |
| Outram | 18,340 | | | | |
| Rochor | 13,120 | | | | |
| River Valley | 10,070 | | | | |
| Newton | 8,260 | | | | |
| Singapore River | 3,260 | | | | |
| Downtown Core | 3,190 | | | | |
| Mandai | 2,090 | | | | |
| Southern Islands | 1,940 | | | | |
| Orchard | 920 | | | | |
| Sungei Kadut | 750 | | | | |
| Western Water Catchment | 640 | | | | |
| Museum | 510 | | | | |
| Seletar | 300 | | | | |
| Lim Chu Kang | 110 | | | | |
| Pioneer | 80 | | | | |
| Tuas | 70 | | | | |
| North-Eastern Islands | 50 | | | | |
| Boon Lay | 40 | | | | |
| Paya Lebar | 40 | | | | |
| Tengah | 10 | | | | |
| Western Islands | 10 | | | | |
| Central Water Catchment | - | | | | |
| Changi Bay | - | | | | |
| Marina East | - | | | | |
| Marina South | - | | | | |
| Simpang | - | | | | |
| Straits View | - | | | | |

### Subzone Structure (Example: Ang Mo Kio)

Planning areas contain subzones:
```
Ang Mo Kio - Total: 162,280
  Ang Mo Kio Town Centre: 4,810
  Cheng San: 28,070
  Chong Boon: 26,500
  Kebun Bahru: 22,620
  Sembawang Hills: 6,850
  Shangri-La: 15,960
  Tagore: 7,950
  Townsville: 21,140
  Yio Chu Kang: 20
  Yio Chu Kang East: 4,200
  Yio Chu Kang North: -
  Yio Chu Kang West: 24,150
```

### Data Quality Issues

- **Census 2020 data** — population figures are a snapshot, now ~6 years old
- Values of `-` indicate zero or suppressed data for privacy
- Tengah had population of only 10 in 2020 (now a major new town under construction)
- 54 planning areas vs 47 weather areas — different granularity
- No age breakdown in this dataset (only ethnicity and sex)

### Geographic Dimension

The `Number` column contains URA Planning Area names (54 areas), which have strong overlap with the 47 weather forecast area names.

---

## 4. Cross-Dataset Geographic Mapping

### 4.1 The 47 Weather Forecast Areas

These are the canonical area names from the NEA 2-hour weather forecast API:

```
Ang Mo Kio, Bedok, Bishan, Boon Lay, Bukit Batok, Bukit Merah,
Bukit Panjang, Bukit Timah, Central Water Catchment, Changi,
Choa Chu Kang, City, Clementi, Geylang, Hougang, Jalan Bahar,
Jurong East, Jurong Island, Jurong West, Kallang, Lim Chu Kang,
Mandai, Marine Parade, Novena, Pasir Ris, Paya Lebar, Pioneer,
Pulau Tekong, Pulau Ubin, Punggol, Queenstown, Seletar, Sembawang,
Sengkang, Sentosa, Serangoon, Southern Islands, Sungei Kadut,
Tampines, Tanglin, Tengah, Toa Payoh, Tuas, Western Islands,
Western Water Catchment, Woodlands, Yishun
```

### 4.2 HDB Town -> Weather Area Mapping

| HDB Town | Weather Area | Match Type |
|----------|-------------|------------|
| ANG MO KIO | Ang Mo Kio | exact (case) |
| BEDOK | Bedok | exact (case) |
| BISHAN | Bishan | exact (case) |
| BUKIT BATOK | Bukit Batok | exact (case) |
| BUKIT MERAH | Bukit Merah | exact (case) |
| BUKIT PANJANG | Bukit Panjang | exact (case) |
| BUKIT TIMAH | Bukit Timah | exact (case) |
| **CENTRAL AREA** | **City** | **name differs** |
| CHOA CHU KANG | Choa Chu Kang | exact (case) |
| CLEMENTI | Clementi | exact (case) |
| GEYLANG | Geylang | exact (case) |
| HOUGANG | Hougang | exact (case) |
| JURONG EAST | Jurong East | exact (case) |
| JURONG WEST | Jurong West | exact (case) |
| **KALLANG/WHAMPOA** | **Kallang** | **partial (Whampoa is subzone of Kallang)** |
| MARINE PARADE | Marine Parade | exact (case) |
| PASIR RIS | Pasir Ris | exact (case) |
| PUNGGOL | Punggol | exact (case) |
| QUEENSTOWN | Queenstown | exact (case) |
| SEMBAWANG | Sembawang | exact (case) |
| SENGKANG | Sengkang | exact (case) |
| SERANGOON | Serangoon | exact (case) |
| TAMPINES | Tampines | exact (case) |
| TOA PAYOH | Toa Payoh | exact (case) |
| WOODLANDS | Woodlands | exact (case) |
| YISHUN | Yishun | exact (case) |

**Mapping rule**: `town.toUpperCase() === area.toUpperCase()` for 24/26 towns. Special cases: `CENTRAL AREA -> City`, `KALLANG/WHAMPOA -> Kallang`.

**Weather areas with NO HDB data** (21 areas): Boon Lay, Central Water Catchment, Changi, Jalan Bahar, Jurong Island, Lim Chu Kang, Mandai, Novena, Paya Lebar, Pioneer, Pulau Tekong, Pulau Ubin, Seletar, Sentosa, Southern Islands, Sungei Kadut, Tanglin, Tengah, Tuas, Western Islands, Western Water Catchment

### 4.3 MOE dgp_code -> Weather Area Mapping

| MOE dgp_code | Weather Area | Match Type |
|--------------|-------------|------------|
| ANG MO KIO | Ang Mo Kio | exact (case) |
| BEDOK | Bedok | exact (case) |
| BISHAN | Bishan | exact (case) |
| BUKIT BATOK | Bukit Batok | exact (case) |
| BUKIT MERAH | Bukit Merah | exact (case) |
| BUKIT PANJANG | Bukit Panjang | exact (case) |
| BUKIT TIMAH | Bukit Timah | exact (case) |
| **CENTRAL** | **City** | **name differs** |
| CHOA CHU KANG | Choa Chu Kang | exact (case) |
| CLEMENTI | Clementi | exact (case) |
| GEYLANG | Geylang | exact (case) |
| HOUGANG | Hougang | exact (case) |
| JURONG EAST | Jurong East | exact (case) |
| JURONG WEST | Jurong West | exact (case) |
| KALLANG | Kallang | exact (case) |
| MARINE PARADE | Marine Parade | exact (case) |
| NOVENA | Novena | exact (case) |
| PASIR RIS | Pasir Ris | exact (case) |
| PUNGGOL | Punggol | exact (case) |
| QUEENSTOWN | Queenstown | exact (case) |
| SEMBAWANG | Sembawang | exact (case) |
| **SENG KANG** | **Sengkang** | **spacing differs** |
| SERANGOON | Serangoon | exact (case) |
| TAMPINES | Tampines | exact (case) |
| TENGAH | Tengah | exact (case) |
| TOA PAYOH | Toa Payoh | exact (case) |
| WOODLANDS | Woodlands | exact (case) |
| YISHUN | Yishun | exact (case) |

**Mapping rule**: `dgp_code.toUpperCase() === area.toUpperCase().replace(' ', '')` with special cases: `CENTRAL -> City`, `SENG KANG -> Sengkang`.

### 4.4 MOE zone_code -> Region Mapping

The MOE uses 4 zones (NORTH, SOUTH, EAST, WEST). The weather API uses 5 regions. **These are NOT the same classification** — MOE zones are administrative groupings, not geographic regions. Some areas appear in multiple MOE zones.

| MOE Zone | Areas |
|----------|-------|
| NORTH | ANG MO KIO, BISHAN, HOUGANG, PUNGGOL, SEMBAWANG, SENG KANG, SERANGOON, TOA PAYOH, WOODLANDS, YISHUN |
| SOUTH | ANG MO KIO, BISHAN, BUKIT MERAH, BUKIT TIMAH, CENTRAL, HOUGANG, KALLANG, NOVENA, QUEENSTOWN, SERANGOON, TOA PAYOH |
| EAST | BEDOK, GEYLANG, HOUGANG, KALLANG, MARINE PARADE, PASIR RIS, PUNGGOL, TAMPINES |
| WEST | BUKIT BATOK, BUKIT PANJANG, BUKIT TIMAH, CHOA CHU KANG, CLEMENTI, JURONG EAST, JURONG WEST, QUEENSTOWN, TENGAH |

### 4.5 Demographics Planning Area -> Weather Area Mapping

| Demographics Area | Weather Area | Match Type |
|-------------------|-------------|------------|
| Ang Mo Kio | Ang Mo Kio | exact |
| Bedok | Bedok | exact |
| Bishan | Bishan | exact |
| Boon Lay | Boon Lay | exact |
| Bukit Batok | Bukit Batok | exact |
| Bukit Merah | Bukit Merah | exact |
| Bukit Panjang | Bukit Panjang | exact |
| Bukit Timah | Bukit Timah | exact |
| Central Water Catchment | Central Water Catchment | exact |
| **Changi Bay** | **Changi** | **close (Bay suffix)** |
| Choa Chu Kang | Choa Chu Kang | exact |
| Clementi | Clementi | exact |
| **Downtown Core** | **City** | **name differs** |
| Geylang | Geylang | exact |
| Hougang | Hougang | exact |
| Jurong East | Jurong East | exact |
| Jurong West | Jurong West | exact |
| Kallang | Kallang | exact |
| Lim Chu Kang | Lim Chu Kang | exact |
| Mandai | Mandai | exact |
| **Marina East** | **City / Kallang** | **no direct match** |
| **Marina South** | **City** | **no direct match** |
| Marine Parade | Marine Parade | exact |
| **Museum** | **City** | **no direct match (central area)** |
| **Newton** | **Novena** | **nearby, no direct match** |
| **North-Eastern Islands** | **Pulau Ubin / Pulau Tekong** | **split across 2 weather areas** |
| Novena | Novena | exact |
| **Orchard** | **Tanglin** | **nearby, no direct match** |
| **Outram** | **City / Bukit Merah** | **boundary area** |
| Pasir Ris | Pasir Ris | exact |
| Paya Lebar | Paya Lebar | exact |
| Pioneer | Pioneer | exact |
| Punggol | Punggol | exact |
| Queenstown | Queenstown | exact |
| **River Valley** | **City / Tanglin** | **boundary area** |
| **Rochor** | **City / Kallang** | **boundary area** |
| Seletar | Seletar | exact |
| Sembawang | Sembawang | exact |
| Sengkang | Sengkang | exact |
| Serangoon | Serangoon | exact |
| **Simpang** | **Seletar / Mandai** | **nearby, no direct match** |
| **Singapore River** | **City** | **no direct match** |
| Southern Islands | Southern Islands | exact |
| **Straits View** | **City** | **no direct match** |
| Sungei Kadut | Sungei Kadut | exact |
| Tampines | Tampines | exact |
| Tanglin | Tanglin | exact |
| Tengah | Tengah | exact |
| Toa Payoh | Toa Payoh | exact |
| Tuas | Tuas | exact |
| Western Islands | Western Islands | exact |
| Western Water Catchment | Western Water Catchment | exact |
| Woodlands | Woodlands | exact |
| Yishun | Yishun | exact |

**Summary**: 41 of 54 demographics areas match weather areas exactly. 13 need mapping (mostly small central-area planning zones that map to "City").

**Weather areas with NO demographics match** (5 areas): Changi (only "Changi Bay" exists), City (maps to Downtown Core + Marina South + Museum + Singapore River + Outram + Rochor + River Valley + Straits View), Jalan Bahar (no planning area), Jurong Island (no planning area), Sentosa (no planning area)

---

## 5. Suggested GraphQL Types

```graphql
# ===== Education =====
type School {
  name: String!
  address: String!
  postalCode: String!
  websiteUrl: String
  telephone: String
  email: String
  nearestMrt: String
  busServices: String
  principal: String
  area: Area                    # Links via dgp_code -> area name
  zone: SchoolZone!             # MOE zone (NORTH/SOUTH/EAST/WEST)
  type: SchoolType!
  nature: SchoolNature!
  session: SchoolSession!
  level: SchoolLevel!
  isSap: Boolean!               # Special Assistance Plan
  isAutonomous: Boolean!
  isGifted: Boolean!            # Gifted Education Programme
  isIp: Boolean!                # Integrated Programme
  motherTongues: [MotherTongue!]!
}

enum SchoolZone { NORTH, SOUTH, EAST, WEST }
enum SchoolType { GOVERNMENT, GOVERNMENT_AIDED, INDEPENDENT, SPECIALISED, SPECIALISED_INDEPENDENT }
enum SchoolNature { COED, BOYS, GIRLS }
enum SchoolSession { SINGLE_SESSION, FULL_DAY }
enum SchoolLevel { PRIMARY, SECONDARY, JUNIOR_COLLEGE, MIXED_LEVEL, CENTRALISED_INSTITUTE }
enum MotherTongue { CHINESE, MALAY, TAMIL }

# ===== Housing =====
type HdbResaleTransaction {
  month: String!                # YYYY-MM
  town: String!                 # Maps to Area
  area: Area                    # Links via town -> area name
  flatType: FlatType!
  block: String!
  streetName: String!
  storeyRange: String!          # e.g., "10 TO 12"
  floorAreaSqm: Float!
  flatModel: String!
  leaseCommenceDate: Int!       # Year
  remainingLease: String!       # e.g., "61 years 04 months"
  resalePrice: Float!           # SGD
}

type HdbPriceSummary {
  town: String!
  area: Area
  averagePrice: Float!
  minPrice: Float!
  maxPrice: Float!
  transactionCount: Int!
  period: String!               # e.g., "2026-01 to 2026-03"
}

enum FlatType { ONE_ROOM, TWO_ROOM, THREE_ROOM, FOUR_ROOM, FIVE_ROOM, EXECUTIVE, MULTI_GENERATION }

# ===== Demographics =====
type PlanningAreaPopulation {
  name: String!                 # Planning area name
  area: Area                    # Links to weather area
  totalPopulation: Int!
  males: Int!
  females: Int!
  ethnicBreakdown: EthnicBreakdown!
  subzones: [SubzonePopulation!]!
}

type SubzonePopulation {
  name: String!
  totalPopulation: Int!
  males: Int!
  females: Int!
  ethnicBreakdown: EthnicBreakdown!
}

type EthnicBreakdown {
  chinese: EthnicGroup!
  malay: EthnicGroup!
  indian: EthnicGroup!
  others: EthnicGroup!
}

type EthnicGroup {
  total: Int!
  males: Int!
  females: Int!
}

# ===== Extend Area type =====
# The Area type (from weather API) can be extended:
extend type Area {
  schools: [School!]!
  schoolCount: Int!
  hdbResaleTransactions(month: String, flatType: FlatType): [HdbResaleTransaction!]!
  hdbPriceSummary(period: String): HdbPriceSummary
  population: PlanningAreaPopulation
}
```

---

## 6. Implementation Notes

### Name Normalization Strategy

All three datasets use slightly different naming conventions. A normalization function should:

1. Convert to title case for comparison
2. Handle special cases:
   - `CENTRAL AREA` / `CENTRAL` -> `City`
   - `KALLANG/WHAMPOA` -> `Kallang`
   - `SENG KANG` -> `Sengkang`
   - `Changi Bay` -> `Changi`
   - Central-area demographics areas (`Downtown Core`, `Outram`, `Rochor`, etc.) -> `City`

### Data Freshness

| Dataset | Update Frequency | Notes |
|---------|-----------------|-------|
| Schools | Updated periodically (possibly annually) | Relatively static |
| HDB Resale | Monthly | New transactions added each month, Jan 2017 onwards |
| Demographics | Census-based | 2020 Census data, next census ~2030 |

### CSV Download Pattern

All three datasets use the same poll-download pattern:
```
GET https://api-open.data.gov.sg/v1/public/api/datasets/{dataset_id}/poll-download
-> Returns JSON with S3 presigned download URL
-> Download CSV from S3 URL (presigned, time-limited)
```

The presigned URLs expire, so they must be fetched fresh each time. The CSVs themselves are the complete dataset (not paginated).
