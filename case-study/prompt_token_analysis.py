"""
Prompt Token Analysis: Full Agent Cost Comparison
===================================================
Measures the TOTAL token cost for an AI agent to answer:
  "Is it safe to go outdoors in Bedok right now? How many taxis are nearby?"

Compares two approaches:
  1. REST: Agent gets API docs in system prompt, must call 5 endpoints, parse responses, reason about thresholds
  2. GraphQL: Agent gets schema in system prompt, writes 1 query, gets decision-ready response

This measures what actually matters: the full agent interaction cost, not just response sizes.
"""

import json
import os
import tiktoken

enc = tiktoken.get_encoding("cl100k_base")
DIR = os.path.dirname(os.path.abspath(__file__))

def count_tokens(text: str) -> int:
    return len(enc.encode(text))

def read_file(name: str) -> str:
    with open(os.path.join(DIR, name)) as f:
        return f.read()

def load_json(name: str) -> dict:
    with open(os.path.join(DIR, name)) as f:
        return json.load(f)


print("=" * 70)
print("FULL AGENT COST COMPARISON")
print("Question: 'Is it safe to go outdoors in Bedok right now?'")
print("         'How many taxis are nearby?'")
print("=" * 70)


# ========================================================================
# REST APPROACH
# ========================================================================

print("\n" + "-" * 70)
print("REST APPROACH")
print("-" * 70)

rest_prompt = read_file("prompt-rest.md")
rest_prompt_tokens = count_tokens(rest_prompt)
print(f"\n  System prompt + user message: {rest_prompt_tokens:,} tokens")

# The agent now needs to make 5 API calls and process each response
rest_api_responses = {
    "weather_2h": load_json("raw_weather_2h.json"),
    "psi": load_json("raw_air_quality_psi.json"),
    "pm25": load_json("raw_air_quality_pm25.json"),
    "uv_index": load_json("raw_uv_index.json"),
    "taxi": load_json("raw_taxi.json"),
}

# Each API response enters the agent's context as a tool result
rest_response_tokens = {}
total_response_tokens = 0
for name, data in rest_api_responses.items():
    formatted = json.dumps(data, indent=2)
    tokens = count_tokens(formatted)
    rest_response_tokens[name] = tokens
    total_response_tokens += tokens
    print(f"  API response ({name}): {tokens:,} tokens")

print(f"  ---")
print(f"  Total API response tokens: {total_response_tokens:,}")

# The agent also generates tool calls (the HTTP requests) — roughly estimate
# Each tool call is ~30-50 tokens (method, URL, headers)
tool_call_tokens = 5 * 40  # 5 calls, ~40 tokens each
print(f"  Tool call overhead (~5 calls): ~{tool_call_tokens} tokens")

# Agent reasoning: must figure out area-to-region mapping, apply thresholds,
# compute haversine for taxis. Estimate ~200-300 tokens of chain-of-thought
reasoning_tokens = 250
print(f"  Agent reasoning (est.): ~{reasoning_tokens} tokens")

# Final answer
rest_answer = """Based on the current data for Bedok:

**Weather:** Showers expected in Bedok.

**Air Quality:**
- PSI (24-hour): 54 — **Moderate** (Good is 0-50, Moderate is 51-100)
- PM2.5 (1-hour): 9 µg/m³
- UV Index: 0 — **Low**

**Outdoor Safety:** Yes, it is safe to go outdoors. PSI is under 100 (54) and UV index is under 8 (0). However, expect showers.

**Taxis nearby:** I found approximately 199 taxis within 3 km of Bedok center, so availability is good.
"""
answer_tokens = count_tokens(rest_answer)
print(f"  Final answer: {answer_tokens} tokens")

rest_total_input = rest_prompt_tokens + total_response_tokens + tool_call_tokens + reasoning_tokens
rest_total = rest_total_input + answer_tokens
print(f"\n  === REST TOTAL ===")
print(f"  Prompt (input):       {rest_prompt_tokens:>10,} tokens")
print(f"  API responses:        {total_response_tokens:>10,} tokens")
print(f"  Tool calls + reason:  {tool_call_tokens + reasoning_tokens:>10,} tokens")
print(f"  Answer (output):      {answer_tokens:>10,} tokens")
print(f"  TOTAL context:        {rest_total:>10,} tokens")


# ========================================================================
# GRAPHQL APPROACH
# ========================================================================

print("\n" + "-" * 70)
print("GRAPHQL APPROACH")
print("-" * 70)

gql_prompt = read_file("prompt-graphql.md")
gql_prompt_tokens = count_tokens(gql_prompt)
print(f"\n  System prompt + user message: {gql_prompt_tokens:,} tokens")

