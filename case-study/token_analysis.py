"""
Token Analysis: REST vs GraphQL for AI Agent Consumption
=========================================================
Measures real token costs using tiktoken against actual Singapore government API responses.
Used to validate claims in "GraphQL as the Execution Layer for AI Agents" (apidays Singapore 2026).
"""

import json
import tiktoken
import os

# Use cl100k_base (GPT-4 / Claude-class tokenizer)
enc = tiktoken.get_encoding("cl100k_base")

CASE_STUDY_DIR = os.path.dirname(os.path.abspath(__file__))

def count_tokens(text: str) -> int:
    return len(enc.encode(text))

def load_json(filename: str) -> dict:
    with open(os.path.join(CASE_STUDY_DIR, filename), "r") as f:
        return json.load(f)

def format_json(data) -> str:
    return json.dumps(data, indent=2)

# ============================================================================
# SCENARIO 1: "Is it safe to go outdoors in Bedok?"
# Agent needs: weather forecast, PSI, PM2.5, UV index for ONE area
# REST: 4 separate API calls, full responses
# GraphQL: 1 query, only requested fields
# ============================================================================

print("=" * 70)
print("SCENARIO 1: Weather + Air Quality for a single area (Bedok)")
print("Question: 'Is it safe to go outdoors in Bedok right now?'")
print("=" * 70)

# --- REST side: 4 full API responses ---
rest_responses = {}
rest_tokens = {}
rest_bytes = {}

for name in ["raw_weather_2h.json", "raw_air_quality_psi.json", "raw_air_quality_pm25.json", "raw_uv_index.json"]:
    data = load_json(name)
    formatted = format_json(data)
    tokens = count_tokens(formatted)
    byte_size = len(formatted.encode("utf-8"))
    label = name.replace("raw_", "").replace(".json", "")
    rest_responses[label] = data
    rest_tokens[label] = tokens
    rest_bytes[label] = byte_size
    print(f"\n  REST {label}:")
    print(f"    Size: {byte_size:,} bytes")
    print(f"    Tokens: {tokens:,}")

total_rest_tokens = sum(rest_tokens.values())
total_rest_bytes = sum(rest_bytes.values())
print(f"\n  REST TOTAL (4 API calls):")
print(f"    Size: {total_rest_bytes:,} bytes")
print(f"    Tokens: {total_rest_tokens:,}")

# --- GraphQL side: exactly what the agent needs ---
# Extract actual data for Bedok from the real responses
weather_data = load_json("raw_weather_2h.json")
psi_data = load_json("raw_air_quality_psi.json")
pm25_data = load_json("raw_air_quality_pm25.json")
uv_data = load_json("raw_uv_index.json")

# Find Bedok's forecast
bedok_forecast = "N/A"
for item in weather_data.get("items", [{}])[0].get("forecasts", []):
    if item.get("area", "").lower() == "bedok":
        bedok_forecast = item.get("forecast", "N/A")
        break

# Get PSI readings (national level, since PSI is by region not area)
psi_readings = {}
if psi_data.get("items"):
    readings = psi_data["items"][0].get("readings", {})
    # Get the east region (Bedok is in the east)
    for metric, regions in readings.items():
        if "east" in regions:
            psi_readings[metric] = regions["east"]

# Get PM2.5 (by region)
pm25_value = None
if pm25_data.get("items"):
    pm25_readings = pm25_data["items"][0].get("readings", {})
    if "pm25_one_hourly" in pm25_readings:
        pm25_value = pm25_readings["pm25_one_hourly"].get("east")

# Get UV index
uv_value = None
if uv_data.get("items"):
    uv_records = uv_data["items"][0].get("index", [])
    if uv_records:
        uv_value = uv_records[-1].get("value")  # latest reading

# Compute derived fields (what the GraphQL schema would compute)
psi_24h = psi_readings.get("psi_twenty_four_hourly", 0)
if psi_24h <= 50:
    hazard_level = "GOOD"
elif psi_24h <= 100:
    hazard_level = "MODERATE"
elif psi_24h <= 200:
    hazard_level = "UNHEALTHY"
elif psi_24h <= 300:
    hazard_level = "VERY_UNHEALTHY"
else:
    hazard_level = "HAZARDOUS"

outdoor_safe = (psi_24h < 100) and (uv_value is not None and uv_value < 8)

