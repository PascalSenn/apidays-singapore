#!/bin/bash
# Run agents via Claude Code and compare token usage with full conversation traces.
#
# Usage:
#   ./case-study/run.sh rest           # REST only (no gateway needed)
#   ./case-study/run.sh graphql        # GraphQL with schema in prompt (needs gateway)
#   ./case-study/run.sh graphql-file   # GraphQL with schema as file (needs gateway)
#   ./case-study/run.sh graphql-mcp    # GraphQL with MCP introspection (needs gateway + MCP)
#   ./case-study/run.sh all            # run all + comparison
#
# Each run produces:
#   *_trace.jsonl   — full conversation (every tool call, tool result, response)
#   *_results.json  — final result with token usage

set -uo pipefail
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
PROJECT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"

# Run claude and capture both the stream trace and final result
run_claude() {
  local trace_file="$1"
  local result_file="$2"
  shift 2
  # remaining args are passed to claude

  # Stream JSON gives us the full conversation; last line with type=result is the summary
  echo "  Running claude..."
  claude \
    --bare \
    --permission-mode bypassPermissions \
    --model claude-sonnet-4-20250514 \
    --output-format stream-json \
    --verbose \
    "$@" \
    > "$trace_file" 2>"${trace_file%.jsonl}_stderr.log"

  local exit_code=$?
  if [ $exit_code -ne 0 ]; then
    echo "  claude exited with code $exit_code. Stderr:"
    cat "${trace_file%.jsonl}_stderr.log"
    return 1
  fi

  # Extract the final result line
  grep '"type":"result"' "$trace_file" | tail -1 > "$result_file" 2>/dev/null || \
  python3 -c "
import json
for line in open('$trace_file'):
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result':
            json.dump(d, open('$result_file', 'w'), indent=2)
    except: pass
"
}

print_trace() {
  local file="$1"
  python3 << PYEOF
import json

try:
    import tiktoken
    enc = tiktoken.get_encoding("cl100k_base")
    count = lambda s: len(enc.encode(s))
    unit = "tok"
except ImportError:
    count = lambda s: len(s) // 4  # rough estimate: ~4 chars per token
    unit = "~tok"

print()
print("  --- Conversation Trace ---")
turn = 0
for line in open('$file'):
    line = line.strip()
    if not line: continue
    try:
        d = json.loads(line)
    except:
        continue
    t = d.get('type','')

    if t == 'assistant':
        turn += 1
        msg = d.get('message', {})
        usage = msg.get('usage', {})
        inp = usage.get('input_tokens',0)
        cr = usage.get('cache_read_input_tokens',0)
        cc = usage.get('cache_creation_input_tokens',0)
        out = usage.get('output_tokens',0)

        print(f"  Turn {turn}  (context: new={inp:,} cache_r={cr:,} cache_w={cc:,} | out={out:,})")

        for block in msg.get('content', []):
            bt = block.get('type')
            if bt == 'text':
                txt = block['text']
                toks = count(txt)
                preview = txt.replace('\n', ' ').strip()[:140]
                print(f"    RESPONSE ({toks:,} {unit}): {preview}")
            elif bt == 'tool_use':
                name = block['name']
                inp_json = json.dumps(block['input'])
                toks = count(inp_json)
                preview = inp_json.replace('\n',' ')[:140]
                print(f"    TOOL CALL -> {name} ({toks:,} {unit}): {preview}")
        print()

    elif t == 'user':
        for block in d.get('message', {}).get('content', []):
            bt = block.get('type')
            if bt == 'tool_result':
                content = block.get('content', '')
                if isinstance(content, list):
                    content = ' '.join(b.get('text','') for b in content if b.get('type') == 'text')
                content_str = str(content)
                toks = count(content_str)
                preview = content_str.replace('\n',' ').strip()[:140]
                print(f"    TOOL RESULT <- ({toks:,} {unit}): {preview}")
                print()
PYEOF
}

