# Endpoint Approach: Minimal

**Status:** Design.
**Scope:** `GET /graphql/schema` (full SDL) and `GET /graphql/schema?q=<text>` (sliced SDL by relevance).
**Posture:** The most direct realization of the user's described algorithm. Embed once, take top-K, fold paths up to Query, pick a small root-field set, emit closure. No score-vote machinery, no multi-stage re-querying.

---

## 1. North Star

The whole pipeline reduces to four operations:

1. **Embed** the user's `q`.
2. **Vector search** against a NEW collection holding per-member chunks.
3. **Fold** each hit upward via a precomputed parent map until we hit a Query root field.
4. **Emit** an SDL containing exactly: the picked Query root fields + transitive type closure.

Everything else (chunk shape, dimensions, score aggregation, N picking) is a knob on one of those four steps. We pick concrete values now and defend them; we do not punt.

---

## 2. New Index: What's Stored

Single record type. Mirrors `SchemaEmbeddingRecord` but enriched with the fields the slicing path needs. We do NOT try to retrofit the existing record; we want the indices to be independent.

### `SchemaSliceEmbeddingRecord` (new, in `src/SemanticSearch/`)

| Property | Type | Purpose |
|---|---|---|
| `Id` | `string` (VectorStoreKey) | Stable per (kind, coordinate). Format: `"{kindByte}|{coordinate}"`. Enables hash-based dedup on rewarm. |
| `Fingerprint` | `string`, indexed | Schema fingerprint. Filter at query time. |
| `Kind` | `string` ("Type" \| "Field" \| "InputField" \| "EnumValue") | Filter-friendly. |
| `Coordinate` | `string` | The canonical address. |
| `ParentTypeName` | `string` | Denormalized parent type name. |
| `RootAnchors` | `string` (comma-joined) | Precomputed list of Query root field coordinates this member is reachable from. |
| `IsRootChild` | `bool`, indexed | `true` iff the chunk's coordinate is a direct `Query.*` field. |
| `Text` | `string` | The embedded text. |
| `TextHash` | `string` | xxHash64 of `Text`. |
| `Embedding` | `ReadOnlyMemory<float>` (1536) | Same generator, same dims as existing index. |

### Why `RootAnchors` lives on the record

Precompute path-to-root at warmup, stuff the answer onto every record. Reasons:

- **One fold per hit, no BFS.** At query time `hit → Query root field set` is a dictionary lookup. With `RootAnchors` on the record we get that without even touching the parent map for the common case.
- **The parent map is still there** (for v2 and edge cases where `RootAnchors` is empty).
- Bounded: in real schemas a type has a small number of root anchors (typically 1–5). Cap at 8.

---

## 3. In-Memory Parent Map

Lives on a new `SchemaSliceIndexSnapshot` alongside the vector collection. Frozen at warmup; swapped atomically.

```csharp
public sealed class SchemaSliceIndexSnapshot : IDisposable
{
    string Fingerprint { get; }
    VectorStoreCollection<string, SchemaSliceEmbeddingRecord> Collection { get; }
    SemanticSchemaSearchOptions FrozenOptions { get; }
    FrozenSet<string> RootTypeNames { get; }
    string QueryTypeName { get; }

    FrozenDictionary<string, string> CoordinateToParentType { get; }
    FrozenDictionary<string, FrozenSet<string>> TypeToDeclaredFields { get; }
    FrozenDictionary<string, FrozenSet<string>> TypeToAnchoringRootFields { get; }
    FrozenDictionary<string, FrozenSet<string>> CoordinateToAnchoringRootFields { get; }
    FrozenDictionary<string, SchemaCoordinate[]> ReverseMap { get; }

    public List<SchemaCoordinatePath> FindPathsToRoot(SchemaCoordinate c, int maxPaths, CancellationToken ct);
}
```