uv_cat = "N/A"
if uv_value is not None:
    if uv_value <= 2:
        uv_cat = "LOW"
    elif uv_value <= 5:
        uv_cat = "MODERATE"
    elif uv_value <= 7:
        uv_cat = "HIGH"
    elif uv_value <= 10:
        uv_cat = "VERY_HIGH"
    else:
        uv_cat = "EXTREME"

# Determine dominant pollutant
dominant = "pm25"
if psi_readings:
    max_val = 0
    for metric, val in psi_readings.items():
        if metric != "psi_twenty_four_hourly" and val > max_val:
            max_val = val
            dominant = metric

# Build the GraphQL response (what the agent actually gets)
graphql_response = {
    "data": {
        "areaByName": {
            "name": "Bedok",
            "forecast": bedok_forecast,
            "hazardLevel": hazard_level,
            "outdoorActivitySafe": outdoor_safe,
            "region": {
                "name": "east",
                "airQuality": {
                    "psi": psi_24h,
                    "pm25": pm25_value,
                    "dominantPollutant": dominant,
                    "uvIndex": uv_value,
                    "uvCategory": uv_cat
                }
            }
        }
    }
}

graphql_formatted = format_json(graphql_response)
graphql_tokens = count_tokens(graphql_formatted)
graphql_bytes = len(graphql_formatted.encode("utf-8"))

# Also count the query itself (agent sends this)
graphql_query = """query {
  areaByName(name: "Bedok") {
    forecast
    hazardLevel
    outdoorActivitySafe
    region {
      airQuality {
        psi
        pm25
        dominantPollutant
        uvIndex
        uvCategory
      }
    }
  }
}"""
query_tokens = count_tokens(graphql_query)

print(f"\n  GraphQL RESPONSE:")
print(f"    Size: {graphql_bytes:,} bytes")
print(f"    Tokens: {graphql_tokens:,}")
print(f"    Query tokens (agent sends): {query_tokens}")
print(f"\n  GraphQL response content:")
print(f"    {graphql_formatted}")

reduction_pct = ((total_rest_tokens - graphql_tokens) / total_rest_tokens) * 100
print(f"\n  === RESULT ===")
print(f"  REST:    {total_rest_tokens:,} tokens across 4 API calls ({total_rest_bytes:,} bytes)")
print(f"  GraphQL: {graphql_tokens:,} tokens in 1 query ({graphql_bytes:,} bytes)")
print(f"  Reduction: {reduction_pct:.1f}%")
print(f"  Ratio: {total_rest_tokens / graphql_tokens:.0f}x fewer tokens")


# ============================================================================
# SCENARIO 2: Taxi Availability
# Agent needs: "How many taxis are near Bedok?" → single integer
# REST: Full GeoJSON MultiPoint blob
# GraphQL: One number
# ============================================================================

print("\n" + "=" * 70)
print("SCENARIO 2: Taxi Availability")
print("Question: 'How many taxis are available near Bedok?'")
print("=" * 70)

taxi_data = load_json("raw_taxi.json")
taxi_formatted = format_json(taxi_data)
taxi_tokens = count_tokens(taxi_formatted)
taxi_bytes = len(taxi_formatted.encode("utf-8"))
num_taxis = len(taxi_data["features"][0]["geometry"]["coordinates"])

print(f"\n  REST response:")
print(f"    Size: {taxi_bytes:,} bytes")
print(f"    Tokens: {taxi_tokens:,}")
print(f"    Contains: {num_taxis:,} GPS coordinate pairs")

# GraphQL: just the count near Bedok
# Bedok coordinates: ~1.3236, ~103.9273, 3km radius
import math
bedok_lat, bedok_lng = 1.3236, 103.9273
radius_km = 3.0

def haversine(lat1, lng1, lat2, lng2):
    R = 6371
    dlat = math.radians(lat2 - lat1)
    dlng = math.radians(lng2 - lng1)
    a = math.sin(dlat/2)**2 + math.cos(math.radians(lat1)) * math.cos(math.radians(lat2)) * math.sin(dlng/2)**2
    return R * 2 * math.asin(math.sqrt(a))

nearby_count = 0
for coord in taxi_data["features"][0]["geometry"]["coordinates"]:
    lng, lat = coord[0], coord[1]
    if haversine(bedok_lat, bedok_lng, lat, lng) <= radius_km:
        nearby_count += 1

graphql_taxi_response = {
    "data": {
        "areaByName": {
            "name": "Bedok",
            "nearbyTaxis": nearby_count
        }
    }
}

