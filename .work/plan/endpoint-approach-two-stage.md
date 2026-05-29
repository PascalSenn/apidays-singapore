# Endpoint Approach: Two-Stage, Future-Ready

**Endpoint**: `GET /graphql/schema[?q=<query>]`
**Scope**: v1 = root-field selection only. v2 = per-type field pruning (plumbing in place, off by default).

---

## 0. Why "Two-Stage, Future-Ready" Over Strict Minimal v1

The strict-minimal v1 design would let us delete the `ParentTypeName` filter column, the parent map, and any abstraction around "stage". Cost saved: one extra column + one `FrozenDictionary` + a `StageRunner` interface with two implementations.

That is small. The cost *not* paid up front:

1. **Re-indexing**. The vector store record schema is the most expensive thing to change. Adding `ParentTypeName` later means a full re-embed.
2. **Filter pushdown vs. post-filter**. Without `ParentTypeName` as an indexed scalar, "search only chunks whose parent is Query" requires `TakeTopK * 5` and client filtering — wasteful and biased.
3. **The user's "for now" is load-bearing**. They explicitly previewed Stage 2. With a `IPruningStrategy` seam + `NoPruning` default, adding it later touches one class.
4. **Testability**. Stage 2 implementation flippable via env var/query parameter lets us A/B test slice sizes during the demo without code change.

Honest weakness: we add ~5 small abstractions (record column, parent map, stage interface, toggle, future-shaped result type) that v1 doesn't strictly need. None costs more than 20 lines. Accept it.

---

## 1. Index Record Shape

```csharp
public sealed class SchemaSliceEmbeddingRecord
{
    [VectorStoreKey]                          public required string Id;
    [VectorStoreData(IsIndexed = true)]       public required string Fingerprint;
    [VectorStoreData(IsIndexed = true)]       public required string Kind;            // "Type" | "Field" | "InputField"
    [VectorStoreData(IsIndexed = true)]       public required string ParentTypeName;  // "Query" or "User" or "<self>" for type chunks
    [VectorStoreData(IsIndexed = true)]       public required bool   IsRootChild;     // derived
    [VectorStoreData]                         public required string Coordinate;
    [VectorStoreData]                         public required string Text;
    [VectorStoreData]                         public required string TextHash;
    [VectorStoreVector(1536)]                 public required ReadOnlyMemory<float> Embedding;
}
```

| Column | Why |
|---|---|
| `Id` | Required; deterministic `Fingerprint + Coordinate + Kind`. |
| `Fingerprint` | Indexed; every read filters by it. |
| `Kind` | Indexed; Stage 1 wants `Kind = "Field"` only. |
| `ParentTypeName` | **Stage 2 enabler.** Native filter `WHERE ParentTypeName = 'User'` during per-type sweep. |
| `IsRootChild` | Pre-computed boolean for Stage 1's hot path; avoids `IN (Query, Mutation, Subscription)` predicates. |
| `Coordinate` | Returned to caller. |
| `Text`, `TextHash` | Debug + incremental re-embed. |
| `Embedding` | Obvious. |

Edge chunks omitted (ambiguous parent).

---

## 2. In-Memory Parent Map

```csharp
internal sealed class SchemaSliceIndexSnapshot : IDisposable
{
    string Fingerprint;
    VectorStoreCollection<string, SchemaSliceEmbeddingRecord> Collection;
    SemanticSchemaSearchOptions FrozenOptions;
    FrozenSet<string> RootTypeNames;

    // Existing-style reverse map (kept for Stage 1 fallback rollup)
    FrozenDictionary<string, SchemaCoordinate[]> ReverseMap;

    // NEW forward navigation
    FrozenDictionary<string, string> CoordinateToParent;
    FrozenDictionary<string, string[]> TypeToFields;
    FrozenDictionary<string, FrozenSet<string>> TypeClosure;
    FrozenDictionary<string, FrozenSet<string>> TypeIdentityFields;  // for Stage 2: never prune keys

    public List<SchemaCoordinatePath> FindPathsToRoot(SchemaCoordinate coord, int maxPaths, CancellationToken ct);
    public IReadOnlySet<string> GetClosure(string typeName);
    public IReadOnlySet<string> GetIdentityFields(string typeName);
}
```

