# Endpoint Approach: Weighted Vote Aggregation

**For**: `GET /graphql/schema?q=<query>` in HotChocolate Fusion gateway
**Perspective**: Multiple Query root fields anchor any deep hit; aggregate weighted votes across root fields and pick a tunable top-set with adaptive threshold.

---

## 1. Core Insight & Defense

A `SchemaSearchResult` like `Area.airQuality.psi` is a field on a non-root type. Multiple root fields can reach it:

```
Query.areaByName(name) -> Area -> airQuality -> AirQuality -> psi   (depth 4)
Query.allAreas        -> [Area] -> airQuality -> AirQuality -> psi  (depth 4)
Query.psiReadings     -> [PsiReading]                                (depth 2, sibling)
```

The simple "pick shortest path, dedupe" approach drops signal. With weighted votes:

- Each hit votes for **every** root field whose subtree contains it.
- Weight by `similarity × depth_decay × pathRank`.
- Adaptive threshold cuts the long tail.

**Why worth the extra complexity:**

| Concern | Counter |
|---|---|
| Simple roll-up is simpler | Yes — but produces a single arbitrary root field per hit. With 5+ overlapping hits across 3 root entry points, either explodes or hides alternatives. |
| Just top-K hits → walk to root | Ignores consensus: 4 hits all pointing to `areaByName` mean that root clearly outranks a one-hit root. |
| Cyclic schemas explode | Mitigated by `MaxPathLength=6` and per-coordinate dedupe. |
| LLMs prefer few precise alternatives | Exactly this approach's goal. |
| Per-field pruning would help more | Orthogonal — vote aggregation layers under it later. |

Complexity: ~80 lines of aggregation + one formula. Worth it.

---

## 2. New-Index Record Shape

Reuse chunk text strategy (Type + Field chunks) but in a separate collection.

```csharp
public sealed class SchemaSliceEmbeddingRecord
{
    [VectorStoreKey]                       public required string Id { get; init; }
    [VectorStoreData(IsIndexed = true)]    public required string Fingerprint { get; init; }
    [VectorStoreData]                      public required string Kind { get; init; }
    [VectorStoreData]                      public required string Coordinate { get; init; }
    [VectorStoreData]                      public required string Text { get; init; }
    [VectorStoreData]                      public required string TextHash { get; init; }
    [VectorStoreVector(1536)]              public required ReadOnlyMemory<float> Embedding { get; init; }
}
```

Collection: `hc_schema_slice__{dims}`. Skip Edge chunks (handled in parent map).

---

## 3. In-Memory Parent Map with All-Paths-to-Root

Heart of the variation. Existing `SchemaIndexSnapshot` computes paths on demand. We **precompute and freeze** all paths at warmup so query time is pure lookup.

```csharp
internal sealed class SchemaSlicePathIndex
{
    public FrozenDictionary<string, ImmutableArray<SchemaCoordinate>> ReverseMap { get; init; }
    public FrozenSet<string> RootTypeNames { get; init; }
    public FrozenDictionary<string, string> FieldToParentType { get; init; }

    // *** The new bit ***
    public FrozenDictionary<string, ImmutableArray<PathRecord>> PathsByCoordinate { get; init; }
}

internal readonly record struct PathRecord(
    SchemaCoordinate RootField,
    ImmutableArray<SchemaCoordinate> Path,
    int Depth);
```

### BFS-from-leaves Construction

For each searchable coordinate, BFS backward through `ReverseMap` until a root is hit:

```
for each searchable coordinate C:
    queue = [(typeName=C.TypeName, accPath=...)]
    while queue not empty AND paths.count < maxPathsPerCoordinate:
        (typeName, accPath) = queue.dequeue()
        if RootTypes.contains(typeName):
            paths.add(PathRecord(rootField=accPath[0], path=accPath, depth=accPath.Count))
            continue
        if accPath.Count >= maxPathLength: continue
        foreach incomingEdge in reverseMap[typeName]:
            if branchVisitedTypes(accPath).contains(incomingEdge.Name): continue  // per-branch cycle guard
            newPath = [incomingEdge, ...accPath]
            queue.enqueue((incomingEdge.Name, newPath))
```

Notes:
- "branchVisited" is derived from path → allows alternative routings, prevents `A→B→A→B→...`
- `MaxPathLength=6`, `MaxPathsPerCoordinate=8`.
- Deterministic: sort `reverseMap` values once at build time.

Memory: Singapore schema → <1 MB. 1000-type hostile schema → ~5 MB.

---

## 4. Indexing / Warmup Flow

```
SchemaSliceWarmupTask : IRequestExecutorWarmupTask
  schema = executor.Schema
  fingerprint = SchemaFingerprinter.ComputeFingerprint(schema)
  if fingerprint == _snapshot?.Fingerprint: return

  // 1) Chunk (reuse existing tuned text builders, no edges)
  indexResult = SchemaSliceIndexer.Index(schema)

  // 2) Embed + upsert into separate collection
  UpsertChunks(collection="hc_schema_slice__1536", ...)

  // 3) Build precomputed path index
  pathIndex = SchemaSlicePathBuilder.Build(schema, indexResult.ReverseMap, 6, 8)

  // 4) Freeze + atomic swap
  Interlocked.Exchange(ref _snapshot, ...)
```