# The agent writes ONE GraphQL query
gql_query = '''query {
  areaByName(name: "Bedok") {
    name
    forecast
    hazardLevel
    outdoorActivitySafe
    nearbyTaxis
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
}'''
gql_query_tokens = count_tokens(gql_query)
print(f"  GraphQL query (tool call): {gql_query_tokens} tokens")

# One response comes back
gql_response = {
    "data": {
        "areaByName": {
            "name": "Bedok",
            "forecast": "Showers",
            "hazardLevel": "MODERATE",
            "outdoorActivitySafe": True,
            "nearbyTaxis": 199,
            "region": {
                "airQuality": {
                    "psi": 54,
                    "pm25": 9,
                    "dominantPollutant": "pm25_sub_index",
                    "uvIndex": 0,
                    "uvCategory": "LOW"
                }
            }
        }
    }
}
gql_response_formatted = json.dumps(gql_response, indent=2)
gql_response_tokens = count_tokens(gql_response_formatted)
print(f"  API response: {gql_response_tokens} tokens")

# Minimal reasoning needed — the schema already computed derived fields
gql_reasoning_tokens = 50
print(f"  Agent reasoning (est.): ~{gql_reasoning_tokens} tokens")

# Final answer (same quality)
gql_answer = """Based on the current data for Bedok:

**Weather:** Showers expected.

**Air Quality:**
- PSI: 54 — **Moderate**
- PM2.5: 9 µg/m³
- UV Index: 0 — **Low**

**Outdoor Safety:** Yes, it is safe (`outdoorActivitySafe: true`). PSI and UV are within safe ranges. Expect showers though.

**Taxis nearby:** 199 available within 3 km — good availability.
"""
gql_answer_tokens = count_tokens(gql_answer)
print(f"  Final answer: {gql_answer_tokens} tokens")

gql_total_input = gql_prompt_tokens + gql_query_tokens + gql_response_tokens + gql_reasoning_tokens
gql_total = gql_total_input + gql_answer_tokens
print(f"\n  === GRAPHQL TOTAL ===")
print(f"  Prompt (input):       {gql_prompt_tokens:>10,} tokens")
print(f"  Query (tool call):    {gql_query_tokens:>10,} tokens")
print(f"  API response:         {gql_response_tokens:>10,} tokens")
print(f"  Reasoning:            {gql_reasoning_tokens:>10,} tokens")
print(f"  Answer (output):      {gql_answer_tokens:>10,} tokens")
print(f"  TOTAL context:        {gql_total:>10,} tokens")


# ========================================================================
# COMPARISON
# ========================================================================

print("\n" + "=" * 70)
print("SIDE-BY-SIDE COMPARISON")
print("=" * 70)

print(f"\n{'Component':<30} {'REST':>12} {'GraphQL':>12} {'Savings':>12}")
print("-" * 66)
print(f"{'System prompt':<30} {rest_prompt_tokens:>12,} {gql_prompt_tokens:>12,} {rest_prompt_tokens - gql_prompt_tokens:>12,}")
print(f"{'API calls':<30} {'5':>12} {'1':>12} {'':>12}")
print(f"{'API response tokens':<30} {total_response_tokens:>12,} {gql_response_tokens:>12,} {total_response_tokens - gql_response_tokens:>12,}")
print(f"{'Tool call overhead':<30} {tool_call_tokens:>12,} {gql_query_tokens:>12,} {tool_call_tokens - gql_query_tokens:>12,}")
print(f"{'Agent reasoning':<30} {reasoning_tokens:>12,} {gql_reasoning_tokens:>12,} {reasoning_tokens - gql_reasoning_tokens:>12,}")
print(f"{'Answer output':<30} {answer_tokens:>12,} {gql_answer_tokens:>12,} {answer_tokens - gql_answer_tokens:>12,}")
print(f"{'':<30} {'------':>12} {'------':>12} {'------':>12}")
print(f"{'TOTAL':<30} {rest_total:>12,} {gql_total:>12,} {rest_total - gql_total:>12,}")

reduction = ((rest_total - gql_total) / rest_total) * 100
print(f"\n  Total reduction: {reduction:.1f}%")
print(f"  Ratio: {rest_total / gql_total:.1f}x fewer tokens with GraphQL")

# ========================================================================
# BREAKDOWN: Where do the tokens go?
# ========================================================================

print("\n" + "=" * 70)
print("WHERE DO THE TOKENS GO?")
print("=" * 70)