- `TypeClosure` precomputed: one BFS per type. O(N + E), sub-millisecond for hundreds of types.
- `TypeIdentityFields` scans `@key` / `@id` directives (Fusion preserves these). Empty if none. Stage 1 ignores; Stage 2 uses as "must keep".

---

## 3. Indexing / Warmup Flow

```
Warmup task
  |-- get IRequestExecutor.Schema
  |-- fingerprint = SchemaFingerprinter.ComputeFingerprint(schema)
  |-- if snapshot.Fingerprint == fingerprint: return
  |
  |-- SchemaSliceIndexer.BuildAsync(schema, embeddings, store, ct):
  |     for each typeDef in schema.Types where !IsIntrospection:
  |         emit Type chunk (ParentTypeName=typeDef.Name, IsRootChild=false)
  |         for each field in complex.Fields:
  |             emit Field chunk
  |               ParentTypeName = complex.Name
  |               IsRootChild    = complex.Name in RootTypeNames
  |     emit InputField chunks
  |
  |-- build forward maps (CoordinateToParent, TypeToFields, TypeClosure, TypeIdentityFields)
  |-- build ReverseMap (existing logic)
  |-- atomically swap snapshot
```

Batching reuses existing `BatchSize`, `MaxConcurrency`. `TextHash` skips re-embedding unchanged chunks.

---

## 4. Stage 1 Query Flow (root-field selection)

```csharp
SearchAsync(string q, CancellationToken ct):

  q' = NormalizeAndTruncate(q, MaxQueryLength)
  vec = await embeddings.GenerateEmbeddingAsync(q')

  // Primary: ask the store for root-child Field chunks only.
  K1 = 8
  primary = await collection.SearchAsync(vec, top: K1,
                where: r => r.IsRootChild && r.Kind == "Field" && r.Fingerprint == snap.Fingerprint)

  // Fallback rollup if sparse / low confidence
  if (primary.Count < K1 / 2 || primary[0].Score < MinConfidence)
      deep = await collection.SearchAsync(vec, top: 25,
                  where: r => r.Kind != "Type" && r.Fingerprint == snap.Fingerprint)
      foreach (hit in deep) for (path in snap.FindPathsToRoot(parse(hit.Coordinate), 3, ct))
          rolled.Add(path[0])
      merge(primary, rolled)

  selectedRootFields = TopN(merged, n = MaxRootFields ?? 6)
  return new Stage1Result(selectedRootFields, embedding: vec)
```

- Primary is filter-pushed-down (`IsRootChild && Kind == "Field"`). Stage 1's whole point.
- Rollup fallback: when q matches deep fields strongly but no root field is similarly named. Held as fallback to not dilute root-field signal on common queries.
- `Stage1Result` carries the query vector for Stage 2 reuse.

---

## 5. Stage 2 Query Flow — defined, disabled by default