Idempotent on fingerprint. Failure mode: log + degrade silently. Endpoint falls back to full SDL.

---

## 5. Query Flow with Vote Aggregation

```
GET /graphql/schema?q="psi forecast for tomorrow"
   │
   ▼ embed q → queryVector
   │
   ▼ vector search (filter Fingerprint, k=80)
   │
   ▼ hits = [(coord, similarity), ...]
   │
   ▼ vote aggregation
   │
   ▼ { rootField → aggregatedScore }
   │
   ▼ rank, apply Top-N + adaptive threshold + min-1
   │
   ▼ selectedRootFields = ["Query.areaByName", "Query.psiReadings"]
   │
   ▼ type closure walk from selected fields
   │
   ▼ AST rewrite
   │
   ▼ text/plain SDL response
```

### Vote Formula

```csharp
contribution(h, p) = s_h
                   * decay(p.Depth)       // 1/sqrt(depth)
                   * rootBoost(p.Depth)   // 1.15 if depth==1 else 1.0
                   * pathRank(idx)        // 1/(1+0.08*idx)
```

Aggregation:
```csharp
var votes = new Dictionary<SchemaCoordinate, double>();
foreach (var hit in hits)
{
    if (!pathIndex.PathsByCoordinate.TryGetValue(hit.Coordinate.ToString(), out var paths))
        continue;
    for (int i = 0; i < paths.Length; i++)
    {
        var p = paths[i];
        double contrib = hit.Score * Decay(p.Depth) * RootBoost(p.Depth) * PathRank(i);
        votes[p.RootField] = (votes.TryGetValue(p.RootField, out var prev) ? prev : 0) + contrib;
    }
}
```

### Selection: Top-N + Adaptive Threshold + Min-1

```csharp
static IReadOnlyList<SchemaCoordinate> SelectRootFields(
    Dictionary<SchemaCoordinate, double> votes,
    int topN = 8,
    double adaptiveDropRatio = 0.45)
{
    if (votes.Count == 0) return Array.Empty<SchemaCoordinate>();

    var ordered = votes.OrderByDescending(kv => kv.Value).ToList();
    var top = ordered[0].Value;
    var threshold = top * adaptiveDropRatio;

    var selected = new List<SchemaCoordinate> { ordered[0].Key };
    for (int i = 1; i < ordered.Count && selected.Count < topN; i++)
    {
        if (ordered[i].Value < threshold) break;
        selected.Add(ordered[i].Key);
    }
    return selected;
}
```

### Worked Example (q = "psi forecast")

```
Hits:                          Paths (depth):
  AirQuality.psi      s=1.00     [Query.areaByName, Area.airQuality, AirQuality.psi]  d=3
  PsiReading          s=0.92     [Query.psiReadings]  d=1
  Forecast.airQuality s=0.78     [Query.forecastFor, Forecast.airQuality]  d=2
  Query.psiReadings   s=0.71     [Query.psiReadings]  d=1
  Area.airQuality     s=0.65     [Query.areaByName, Area.airQuality]  d=2

Votes:
  Query.psiReadings:  0.92*1.00*1.15 + 0.71*1.00*1.15           = 1.875
  Query.areaByName:   1.00*0.58 + 0.65*0.71                     = 1.042
  Query.allAreas:     1.00*0.58*0.92 + 0.65*0.71*0.92           = 0.958
  Query.forecastFor:  0.78*0.71                                 = 0.554

Top=1.875, threshold=0.844 → Selected: psiReadings, areaByName, allAreas
Dropped: forecastFor (below threshold)
```

### Tunables

| Knob | Default | Rationale |
|---|---|---|
| `K` (vector top-k) | 80 | Aggregation winnows downstream. |
| `MinScore` filter | 0.25 | Drop noise pre-aggregation. |
| `MaxPathLength` | 6 | Comfortable headroom for typical depth ≤ 4. |
| `MaxPathsPerCoordinate` | 8 | Cap explosion in cyclic schemas. |
| `TopN` root fields | 8 | Hard cap. |
| `AdaptiveDropRatio` | 0.45 | Empirically chosen. |
| `DecayExponent` | 0.5 | Polynomial > exponential. |
| `RootBoostFactor` | 1.15 | Modest. |

---

## 6. SDL Emission

AST rewrite (per HC scout report). V1 does no per-field pruning inside chosen root return types.

```csharp
internal static class SchemaSliceEmitter
{
    public static string Emit(
        ISchemaDefinition schema,
        IReadOnlyList<SchemaCoordinate> selectedRootFields,
        CancellationToken ct);

    private static HashSet<string> ComputeForwardClosure(
        ISchemaDefinition schema,
        IReadOnlyList<SchemaCoordinate> rootFields);
}
```

Closure includes: return-type closure, argument input-type closure, interface implementations, union members.