**Building anchors:** one BFS per Query root field, walking forward through return-type and input-type edges. Memory: O(schema × avg-anchors). Single-digit MB for a 500-type / 5k-field schema.

**Mutation/Subscription:** skipped from anchor computation in v1.

---

## 4. Indexing Flow (warmup)

```
                                 ┌─────────────────────────────┐
                                 │ IRequestExecutorWarmupTask  │
                                 │  SchemaSliceWarmupTask      │
                                 └──────────────┬──────────────┘
                                                │ executor.Schema
                                                ▼
                                 ┌─────────────────────────────┐
                                 │  SchemaFingerprinter        │  (shared)
                                 └──────────────┬──────────────┘
                                                │
                                                ▼
                                 ┌─────────────────────────────┐
                                 │  SchemaSliceIndexer.Index() │
                                 │  - walk types & fields      │
                                 │  - emit Type + Field +      │
                                 │    InputField + EnumValue   │
                                 │    chunks (NO edges)        │
                                 │  - build raw parent map     │
                                 └──────────────┬──────────────┘
                                                │
                                                ▼
                                 ┌─────────────────────────────┐
                                 │  Forward-BFS from each      │
                                 │  Query.* root field →       │
                                 │  RootAnchors per coordinate │
                                 └──────────────┬──────────────┘
                                                │
                          ┌─────────────────────┼─────────────────────┐
                          ▼                                           ▼
              ┌─────────────────────┐                       ┌─────────────────────┐
              │ Upsert records to   │                       │ Build               │
              │ new collection      │                       │ SchemaSliceIndex-   │
              │ "hc_schema_slice__  │                       │ Snapshot (frozen)   │
              │  {dims}"            │                       └──────────┬──────────┘
              │ - reuse if TextHash │                                  │
              │   matches existing  │                                  │
              │ - embed in batches  │                                  │
              │ - delete orphans    │                                  │
              └──────────┬──────────┘                                  │
                         │                                             │
                         └─────────────┬───────────────────────────────┘
                                       ▼
                          ┌─────────────────────────────┐
                          │ Interlocked.Exchange swap   │
                          │ old snapshot disposed after │
                          │ 30s grace                   │
                          └─────────────────────────────┘
```

Chunker: copy `SchemaIndexer.cs`'s text templates wholesale, remove the EdgeChunk branch. The `Console.WriteLine` in `BuildEdgeChunk` (existing line 229) is a bug in the existing indexer — irrelevant because we don't copy it.

Collection name: `hc_schema_slice__{dims}`. Same `VectorStore` instance as existing.

---

## 5. Query Flow (with `q`)

```
GET /graphql/schema?q=<text>
        │
        ▼  validate (length); empty q → full SDL
        │
        ▼  embed q (single call)
        │
        ▼  vector search k=40, filter Fingerprint
        │
        ▼  fold-to-root using RootAnchors per hit (fallback: CoordinateToAnchoringRootFields)
        │
        ▼  per-root score = max(hit scores), tiebreaker = hit count
        │
        ▼  pick top-N: cap=8, threshold=0.55*topScore, min=1
        │
        ▼  build type closure on live schema (BFS through return/arg types)
        │
        ▼  AST rewrite: parse SDL → drop nodes not in (Query|closure) → print
        │
        ▼  return text/plain
```

### Aggregation: max + count tiebreaker

- Trust cosine similarity, do not invent re-ranking math.
- Mean dilutes; sum biases to big subgraphs.
- Max preserves the raw top hit's signal; count tiebreaker is a tiny nudge.

### Picking N: adaptive 1..8

- Hard cap of 8.
- Relative threshold `score >= 0.55 * topScore`.
- Min of 1 if anything matched.

### K = 40

Single-shot retrieval. No pagination. 40 gives enough redundancy for the count tiebreaker without too much noise.

### Type closure on the **live** schema

Avoids any consistency window between index and live schema. The frozen `TypeToDeclaredFields` map exists for rewriter convenience.