```csharp
PruneTypeAsync(string typeName, ReadOnlyMemory<float> qVec, int depth, HashSet<string> visited, CancellationToken ct):

  if (depth > MaxPruneDepth) return KeepAll(typeName)
  if (!visited.Add(typeName)) return KeepAll(typeName)

  hits = await collection.SearchAsync(qVec, top: K2,
              where: r => r.ParentTypeName == typeName && r.Kind == "Field"
                          && r.Fingerprint == snap.Fingerprint)

  kept = hits.Where(h => h.Score >= MinFieldScore)
             .Select(h => coordOf(h).MemberName)
             .ToHashSet()

  // Force identity / key fields
  kept.UnionWith(snap.GetIdentityFields(typeName))

  // Recurse for return types of kept fields
  foreach (fieldName in kept):
      returnType = schema.GetField(typeName, fieldName).Type.NamedType().Name
      if (returnType is complex)
          subResult = await PruneTypeAsync(returnType, qVec, depth+1, visited, ct)
          subResults[returnType] = subResult

  return new TypePruneResult(typeName, kept, subResults)


public interface IPruningStrategy
{
    Task<PruneDecision> ResolveAsync(Stage1Result stage1, ISchemaDefinition schema, CancellationToken ct);
}

internal sealed class NoPruning : IPruningStrategy           // v1 default
{
    public Task<PruneDecision> ResolveAsync(...) => Task.FromResult(PruneDecision.FullClosure(stage1));
}

internal sealed class SemanticPruning : IPruningStrategy     // wired but not default
{
    // calls PruneTypeAsync for each return type of each selected root field
}
```

Toggle:
- DI registers `NoPruning` as default.
- A keyed override `IPruningStrategy.Semantic` is always registered.
- Endpoint selects per request: `?prune=1` OR `HC_SCHEMA_SLICE_PRUNE=1` env var.

V1 default behavior = identical to strict minimal. We just don't lose Stage 2.

---

## 6. SDL Emission

Input: `PruneDecision = (rootFields, perTypeKeptFields?)`. When `perTypeKeptFields` is null (NoPruning), emit full type bodies.

```csharp
SchemaSliceEmitter.Emit(ISchemaDefinition schema, PruneDecision decision):
   1. sdl     = schema.ToString()
   2. doc     = Utf8GraphQLParser.Parse(sdl)
   3. closure = ComputeClosure(schema, decision.RootFields, decision.PerTypeKeptFields)
   4. rewriter = new SliceRewriter(decision, closure)
   5. doc'    = doc.Accept(rewriter)
   6. return doc'.ToString()
```

`SliceRewriter` rules (single class, branches on `decision.PerTypeKeptFields == null`):
- Query/Mutation/Subscription: keep only fields in `decision.RootFields`. Drop if empty.
- Other complex types: keep only fields named in `decision.PerTypeKeptFields[typeName]` if present; else all fields (NoPruning path).
- Drop any type not in `closure`.

For v1, `PerTypeKeptFields` is null → "keep all fields of in-closure types" — strict-minimal behavior.