```csharp
internal sealed class WeightedVoteSlicingRewriter : SyntaxRewriter<object?>
{
    protected override ObjectTypeDefinitionNode? RewriteObjectTypeDefinition(...);
    // Query: filter Fields to _selectedRootFieldNames; drop if empty.
    // Mutation/Subscription: drop.
    // Other: keep iff in _typeClosure.
    // ... interface, union, enum, scalar, input rules ...
}
```

Output:
```csharp
var sdl = schema.ToString();
var doc = Utf8GraphQLParser.Parse(sdl);
var sliced = (DocumentNode)rewriter.Rewrite(doc, null)!;
var slicedSdl = sliced.ToString(indented: true);
return Results.Text(slicedSdl, contentType: "text/plain");
```

---

## 7. Endpoint Wiring

```csharp
// DI extension
public static IFusionGatewayBuilder AddSchemaSliceSearch(
    this IFusionGatewayBuilder builder,
    Action<SchemaSliceOptions>? configure = null);

// Program.cs
if (openAiKey is not null)
{
    builder.Services.AddGraphQLGateway()
        .AddSemanticSchemaSearch(openAiKey, _ => new InMemoryVectorStore(), ...)
        .AddSchemaSliceSearch();
}

app.MapGet("/graphql/schema", async (
    HttpContext ctx,
    IRequestExecutor executor,
    SchemaSliceProvider? slicer,
    CancellationToken ct) =>
{
    var schema = executor.Schema;
    var q = ctx.Request.Query["q"].FirstOrDefault();

    if (string.IsNullOrWhiteSpace(q) || slicer is null)
        return Results.Text(schema.ToString(), contentType: "text/plain");

    var sliced = await slicer.SliceAsync(schema, q!, ct);
    return Results.Text(sliced, contentType: "text/plain");
});
```

```csharp
internal sealed class SchemaSliceProvider(
    IEmbeddingGenerator<string, Embedding<float>> embeddings,
    VectorStore vectorStore,
    IOptionsMonitor<SchemaSliceOptions> options,
    ILogger<SchemaSliceProvider> logger)
{
    private volatile SchemaSliceIndexSnapshot? _snapshot;

    internal Task EnsureIndexAsync(ISchemaDefinition schema, CancellationToken ct);
    public Task<string> SliceAsync(ISchemaDefinition schema, string query, CancellationToken ct);
    internal Task<IReadOnlyList<RawHit>> SearchAsync(string query, CancellationToken ct);
    internal IReadOnlyList<SchemaCoordinate> Aggregate(IReadOnlyList<RawHit> hits);
    internal string Emit(ISchemaDefinition schema, IReadOnlyList<SchemaCoordinate> roots, CancellationToken ct);
}

public sealed class SchemaSliceOptions
{
    public int MaxPathLength { get; set; } = 6;
    public int MaxPathsPerCoordinate { get; set; } = 8;
    public int K { get; set; } = 80;
    public float MinHitScore { get; set; } = 0.25f;
    public int TopN { get; set; } = 8;
    public double AdaptiveDropRatio { get; set; } = 0.45;
    public double RootBoostFactor { get; set; } = 1.15;
    public int Dimensions { get; set; } = 1536;
    public TimeSpan WarmupTimeout { get; set; } = TimeSpan.FromMinutes(2);
}
```

---

## 8. Fallback Behavior

| Condition | Behavior |
|---|---|
| No `q` param | Full SDL. |
| OpenAI key absent | Full SDL. |
| Snapshot null (warming) | Full SDL + `X-Slice-Status: warming`. |
| Zero hits | Full SDL + `X-Slice-Status: no-hits`. |
| All hits below `MinHitScore` | Same as zero hits. |
| Embedding call fails | Full SDL + log. Never 5xx. |

---

## 9. Honest Weaknesses

1. Decay formula `1/sqrt(depth)` is hand-tuned.
2. `AdaptiveDropRatio=0.45` empirical.
3. Warmup precomputes all paths — memory cost, capped but real on hostile schemas.
4. No per-field pruning in v1.
5. Mutation/Subscription dropped entirely.
6. Vote aggregation can over-include on highly interconnected schemas. `TopN=8` cap mitigates.
7. Two indices double warmup embed cost.
8. No explainability — `?explain=1` returning JSON breakdown is future work.
9. `SchemaCoordinate` dictionary-key equality semantics must be verified (likely fine; fall back to `string` if not).
10. AST roundtrip O(SDL). Cache later if needed.

---

## 10. Implementation Sequence (~1100 LOC, ~70% mechanically derived)

1. `SchemaSliceEmbeddingRecord.cs` — 10 lines.
2. `SchemaSliceOptions.cs` — 15 lines.
3. `SchemaSliceIndexer.cs` — ~400 lines (mostly copied from `SchemaIndexer`).
4. `SchemaSlicePathBuilder.cs` — ~120 lines.
5. `SchemaSliceIndexSnapshot.cs` — ~30 lines.
6. `VoteAggregator.cs` — ~80 lines.
7. `SchemaSliceEmitter.cs` — ~150 lines.
8. `SchemaSliceProvider.cs` — ~180 lines.
9. `SchemaSliceWarmupTask.cs` — ~40 lines.
10. `SchemaSliceExtensions.cs` — ~40 lines.
11. `Program.cs` — ~20 lines diff.