---

## 6. SDL Emission

**Choice: AST rewrite via `SyntaxRewriter`.** HC has no built-in subset-projection API.

### `SchemaSliceRewriter : SyntaxRewriter`

Takes:
- `HashSet<string> reachableTypes`
- `HashSet<(string TypeName, string FieldName)> queryFieldsToKeep`
- `HashSet<string> usedDirectiveNames`

Rules:

| AST node | Rule |
|---|---|
| `ObjectTypeDefinitionNode` named `Query` | Filter `.Fields` to those in `queryFieldsToKeep`. Drop if empty. |
| `ObjectTypeDefinitionNode` named `Mutation` or `Subscription` | **Drop entirely in v1.** |
| Other `ObjectTypeDefinitionNode` | Keep iff `reachableTypes.Contains(name)`. |
| `InterfaceTypeDefinitionNode` / `UnionTypeDefinitionNode` / `EnumTypeDefinitionNode` | Keep iff reachable. |
| `ScalarTypeDefinitionNode` | Keep iff reachable AND not built-in. |
| `InputObjectTypeDefinitionNode` | Keep iff reachable. |
| `DirectiveDefinitionNode` | Keep iff in `usedDirectiveNames`. |
| `SchemaDefinitionNode` | Rewrite operation types: keep only `query: Query`. |

### Empty match case

Return the full SDL with HTTP 200 + header `X-Schema-Slice: full`. An LLM benefits more from "here's everything" than from an error.

### Directives

Two-pass: walk the chosen AST nodes after rewriting, collect every `DirectiveNode.Name.Value`, then filter `DirectiveDefinitionNode`s.

---

## 7. Endpoint Wiring

Location: `src/Gateway/Program.cs`, between `app.MapGraphQL()` (line 82) and the `MapGet("/openapi/v1.json", ...)` block.

```csharp
app.MapGet(
    "/graphql/schema",
    async (
        IRequestExecutor executor,
        HttpContext ctx,
        SchemaSliceIndexProvider? slicer,   // nullable if OpenAI key absent
        CancellationToken ct
    ) =>
    {
        var q = ctx.Request.Query["q"].ToString();

        if (string.IsNullOrWhiteSpace(q) || slicer is null)
            return Results.Text(executor.Schema.ToString(), contentType: "text/plain");

        try
        {
            var result = await slicer.SliceAsync(executor.Schema, q, ct);
            ctx.Response.Headers["X-Schema-Slice"] = result.Mode;
            return Results.Text(result.Sdl, contentType: "text/plain");
        }
        catch (SearchQueryTooLargeException)
        {
            return Results.Problem(statusCode: 400, title: "Query too long");
        }
        catch (InvalidOperationException)
        {
            return Results.Problem(statusCode: 503, title: "Schema index warming up");
        }
    });
```

### DI

New extension `AddSemanticSchemaSlice(...)` reuses `IEmbeddingGenerator` and `VectorStore` singletons. Reuses `SemanticSchemaSearchOptions`.

### Status codes

- 200: success (full or sliced).
- 400: malformed query.
- 503: index not yet warmed.

---

## 8. V1 vs V2

**V1 uses today:**
- `CoordinateToAnchoringRootFields` — the precomputed anchors.
- `TypeToDeclaredFields` — convenient during closure walk.
- `ReverseMap` + `FindPathsToRoot` — fallback only.

**V2 has at hand without rebuilding:**
- Per-field pruning inside chosen root return types.
- Multi-hop expansion.
- Mutation/Subscription inclusion.

---

## 9. File Layout

New (in `src/SemanticSearch/`):