taxi_gql_formatted = format_json(graphql_taxi_response)
taxi_gql_tokens = count_tokens(taxi_gql_formatted)
taxi_gql_bytes = len(taxi_gql_formatted.encode("utf-8"))

taxi_reduction = ((taxi_tokens - taxi_gql_tokens) / taxi_tokens) * 100

print(f"\n  GraphQL response:")
print(f"    Size: {taxi_gql_bytes:,} bytes")
print(f"    Tokens: {taxi_gql_tokens:,}")
print(f"    Content: nearbyTaxis = {nearby_count}")
print(f"    {taxi_gql_formatted}")

print(f"\n  === RESULT ===")
print(f"  REST:    {taxi_tokens:,} tokens ({taxi_bytes:,} bytes) — {num_taxis} coordinates")
print(f"  GraphQL: {taxi_gql_tokens:,} tokens ({taxi_gql_bytes:,} bytes) — 1 integer")
print(f"  Reduction: {taxi_reduction:.1f}%")
print(f"  Ratio: {taxi_tokens / taxi_gql_tokens:.0f}x fewer tokens")


# ============================================================================
# SCENARIO 3: Combined query (the "wow query")
# Agent asks everything about Bedok in one GraphQL query
# vs. making all 5 REST calls
# ============================================================================

print("\n" + "=" * 70)
print("SCENARIO 3: Combined Query — Everything about Bedok")
print("All weather + air quality + taxis in ONE query vs 5 REST calls")
print("=" * 70)

total_rest_all = total_rest_tokens + taxi_tokens
total_rest_bytes_all = total_rest_bytes + taxi_bytes

combined_graphql = {
    "data": {
        "areaByName": {
            "name": "Bedok",
            "forecast": bedok_forecast,
            "hazardLevel": hazard_level,
            "outdoorActivitySafe": outdoor_safe,
            "nearbyTaxis": nearby_count,
            "region": {
                "name": "east",
                "airQuality": {
                    "psi": psi_24h,
                    "pm25": pm25_value,
                    "dominantPollutant": dominant,
                    "uvIndex": uv_value,
                    "uvCategory": uv_cat
                }
            }
        }
    }
}

combined_formatted = format_json(combined_graphql)
combined_tokens = count_tokens(combined_formatted)
combined_bytes = len(combined_formatted.encode("utf-8"))
combined_reduction = ((total_rest_all - combined_tokens) / total_rest_all) * 100

print(f"\n  REST TOTAL (5 API calls): {total_rest_all:,} tokens ({total_rest_bytes_all:,} bytes)")
print(f"  GraphQL (1 query):        {combined_tokens:,} tokens ({combined_bytes:,} bytes)")
print(f"  Reduction: {combined_reduction:.1f}%")
print(f"  Ratio: {total_rest_all / combined_tokens:.0f}x fewer tokens")
print(f"\n  GraphQL response:")
print(f"  {combined_formatted}")


# ============================================================================
# SCENARIO 4: Cost projection at scale
# ============================================================================

print("\n" + "=" * 70)
print("SCENARIO 4: Cost Projection at Scale")
print("=" * 70)

# Claude pricing: $3/MTok input, $15/MTok output (Sonnet 4)
# GPT-4o: $2.50/MTok input, $10/MTok output
calls_per_day = 10000
days_per_month = 30

rest_tokens_month = total_rest_all * calls_per_day * days_per_month
gql_tokens_month = combined_tokens * calls_per_day * days_per_month

# Using Claude Sonnet 4 pricing as reference ($3/MTok input)
price_per_mtok = 3.0
rest_cost_month = (rest_tokens_month / 1_000_000) * price_per_mtok
gql_cost_month = (gql_tokens_month / 1_000_000) * price_per_mtok
savings_month = rest_cost_month - gql_cost_month

print(f"\n  At {calls_per_day:,} agent calls/day ({calls_per_day * days_per_month:,}/month):")
print(f"  REST input tokens/month:    {rest_tokens_month:>15,}")
print(f"  GraphQL input tokens/month: {gql_tokens_month:>15,}")
print(f"  Token savings/month:        {rest_tokens_month - gql_tokens_month:>15,}")
print(f"\n  At ${price_per_mtok}/MTok (Claude Sonnet input pricing):")
print(f"  REST cost/month:    ${rest_cost_month:>10,.2f}")
print(f"  GraphQL cost/month: ${gql_cost_month:>10,.2f}")
print(f"  Monthly savings:    ${savings_month:>10,.2f}")
print(f"  Annual savings:     ${savings_month * 12:>10,.2f}")


