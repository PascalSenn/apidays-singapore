#!/bin/bash
# Run all approaches sequentially, capture output, and generate a summary.
#
# Usage:
#   ./case-study/run-all.sh                    # run all approaches
#   ./case-study/run-all.sh rest graphql       # run specific ones
#
# Results are saved to case-study/results/<timestamp>/
# Each approach gets its own log file + trace + result JSON.
# A summary table is printed at the end and saved to summary.txt.

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
TIMESTAMP=$(date +%Y%m%d-%H%M%S)
RESULTS_DIR="$SCRIPT_DIR/results/$TIMESTAMP"
mkdir -p "$RESULTS_DIR"

ALL_APPROACHES=(
  rest
  rest-full
  rest-full-embedded
  rest-minimal
  graphql
  graphql-full
  graphql-full-embedded
  graphql-file
  graphql-skill
  graphql-search
  graphql-mcp
)

# Use args if provided, otherwise run all
if [ $# -gt 0 ]; then
  APPROACHES=("$@")
else
  APPROACHES=("${ALL_APPROACHES[@]}")
fi

echo "========================================"
echo "Running ${#APPROACHES[@]} approaches"
echo "Results: $RESULTS_DIR"
echo "========================================"
echo ""

COMPLETED=()
FAILED=()

for approach in "${APPROACHES[@]}"; do
  echo "--- $approach ---"
  log_file="$RESULTS_DIR/${approach}.log"

  # Run and capture full output
  if "$SCRIPT_DIR/run.sh" "$approach" > "$log_file" 2>&1; then
    echo "  OK ($(grep -o 'Duration:.*' "$log_file" | head -1 || echo '?'))"
    COMPLETED+=("$approach")
  else
    echo "  FAILED (see $log_file)"
    FAILED+=("$approach")
  fi

  # Copy trace and result files into results dir
  for f in "$SCRIPT_DIR"/${approach//-/_}_trace.jsonl \
           "$SCRIPT_DIR"/${approach//-/_}_agent_results.json; do
    [ -f "$f" ] && cp "$f" "$RESULTS_DIR/"
  done

  echo ""
done

# Generate summary
echo "========================================"
echo "SUMMARY"
echo "========================================"

SUMMARY_FILE="$RESULTS_DIR/summary.txt"

python3 << PYEOF > "$SUMMARY_FILE"
import json, os, glob

results_dir = "$RESULTS_DIR"
script_dir = "$SCRIPT_DIR"

# Collect results from log files
data = {}
for log_file in sorted(glob.glob(os.path.join(results_dir, "*.log"))):
    name = os.path.basename(log_file).replace(".log", "")

    # Try to find the result JSON (check both results dir and script dir)
    result_json = None
    for search_dir in [results_dir, script_dir]:
        for pattern in [f"{name.replace('-','_')}_agent_results.json",
                        f"{name.replace('-','_')}_agent_results.json"]:
            candidate = os.path.join(search_dir, pattern)
            if os.path.exists(candidate):
                result_json = candidate
                break
        if result_json:
            break

    if not result_json:
        data[name] = {"status": "no result file"}
        continue

    # Parse result (handle stream-json format)
    d = None
    try:
        for line in open(result_json):
            try:
                candidate = json.loads(line.strip())
                if candidate.get("type") == "result":
                    d = candidate
                    break
            except:
                continue
    except:
        pass

    if not d:
        try:
            d = json.load(open(result_json))
        except:
            data[name] = {"status": "parse error"}
            continue

    u = d.get("usage", {})
    inp = u.get("input_tokens", 0) + u.get("cache_read_input_tokens", 0) + u.get("cache_creation_input_tokens", 0)
    out = u.get("output_tokens", 0)

    data[name] = {
        "status": "ok",
        "input": inp,
        "output": out,
        "total": inp + out,
        "cost": d.get("total_cost_usd", 0),
        "turns": d.get("num_turns", 0),
        "duration": d.get("duration_ms", 0) / 1000,
        "answer": d.get("result", "")[:200],
        "cache_create": u.get("cache_creation_input_tokens", 0),
        "cache_read": u.get("cache_read_input_tokens", 0),
        "new_input": u.get("input_tokens", 0),
    }

if not data:
    print("No results found.")
    exit(0)

# Print summary table
ok_data = {k: v for k, v in data.items() if v.get("status") == "ok"}
if not ok_data:
    print("All runs failed.")
    for k, v in data.items():
        print(f"  {k}: {v.get('status')}")
    exit(0)

# Header
cols = list(ok_data.keys())
w = max(len(c) for c in cols) + 2
print(f"{'Metric':<20}" + "".join(f"{c:>{w}}" for c in cols))
print("-" * (20 + w * len(cols)))

# Rows
for metric, label in [("new_input", "New input tok"),
                       ("cache_create", "Cache write tok"),
                       ("cache_read", "Cache read tok"),
                       ("input", "Total input tok"),
                       ("output", "Output tok"),
                       ("total", "TOTAL tok")]:
    row = f"{label:<20}"
    for c in cols:
        row += f"{ok_data[c].get(metric, 0):>{w},}"
    print(row)

row = f"{'Cost':<20}"
for c in cols:
    row += f"{'$'+format(ok_data[c]['cost'],'.4f'):>{w}}"
print(row)

row = f"{'Turns':<20}"
for c in cols:
    row += f"{ok_data[c]['turns']:>{w}}"
print(row)

row = f"{'Duration':<20}"
for c in cols:
    row += f"{format(ok_data[c]['duration'],'.1f')+'s':>{w}}"
print(row)

# Ratios
print("")
baseline = None
for c in cols:
    if "rest" in c.lower() and "min" not in c.lower():
        baseline = c
        break
if not baseline:
    baseline = cols[0]

bt = ok_data[baseline]["total"]
bc = ok_data[baseline]["cost"]
print(f"Baseline: {baseline}")
for c in cols:
    if c == baseline:
        continue
    t = ok_data[c]["total"]
    co = ok_data[c]["cost"]
    if bt > 0 and bc > 0:
        print(f"  {c}: {(1-t/bt)*100:+.1f}% tokens, {(1-co/bc)*100:+.1f}% cost, {bt/t:.1f}x ratio")

# Answers
print("")
print("=" * 60)
print("ANSWERS")
print("=" * 60)
for c in cols:
    print(f"\n--- {c} ---")
    print(ok_data[c].get("answer", "N/A"))

# Failed
failed = {k: v for k, v in data.items() if v.get("status") != "ok"}
if failed:
    print("")
    print("FAILED:")
    for k, v in failed.items():
        print(f"  {k}: {v.get('status')}")
PYEOF

cat "$SUMMARY_FILE"

echo ""
echo "========================================"
echo "Results saved to: $RESULTS_DIR"
echo "  summary.txt    — comparison table"
echo "  *.log          — full output per approach"
echo "  *_trace.jsonl  — conversation traces"
echo "========================================"

# Also save as latest symlink
ln -sfn "$TIMESTAMP" "$SCRIPT_DIR/results/latest"