print_usage() {
  local file="$1"
  python3 << PYEOF
import json

# Handle both single-line result and pretty-printed JSON
try:
    d = json.load(open('$file'))
except:
    for line in open('$file'):
        try:
            d = json.loads(line.strip())
            if d.get('type') == 'result': break
        except: continue

u = d['usage']

new_input    = u.get('input_tokens', 0)
cache_create = u.get('cache_creation_input_tokens', 0)
cache_read   = u.get('cache_read_input_tokens', 0)
output       = u.get('output_tokens', 0)
total_input  = new_input + cache_create + cache_read

print()
print(f"  --- Token Summary ---")
print(f"  New input:       {new_input:>10,}  (your prompt + tool results)")
print(f"  Cache creation:  {cache_create:>10,}  (system prompt, first seen)")
print(f"  Cache read:      {cache_read:>10,}  (system prompt, reused)")
print(f"  Output:          {output:>10,}  (model response + tool calls)")
print(f"  Total:           {total_input + output:>10,}")
print(f"  Cost:            \${d['total_cost_usd']:.4f}")
print(f"  Turns:           {d['num_turns']}")
print(f"  Duration:        {d['duration_ms']/1000:.1f}s")
print()

iterations = u.get('iterations', [])
if iterations:
    print(f"  --- Per-Turn Token Table ---")
    print(f"  {'Turn':<6} {'Type':<10} {'New In':>8} {'Cache-R':>9} {'Cache-W':>9} {'Output':>8}")
    print(f"  {'-'*51}")
    for i, it in enumerate(iterations):
        tp = it.get('type', '?')
        ni = it.get('input_tokens', 0)
        cr = it.get('cache_read_input_tokens', 0)
        cc = it.get('cache_creation_input_tokens', 0)
        ot = it.get('output_tokens', 0)
        print(f"  {i+1:<6} {tp:<10} {ni:>8,} {cr:>9,} {cc:>9,} {ot:>8,}")
    print()

mu = d.get('modelUsage', {})
if mu:
    for model, info in mu.items():
        print(f"  Model: {model}")
PYEOF
}

check_gateway() {
  if ! curl -s -o /dev/null -w "%{http_code}" http://localhost:5110/graphql \
       -H "Content-Type: application/json" \
       -d '{"query":"{ __typename }"}' 2>/dev/null | grep -q "200"; then
    echo "ERROR: Gateway not reachable at localhost:5110/graphql"
    echo "Start it first:  cd src/AppHost && dotnet run"
    return 1
  fi
}