| File | Purpose |
|---|---|
| `SchemaSliceEmbeddingRecord.cs` | Vector record. |
| `SchemaSliceIndexer.cs` | Walks schema, emits Type/Field/InputField chunks + maps. |
| `SchemaSliceIndexSnapshot.cs` | Frozen maps + collection handle. |
| `SchemaSliceIndexProvider.cs` | Orchestrator: `EnsureIndexAsync`, `SliceAsync`. |
| `SchemaSliceRewriter.cs` | `SyntaxRewriter` subclass. |
| `SchemaSliceWarmupTask.cs` | `IRequestExecutorWarmupTask`. |
| `SchemaSliceResult.cs` | `record SliceResult(string Sdl, string Mode)`. |

Modified:

| File | Change |
|---|---|
| `src/SemanticSearch/SemanticSchemaSearchExtensions.cs` | Add `AddSemanticSchemaSlice` extension. |
| `src/Gateway/Program.cs` | Call extension + `MapGet("/graphql/schema", ...)`. |

No changes to existing `SchemaIndexer.cs`, `SchemaIndexSnapshot.cs`, etc. Zero risk to existing semantic introspection.

---

## 10. Service Signatures

```csharp
internal sealed class SchemaSliceIndexProvider(
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    VectorStore vectorStore,
    IOptionsMonitor<SemanticSchemaSearchOptions> optionsMonitor)
{
    internal Task EnsureIndexAsync(ISchemaDefinition schema, CancellationToken ct);
    public Task<SliceResult> SliceAsync(ISchemaDefinition schema, string q, CancellationToken ct);
}

internal static class SchemaSliceIndexer
{
    public static SchemaSliceIndexResult Index(ISchemaDefinition schema);
}

internal sealed class SchemaSliceRewriter : SyntaxRewriter
{
    public SchemaSliceRewriter(
        HashSet<(string Type, string Field)> queryFieldsToKeep,
        HashSet<string> reachableTypes,
        HashSet<string> usedDirectiveNames);

    public DocumentNode Rewrite(DocumentNode document);
}

public record SliceResult(string Sdl, string Mode);
```

---

## 11. Why This and Not the Obvious Alternatives

- **Vs. "reuse existing index"**: existing has edge chunks (noise), no `RootAnchors`, paginated `ISchemaSearchProvider` contract. Sharing infra (embedder, vector store, fingerprinter) covers reuse value; sharing the index conflates two retrieval problems.
- **Vs. score-vote / multi-stage**: tests whether the user's instinct (fold hits to root fields) is sufficient. Adding machinery hides the diagnosis if it isn't.
- **Vs. runtime-schema slicing (no AST)**: `ISchemaDefinition` is immutable. AST rewrite is 100 lines and correct by construction.
- **Vs. JSON response**: user asked for SDL. SDL is the universal interchange format.

---

## 12. Honest Weaknesses

1. **0.55 threshold is magic.** Expose as config knob.
2. **Full type closure is sometimes huge.** Accepted ("for now").
3. **`RootAnchors` denormalization** couples records to schema topology. Mitigated by fingerprint invalidation.
4. **No mutation/subscription** in v1.
5. **No JSON variant.** Mitigation: `X-Schema-Slice-Roots` response header.
6. **AST round-trip cost** 50–200ms on big schemas. Mitigation: cache parsed `DocumentNode` by fingerprint.
7. **Anchors can include "broad" root fields.** Count tiebreaker helps slightly.
8. **`TextHash` reuse may not catch anchor-only changes.** **CRITICAL FIX:** in `UpsertChunksAsync`, reuse only when both `TextHash` AND `RootAnchors` match. Otherwise upsert without re-embedding.

---

## 13. Implementation Gotcha to Flag Loudly

Existing `SemanticSchemaSearchProvider.UpsertChunksAsync` decides reuse on `TextHash` alone. For the slice provider, `RootAnchors` is on the record but **not in the embedded text**. So if anchors change but text doesn't, naive reuse skips upsert and snapshot anchors go stale.

Fix: compare BOTH `TextHash` AND `RootAnchors` string for reuse decision. If text matches but anchors changed: upsert without re-embedding (cheap).