Closure uses `snap.TypeClosure` precomputed (union of closures of root-fields' return types).

---

## 7. Endpoint Wiring

Location: `src/Gateway/Program.cs`, after `app.MapGraphQL(...)` (line 82), before `app.MapReverseProxy()`.

```csharp
app.MapGet("/graphql/schema",
    async (HttpContext ctx,
           IRequestExecutor executor,
           [FromKeyedServices(StrategyKey.NoPruning)] IPruningStrategy noPrune,
           [FromKeyedServices(StrategyKey.Semantic)]  IPruningStrategy semantic,
           ISchemaSliceSearchProvider? slice,
           IOptions<SemanticSchemaSearchOptions> opts,
           CancellationToken ct) =>
    {
        var schema = executor.Schema;
        var q      = ctx.Request.Query["q"].FirstOrDefault();

        if (string.IsNullOrWhiteSpace(q) || slice is null)
            return Results.Text(schema.ToString(), "text/plain");

        var stage1 = await slice.SearchRootsAsync(q, ct);
        if (stage1.RootFields.Count == 0)
            return Results.Text(schema.ToString(), "text/plain");

        var pruneOn   = ctx.Request.Query["prune"] == "1"
                      || Environment.GetEnvironmentVariable("HC_SCHEMA_SLICE_PRUNE") == "1";
        var strategy  = pruneOn ? semantic : noPrune;
        var decision  = await strategy.ResolveAsync(stage1, schema, ct);

        var sliced    = SchemaSliceEmitter.Emit(schema, decision);
        return Results.Text(sliced, "text/plain");
    });
```

ASCII flow:

```
GET /graphql/schema?q=...
        |
        v
  +-----------------+  no q?           +-------------------+
  |  parse request  |----------------> | return full SDL   |
  +-----------------+                  +-------------------+
        |
        v
  +-----------------+   slice provider absent
  |  Stage 1 search |---------------> full SDL
  +-----------------+
        | rootFields
        v
  +------------------+  empty
  |  fallback check  |---------------> full SDL
  +------------------+
        |
        v
  +-------------------+  prune off (default)
  |  pick strategy    |-----------+
  +-------------------+            \
        | prune on                  v
        v                       +-----------------+
  +-------------------+         | NoPruning       |
  | SemanticPruning   |         |  decision =     |
  |  Stage 2 per type |         |  rootFields +   |
  +-------------------+         |  full closure   |
        |                       +-----------------+
        v                                  |
  +-----------------------------+   <------+
  | SchemaSliceEmitter (AST)    |
  +-----------------------------+
        |
        v
  text/plain SDL
```

---

## 8. Fallbacks

| Condition | Behavior |
|---|---|
| No `q` | Full SDL. |
| OpenAI key absent | Full SDL. |
| `q` empty after normalization | Full SDL. |
| Stage 1 returns zero root fields | Full SDL. |
| Stage 1 sparse/low-confidence | Rollup deep-search through `ReverseMap`. |
| Stage 2 enabled but per-type sweep zero | Keep all fields for that type. |
| Embedding fails | Catch, log, full SDL. Never 5xx. |
| Snapshot fingerprint mismatch mid-request | Filter-by-fingerprint isolates safely. |
| `q` too long | 400 Problem. |

Return header `X-Schema-Slice-Mode: full|sliced` so clients detect fallback.

---

## 9. Files

New:
- `src/SemanticSearch/SchemaSliceEmbeddingRecord.cs`
- `src/SemanticSearch/SchemaSliceIndexer.cs`
- `src/SemanticSearch/SchemaSliceIndexSnapshot.cs`
- `src/SemanticSearch/SchemaSliceIndexProvider.cs` (implements `ISchemaSliceSearchProvider`)
- `src/SemanticSearch/ISchemaSliceSearchProvider.cs`
- `src/SemanticSearch/Stage1Result.cs`, `PruneDecision.cs`, `TypePruneResult.cs`
- `src/SemanticSearch/IPruningStrategy.cs` + `NoPruning.cs` + `SemanticPruning.cs`
- `src/SemanticSearch/SchemaSliceEmitter.cs` (+ `SliceRewriter` nested)
- `src/SemanticSearch/SchemaSliceWarmupTask.cs`
- `src/SemanticSearch/SemanticSchemaSliceExtensions.cs`

Modified:
- `src/Gateway/Program.cs`

---

## 10. Honest Weaknesses

1. Two indices double embed cost at warmup. Trade-off accepted; same generator + store.
2. "No hits → full schema" can hide a failed `q`. Mitigation: `X-Schema-Slice-Mode` header.
3. `IsRootChild` denormalized — if root type names ever change, re-index. Acceptable.
4. AST rewrite O(N) of whole SDL per request. Cache later if needed.
5. Stage 2 recursion has no global budget. Add `MaxTotalPruneCalls` before turning Stage 2 on in prod.
6. `TypeIdentityFields` heuristic — `@key`/`@id` based. Some schemas use `code` etc. without directives. Mitigation: `AlwaysKeepFields` config in v2.
7. `Microsoft.Extensions.VectorData` filter expression support varies by provider. If a future provider only supports equality on indexed fields, denormalize `IsRootChild` more aggressively.
8. Concurrency between warmup and request: endpoint must `await` snapshot or fall back. Default to full SDL during warm window — avoids surprising 503s.