# ============================================================================
# SUMMARY TABLE
# ============================================================================

print("\n" + "=" * 70)
print("SUMMARY TABLE")
print("=" * 70)
print(f"\n{'Scenario':<45} {'REST':>10} {'GraphQL':>10} {'Reduction':>10}")
print("-" * 75)
print(f"{'Sc.1: Weather+AQ (tokens)':<45} {total_rest_tokens:>10,} {graphql_tokens:>10,} {reduction_pct:>9.1f}%")
print(f"{'Sc.1: Weather+AQ (bytes)':<45} {total_rest_bytes:>10,} {graphql_bytes:>10,} {((total_rest_bytes-graphql_bytes)/total_rest_bytes*100):>9.1f}%")
print(f"{'Sc.2: Taxi (tokens)':<45} {taxi_tokens:>10,} {taxi_gql_tokens:>10,} {taxi_reduction:>9.1f}%")
print(f"{'Sc.2: Taxi (bytes)':<45} {taxi_bytes:>10,} {taxi_gql_bytes:>10,} {((taxi_bytes-taxi_gql_bytes)/taxi_bytes*100):>9.1f}%")
print(f"{'Sc.3: Combined (tokens)':<45} {total_rest_all:>10,} {combined_tokens:>10,} {combined_reduction:>9.1f}%")
print(f"{'Sc.3: Combined (bytes)':<45} {total_rest_bytes_all:>10,} {combined_bytes:>10,} {((total_rest_bytes_all-combined_bytes)/total_rest_bytes_all*100):>9.1f}%")

# Save results as JSON for the case study
results = {
    "metadata": {
        "tokenizer": "cl100k_base (tiktoken)",
        "model_class": "GPT-4 / Claude (approximate)",
        "data_source": "data.gov.sg real-time APIs",
        "timestamp": "2026-04-12",
        "note": "Token counts use cl100k_base encoding. Actual counts vary by model tokenizer."
    },
    "scenario_1_weather_air_quality": {
        "description": "Weather + Air Quality for Bedok",
        "rest": {
            "api_calls": 4,
            "total_bytes": total_rest_bytes,
            "total_tokens": total_rest_tokens,
            "breakdown": {k: {"bytes": rest_bytes[k], "tokens": rest_tokens[k]} for k in rest_tokens}
        },
        "graphql": {
            "api_calls": 1,
            "total_bytes": graphql_bytes,
            "total_tokens": graphql_tokens,
            "query_tokens": query_tokens
        },
        "reduction_percent": round(reduction_pct, 1),
        "ratio": f"{total_rest_tokens / graphql_tokens:.0f}x"
    },
    "scenario_2_taxi": {
        "description": "Taxi availability near Bedok",
        "rest": {
            "api_calls": 1,
            "total_bytes": taxi_bytes,
            "total_tokens": taxi_tokens,
            "coordinate_count": num_taxis
        },
        "graphql": {
            "api_calls": 1,
            "total_bytes": taxi_gql_bytes,
            "total_tokens": taxi_gql_tokens,
            "nearby_taxis": nearby_count
        },
        "reduction_percent": round(taxi_reduction, 1),
        "ratio": f"{taxi_tokens / taxi_gql_tokens:.0f}x"
    },
    "scenario_3_combined": {
        "description": "All data for Bedok in one query",
        "rest": {
            "api_calls": 5,
            "total_bytes": total_rest_bytes_all,
            "total_tokens": total_rest_all
        },
        "graphql": {
            "api_calls": 1,
            "total_bytes": combined_bytes,
            "total_tokens": combined_tokens
        },
        "reduction_percent": round(combined_reduction, 1),
        "ratio": f"{total_rest_all / combined_tokens:.0f}x"
    },
    "scenario_4_cost": {
        "description": "Cost projection at 10,000 calls/day",
        "calls_per_day": calls_per_day,
        "rest_cost_monthly_usd": round(rest_cost_month, 2),
        "graphql_cost_monthly_usd": round(gql_cost_month, 2),
        "monthly_savings_usd": round(savings_month, 2),
        "annual_savings_usd": round(savings_month * 12, 2)
    }
}

with open(os.path.join(CASE_STUDY_DIR, "results.json"), "w") as f:
    json.dump(results, f, indent=2)

print("\n\nResults saved to case-study/results.json")