run_rest() {
  echo "========================================"
  echo "REST AGENT — fetches OpenAPI from gateway"
  echo "========================================"
  check_gateway || return 1
  cd "$SCRIPT_DIR"
  run_claude rest_trace.jsonl rest_agent_results.json \
    -p "$(cat prompt-rest.md)"

  echo ""
  echo "Answer:"
  python3 -c "
for line in open('rest_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace rest_trace.jsonl
  print_usage rest_agent_results.json
}

run_rest_minimal() {
  echo "========================================"
  echo "REST AGENT — hand-picked docs in prompt"
  echo "========================================"
  check_gateway || return 1
  cd "$SCRIPT_DIR"
  run_claude rest_minimal_trace.jsonl rest_minimal_agent_results.json \
    -p "$(cat prompt-rest-minimal.md)"

  echo ""
  echo "Answer:"
  python3 -c "
for line in open('rest_minimal_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace rest_minimal_trace.jsonl
  print_usage rest_minimal_agent_results.json
}

run_graphql() {
  echo "========================================"
  echo "GRAPHQL AGENT — schema in prompt"
  echo "========================================"
  check_gateway || return 1
  cd "$SCRIPT_DIR"
  run_claude graphql_trace.jsonl graphql_agent_results.json \
    -p "$(cat prompt-graphql.md)"

  echo ""
  echo "Answer:"
  python3 -c "
for line in open('graphql_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace graphql_trace.jsonl
  print_usage graphql_agent_results.json
}

run_rest_full() {
  echo "========================================"
  echo "REST AGENT — full OpenAPI (75 endpoints, grep)"
  echo "========================================"
  check_gateway || return 1
  cd "$PROJECT_DIR"
  run_claude case-study/rest_full_trace.jsonl case-study/rest_full_agent_results.json \
    -p "$(cat case-study/prompt-rest-full.md)"

  cd "$SCRIPT_DIR"
  echo ""
  echo "Answer:"
  python3 -c "
for line in open('rest_full_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace rest_full_trace.jsonl
  print_usage rest_full_agent_results.json
}

run_rest_full_embedded() {
  echo "========================================"
  echo "REST AGENT — full OpenAPI embedded in prompt"
  echo "========================================"
  check_gateway || return 1
  cd "$SCRIPT_DIR"

  # Build prompt with OpenAPI spec inlined
  local prompt
  prompt=$(sed "s|{{OPENAPI}}|$(cat openapi-defition-full.json)|" prompt-rest-full-embedded.md)

  run_claude rest_full_embedded_trace.jsonl rest_full_embedded_agent_results.json \
    -p "$prompt"

  echo ""
  echo "Answer:"
  python3 -c "
for line in open('rest_full_embedded_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace rest_full_embedded_trace.jsonl
  print_usage rest_full_embedded_agent_results.json
}

run_graphql_full_embedded() {
  echo "========================================"
  echo "GRAPHQL AGENT — full schema embedded in prompt"
  echo "========================================"
  check_gateway || return 1
  cd "$SCRIPT_DIR"

  # Build prompt with schema inlined
  local prompt
  prompt=$(sed "s|{{SCHEMA}}|$(cat full-schema.graphql)|" prompt-graphql-full-embedded.md)

  run_claude graphql_full_embedded_trace.jsonl graphql_full_embedded_agent_results.json \
    -p "$prompt"

  echo ""
  echo "Answer:"
  python3 -c "
for line in open('graphql_full_embedded_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace graphql_full_embedded_trace.jsonl
  print_usage graphql_full_embedded_agent_results.json
}

run_graphql_full() {
  echo "========================================"
  echo "GRAPHQL AGENT — full schema (78 types, grep)"
  echo "========================================"
  check_gateway || return 1
  cd "$PROJECT_DIR"
  run_claude case-study/graphql_full_trace.jsonl case-study/graphql_full_agent_results.json \
    -p "$(cat case-study/prompt-graphql-full.md)"

  cd "$SCRIPT_DIR"
  echo ""
  echo "Answer:"
  python3 -c "
for line in open('graphql_full_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace graphql_full_trace.jsonl
  print_usage graphql_full_agent_results.json
}

run_graphql_file() {
  echo "========================================"
  echo "GRAPHQL AGENT — schema as file (grep)"
  echo "========================================"
  check_gateway || return 1
  cd "$PROJECT_DIR"
  run_claude case-study/graphql_file_trace.jsonl case-study/graphql_file_agent_results.json \
    -p "$(cat case-study/prompt-graphql-file.md)"

  cd "$SCRIPT_DIR"
  echo ""
  echo "Answer:"
  python3 -c "
for line in open('graphql_file_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace graphql_file_trace.jsonl
  print_usage graphql_file_agent_results.json
}

run_graphql_skill() {
  echo "========================================"
  echo "GRAPHQL AGENT — semantic introspection via curl"
  echo "========================================"
  check_gateway || return 1
  cd "$SCRIPT_DIR"
  run_claude graphql_skill_trace.jsonl graphql_skill_agent_results.json \
    -p "$(cat prompt-graphql-skill.md)"

  echo ""
  echo "Answer:"
  python3 -c "
for line in open('graphql_skill_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace graphql_skill_trace.jsonl
  print_usage graphql_skill_agent_results.json
}

run_graphql_search() {
  echo "========================================"
  echo "GRAPHQL AGENT — SDL search endpoint via curl"
  echo "========================================"
  check_gateway || return 1
  cd "$SCRIPT_DIR"
  run_claude graphql_search_trace.jsonl graphql_search_agent_results.json \
    -p "$(cat prompt-graphql-search.md)"

  echo ""
  echo "Answer:"
  python3 -c "
for line in open('graphql_search_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace graphql_search_trace.jsonl
  print_usage graphql_search_agent_results.json
}

run_graphql_mcp() {
  echo "========================================"
  echo "GRAPHQL AGENT — MCP semantic introspection"
  echo "========================================"
  check_gateway || return 1

  if ! (echo > /dev/tcp/localhost/5096) 2>/dev/null; then
    echo "ERROR: Semantic introspection MCP not reachable at localhost:5096"
    echo "Start it first (it should come up with the AppHost)"
    return 1
  fi

  cd "$PROJECT_DIR"
  echo "  Running claude with MCP config..."
  if ! run_claude case-study/graphql_mcp_trace.jsonl case-study/graphql_mcp_agent_results.json \
    --mcp-config case-study/mcp-introspection.json \
    -p "$(cat case-study/prompt-graphql-mcp.md)"; then
    echo "  claude failed. Stderr:"
    cat case-study/graphql_mcp_trace_stderr.log
    cd "$SCRIPT_DIR"
    return 1
  fi

  cd "$SCRIPT_DIR"
  echo ""
  echo "Answer:"
  python3 -c "
for line in open('graphql_mcp_agent_results.json'):
    import json
    try:
        d = json.loads(line.strip())
        if d.get('type') == 'result': print(d['result']); break
    except: continue
"
  print_trace graphql_mcp_trace.jsonl
  print_usage graphql_mcp_agent_results.json
}

compare() {
  echo ""
  echo "========================================"
  echo "COMPARISON"
  echo "========================================"
  cd "$SCRIPT_DIR"
  python3 << 'PYEOF'
import json, os

results = {}
for name, file in [("REST", "rest_agent_results.json"),
                    ("REST-full", "rest_full_agent_results.json"),
                    ("REST-embed", "rest_full_embedded_agent_results.json"),
                    ("REST-min", "rest_minimal_agent_results.json"),
                    ("GQL-inline", "graphql_agent_results.json"),
                    ("GQL-full", "graphql_full_agent_results.json"),
                    ("GQL-embed", "graphql_full_embedded_agent_results.json"),
                    ("GQL-file", "graphql_file_agent_results.json"),
                    ("GQL-skill", "graphql_skill_agent_results.json"),
                    ("GQL-search", "graphql_search_agent_results.json"),
                    ("GQL-mcp", "graphql_mcp_agent_results.json")]:
    if os.path.exists(file):
        # Handle both single-line and multi-line JSON
        d = None
        for line in open(file):
            try:
                candidate = json.loads(line.strip())
                if candidate.get('type') == 'result':
                    d = candidate
                    break
            except: continue
        if not d:
            try:
                d = json.load(open(file))
            except: continue

        u = d["usage"]
        inp = u["input_tokens"] + u.get("cache_read_input_tokens",0) + u.get("cache_creation_input_tokens",0)
        out = u["output_tokens"]
        results[name] = {"input": inp, "output": out, "total": inp+out,
                         "cost": d["total_cost_usd"], "turns": d["num_turns"],
                         "duration": d["duration_ms"]/1000}

if not results:
    print("No results found. Run individual agents first.")
    exit(1)

cols = list(results.keys())
header = f"{'Metric':<20}" + "".join(f"{c:>14}" for c in cols)
print(header)
print("-" * len(header))

for metric in ["input", "output", "total"]:
    label = f"{metric.title()} tokens"
    row = f"{label:<20}"
    for c in cols:
        row += f"{results[c][metric]:>14,}"
    print(row)

row = f"{'Cost':<20}"
for c in cols:
    row += f"{'${:.4f}'.format(results[c]['cost']):>14}"
print(row)

row = f"{'Turns':<20}"
for c in cols:
    row += f"{results[c]['turns']:>14}"
print(row)

row = f"{'Duration':<20}"
for c in cols:
    row += f"{'{:.1f}s'.format(results[c]['duration']):>14}"
print(row)

if "REST" in results:
    print("")
    rest_total = results["REST"]["total"]
    rest_cost = results["REST"]["cost"]
    for c in cols:
        if c != "REST" and rest_total > 0 and rest_cost > 0:
            t = results[c]["total"]
            co = results[c]["cost"]
            print(f"  {c} vs REST:  {(1-t/rest_total)*100:.1f}% fewer tokens, {(1-co/rest_cost)*100:.1f}% cheaper, {rest_total/t:.0f}x ratio")
PYEOF
}

case "${1:-help}" in
  rest)          run_rest ;;
  rest-full)     run_rest_full ;;
  rest-full-embedded) run_rest_full_embedded ;;
  rest-minimal)  run_rest_minimal ;;
  graphql)       run_graphql ;;
  graphql-full)  run_graphql_full ;;
  graphql-full-embedded) run_graphql_full_embedded ;;
  graphql-file)  run_graphql_file ;;
  graphql-skill) run_graphql_skill ;;
  graphql-search) run_graphql_search ;;
  graphql-mcp)   run_graphql_mcp ;;
  all)           run_rest; echo ""; run_rest_full; echo ""; run_rest_minimal; echo ""; run_graphql; echo ""; run_graphql_full; echo ""; run_graphql_file; echo ""; run_graphql_skill; echo ""; run_graphql_search; echo ""; run_graphql_mcp; compare ;;
  *)
    echo "Usage: ./case-study/run.sh <command>"
    echo ""
    echo "Commands:"
    echo "  rest           REST agent — fetches OpenAPI from gateway (21 endpoints)"
    echo "  rest-full            REST agent — full OpenAPI as file (75 endpoints, grep)"
    echo "  rest-full-embedded   REST agent — full OpenAPI embedded in prompt (~24K tokens)"
    echo "  rest-minimal         REST agent — hand-picked 5 endpoints in prompt"
    echo "  graphql              GraphQL agent — gateway schema in prompt (20 types)"
    echo "  graphql-full         GraphQL agent — full schema as file (78 types, grep)"
    echo "  graphql-full-embedded GraphQL agent — full schema embedded in prompt (~10K tokens)"
    echo "  graphql-file   GraphQL agent — gateway schema as file (grep)"
    echo "  graphql-skill  GraphQL agent — semantic introspection via curl"
    echo "  graphql-search GraphQL agent — SDL search endpoint (/foo/search?q=...) via curl"
    echo "  graphql-mcp    GraphQL agent — MCP semantic introspection server"
    echo "  all            Run all nine + comparison table"
    ;;
esac