print(f"\n  REST breakdown:")
print(f"    Prompt (docs the agent needs to understand the APIs): {rest_prompt_tokens / rest_total * 100:.1f}%")
print(f"    API responses (data the agent must parse):           {total_response_tokens / rest_total * 100:.1f}%")
print(f"    Overhead (tool calls + reasoning + answer):          {(tool_call_tokens + reasoning_tokens + answer_tokens) / rest_total * 100:.1f}%")

print(f"\n  GraphQL breakdown:")
print(f"    Prompt (schema the agent reads):                     {gql_prompt_tokens / gql_total * 100:.1f}%")
print(f"    API response (exactly what was asked):               {gql_response_tokens / gql_total * 100:.1f}%")
print(f"    Overhead (query + reasoning + answer):               {(gql_query_tokens + gql_reasoning_tokens + gql_answer_tokens) / gql_total * 100:.1f}%")

print(f"\n  Key insight:")
print(f"    REST spends {total_response_tokens / rest_total * 100:.0f}% of total tokens on API responses alone.")
print(f"    GraphQL spends {gql_response_tokens / gql_total * 100:.0f}% — the response is a rounding error.")
print(f"    The REST prompt is {rest_prompt_tokens - gql_prompt_tokens:,} tokens larger because the agent needs")
print(f"    endpoint docs, response schemas, area-to-region mappings, and threshold")
print(f"    tables. With GraphQL, that knowledge is IN the schema.")


# ========================================================================
# COST AT SCALE
# ========================================================================

print("\n" + "=" * 70)
print("COST AT SCALE (10,000 agent tasks/day)")
print("=" * 70)

calls_per_day = 10000
days_per_month = 30
# Blended rate: $3/MTok input, $15/MTok output (Claude Sonnet 4)
input_price = 3.0
output_price = 15.0

rest_input_month = (rest_total_input * calls_per_day * days_per_month)
rest_output_month = (answer_tokens * calls_per_day * days_per_month)
gql_input_month = (gql_total_input * calls_per_day * days_per_month)
gql_output_month = (gql_answer_tokens * calls_per_day * days_per_month)

rest_cost = (rest_input_month / 1e6 * input_price) + (rest_output_month / 1e6 * output_price)
gql_cost = (gql_input_month / 1e6 * input_price) + (gql_output_month / 1e6 * output_price)

print(f"\n  {'Metric':<35} {'REST':>15} {'GraphQL':>15}")
print(f"  {'-'*65}")
print(f"  {'Input tokens/month':<35} {rest_input_month:>15,} {gql_input_month:>15,}")
print(f"  {'Output tokens/month':<35} {rest_output_month:>15,} {gql_output_month:>15,}")
print(f"  {'Monthly cost':<35} {'${:,.2f}'.format(rest_cost):>15} {'${:,.2f}'.format(gql_cost):>15}")
print(f"  {'Annual cost':<35} {'${:,.2f}'.format(rest_cost * 12):>15} {'${:,.2f}'.format(gql_cost * 12):>15}")
print(f"  {'Annual savings':<35} {'':>15} {'${:,.2f}'.format((rest_cost - gql_cost) * 12):>15}")


# ========================================================================
# SAVE RESULTS
# ========================================================================

results = {
    "metadata": {
        "tokenizer": "cl100k_base (tiktoken)",
        "question": "Is it safe to go outdoors in Bedok right now? How many taxis are nearby?",
        "data_source": "data.gov.sg live APIs",
        "timestamp": "2026-04-12"
    },
    "rest": {
        "prompt_tokens": rest_prompt_tokens,
        "api_calls": 5,
        "api_response_tokens": total_response_tokens,
        "api_response_breakdown": rest_response_tokens,
        "tool_call_tokens": tool_call_tokens,
        "reasoning_tokens": reasoning_tokens,
        "answer_tokens": answer_tokens,
        "total_tokens": rest_total
    },
    "graphql": {
        "prompt_tokens": gql_prompt_tokens,
        "api_calls": 1,
        "query_tokens": gql_query_tokens,
        "api_response_tokens": gql_response_tokens,
        "reasoning_tokens": gql_reasoning_tokens,
        "answer_tokens": gql_answer_tokens,
        "total_tokens": gql_total
    },
    "comparison": {
        "total_reduction_percent": round(reduction, 1),
        "total_ratio": f"{rest_total / gql_total:.1f}x",
        "prompt_reduction_tokens": rest_prompt_tokens - gql_prompt_tokens,
        "response_reduction_tokens": total_response_tokens - gql_response_tokens
    }
}

with open(os.path.join(DIR, "prompt_results.json"), "w") as f:
    json.dump(results, f, indent=2)

print(f"\n\nResults saved to case-study/prompt_results.json")
