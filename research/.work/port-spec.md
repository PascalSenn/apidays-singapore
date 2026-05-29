# seeded-typetree-v2 Port Specification for C# / HotChocolate

**Target Platform:** C# (.NET 8+) / HotChocolate GraphQL server

**Source:** TypeScript implementation at `/Users/pascalsenn/embedder/lib/explore/strategies/seeded-typetree-v2.ts` (and supporting files)

**Date:** 2026-05-21

---

## 1. Algorithm Overview

`seeded-typetree-v2` is a **pure-sequential type-first retrieval strategy**. It does not use global cosine pools or best-first search; instead, it retrieves types once, then expands fields locally per type. The strategy is designed to be fast and predictable while maintaining high recall through type-level ranking (RRF: BM25 + trigram + cosine) and mandatory paths-to-root closure.

### 1.1 Five-Stage Pipeline

1. **Lex-rank precompute** (lines 130–145 of seeded-typetree-v2.ts)
   - Build BM25 and trigram rank maps for all indexed coordinates
   - Used later to compute `lexBonus(coord)` for field scoring

2. **Type retrieval** (line 149)
   - RRF-fused ranking over per-type docs: BM25 + trigram + (optional) cosine
   - Returns top-K types (default K=15) scored by `searchTypes()` from `type-index.ts`
   - Filter: `score >= minTypeScore` (default 0)

3. **Per-type field selection** (lines 272–372)
   - For each retrieved anchor type:
     - Score that type's fields locally (cosine + lex bonus)
     - Pick top-N fields by the selected `pickMode` (top-k / efficiency-per-type / efficiency-global)
     - Mark the type as included in `includedTypeNames`
   - The field cost model (`fieldCost()`) is re-evaluated dynamically as types are included

4. **One-level recursion** (lines 334–351)
   - For each picked field, if the return type is object-like:
     - Retrieve its child fields and score locally
     - Pick top-M children (default M=4)

5. **Paths-to-root closure** (lines 403–420)
   - Reverse-BFS from each selected type's parent and return type
   - Ensures every selected field has a valid root path
   - Respects root preference: Query → Subscription → Mutation
   - Expands Connection/Edge wrappers by default

### 1.2 Pick Modes

The strategy supports three field-picking modes:

- **`top-k`** (default, fastest)
  - Select the top `fieldsPerType` fields by raw score
  - No cost tracking; simplest variant

- **`efficiency-per-type`** (moderate cost-awareness)
  - Per-type: pick fields where `score / cost >= efficiencyThreshold`
  - Budget: `perTypeTokenBudget` per type (default 80)

- **`efficiency-global`** (most cost-aware, for token budgets)
  - Collect all fields from all types during the type loop
  - After the type loop, sort globally by efficiency and pick until `globalTokenBudget` is reached
  - **Critical:** Re-cost each candidate at decision time using the **current** `includedTypeNames` (lines 378–395)
  - This dynamic re-costing is the key difference from per-type efficiency

---

## 2. Data Structures

The port requires the following C# equivalents. All coordinates and type names are strings; embeddings are float arrays.

### 2.1 SchemaSnapshot (core in-memory index)

**C# Type Signature (pseudocode):**

```csharp
public class SchemaSnapshot
{
    public int SchemaId { get; }
    public int ModelId { get; }
    public IndexProfile Profile { get; }
    
    // All schema members (never filtered)
    public IReadOnlyList<SchemaMember> Members { get; }
    
    // Edge metadata: coordinate → parent type, return type, cardinality, args
    public IReadOnlyDictionary<string, EdgeMetadata> Edges { get; }
    
    // Type outgoing-field count (for hub detection)
    public IReadOnlyDictionary<string, int> FanOut { get; }
    
    // Root operation types (Query, Mutation, Subscription names from schema directive)
    public Dictionary<string, string> RootTypeByOperation { get; }  // "query"|"mutation"|"subscription" → type name
    public IReadOnlySet<string> RootTypeNames { get; }
    public IReadOnlyList<string> RootTypePreference { get; }  // ["Query", "Subscription", "Mutation"] or schema's actual names
    
    // Field coordinates on root types (entry points)
    public IReadOnlyList<string> RootFields { get; }
    
    // Coordinates that have at least one indexed document under the profile
    public IReadOnlySet<string> IndexedCoordinates { get; }
    
    // Coordinates that SHOULD be indexed (by kind) but have no documents
    public IReadOnlyList<string> MissingCoordinates { get; }
    
    // Core retrieval APIs (required by seeded-typetree-v2)
    public List<KnnHit> KnnByCoordinate(float[] queryEmbedding, int k);
    public Dictionary<string, float> CosineForCoordinates(float[] queryEmbedding, IEnumerable<string> coordinates);
    
    // Synonymy edges (optional for this strategy, but part of the snapshot)
    public IReadOnlyDictionary<string, IReadOnlyList<SynonymyEdge>> SynonymyEdges { get; }
}
```

**Required for seeded-typetree-v2:**
- `Members`, `Edges`, `FanOut`, `RootTypeByOperation`, `RootTypeNames`, `RootTypePreference`, `IndexedCoordinates`
- `KnnByCoordinate(embedding, k)` — top-K coordinates by cosine distance (used only when `cosineSafetyTopK > 0`)
- `CosineForCoordinates(embedding, coords)` — fetch cosine distances for a specific coord set

**Not required for seeded-typetree-v2:**
- `MissingCoordinates`, `SynonymyEdges` (used by other strategies)

### 2.2 EdgeMetadata (per field)

```csharp
public class EdgeMetadata
{
    public string Parent { get; }           // parent type name
    public string Field { get; }            // field name
    public string Coordinate { get; }       // "Parent.field"
    public string ReturnType { get; }       // unwrapped (no ! or [])
    public bool IsList { get; }
    public bool IsNonNull { get; }
    public int RequiredArgCount { get; }    // count of args with ! type
    public int TotalArgCount { get; }
}
```

### 2.3 SchemaMember (base type for all schema elements)

```csharp
public abstract class SchemaMember
{
    public string Name { get; }
    public MemberKind Kind { get; }
    public string Coordinate { get; }
    public string? Description { get; }
}

public enum MemberKind
{
    Object,         // "object"
    Interface,      // "interface"
    Union,          // "union"
    Enum,           // "enum"
    Scalar,         // "scalar"
    Input,          // "input"
    Field,          // "field" (on object/interface)
    Arg,            // "arg" (on field)
    EnumValue,      // "enum_value"
    InputField,     // "input_field"
}
```

For fields specifically, track:
```csharp
public class FieldMember : SchemaMember
{
    public string Parent { get; }       // parent type name
    public string Type { get; }         // return type (may include ! and [])
    public List<ArgMember> Args { get; }
}
```

### 2.4 KnnHit (vector search result)

```csharp
public class KnnHit
{
    public string Coordinate { get; }
    public float CosineDistance { get; }  // distance metric; convert to similarity as: 1 - distance
}
```

### 2.5 Type Embeddings

The strategy uses two kinds of embeddings:

1. **Field/coordinate embeddings** — one per indexed coordinate
   - Retrieved via `snapshot.CosineForCoordinates(queryEmbedding, coords)` → `Dictionary<string, float>`
   - Stored in the vector database and accessed via SQL
   - Return value is cosine **distance** (not similarity); convert to similarity as `1 - distance`

2. **Type embeddings** — one per type (optional but recommended)
   - Loaded from a `type_embeddings` table: `type_name → Float32Array`
   - Used in `typeCos()` calculation (line 178–185 of seeded-typetree-v2.ts) for the parent-cos floor
   - Computed offline via embedding the type's doc (name + description + fields + paths)
   - If the table is empty, `typeCos()` returns 0 and `parentCosFloor` has no effect

---

## 3. Hyperparameters and Configuration

All parameters are validated and have sensible defaults. Use a Zod-like schema or C# data annotations for validation.

| Parameter | Type | Default | Purpose |
|-----------|------|---------|---------|
| `nodeBudget` | int | 60 | Hard cap on the number of anchor types to process (exit early if exceeded) |
| `typesTopK` | int | 15 | Number of types to retrieve in step 1 (RRF type ranking) |
| `fieldsPerType` | int | 12 | Fields per type to keep in 'top-k' mode (ignored in efficiency modes) |
| `childrenPerPickedField` | int | 4 | Max child fields per picked field in one-level recursion |
| `maxPathHops` | int | 6 | Max depth of paths-to-root (field hops from root to target) |
| `cosWeight` | float | 1.0 | Weight for cosine² in field scoring (when `scoreMode='add'`) |
| `lexWeight` | float | 5.0 | Weight for lex bonus in field scoring |
| `scoreMode` | enum | 'add' | 'add': `cos·cos² + lex·lex`; 'cos-gated': `cos·(cos·cos + lex·lex)` |
| `pickMode` | enum | 'top-k' | 'top-k' \| 'efficiency-per-type' \| 'efficiency-global' |
| `efficiencyThreshold` | float | 0.02 | Min `score / cost` ratio to include a field (efficiency modes only) |
| `perTypeTokenBudget` | int | 80 | Token budget per type (efficiency-per-type mode) |
| `globalTokenBudget` | int | 1200 | Global token budget (efficiency-global mode) |
| `parentCosFloor` | float | 1.0 | Floor multiplier: `effCos = max(cos, parentCosFloor · typeCos(parent))` |
| `unwrapConnections` | bool | true | When checking cost or inclusion, treat `*Connection` / `*Edge` as their wrapped type |
| `minTypeScore` | float | 0 | Skip types with RRF score below this threshold |
| `cosineSafetyTopK` | int | 0 | Add top-K global cosine seeds to the slice (safety net; 0 = off) |
| `pathsToRoot.mode` | enum | 'on' | 'on' or 'off' — enable/disable the paths-to-root closure |
| `pathsToRoot.maxPathsPerType` | int | 5 | Max paths per target type in closure |
| `pathsToRoot.maxDepth` | int | 6 | Max depth per path in closure |
| `pathsToRoot.includeMutationPaths` | bool | false | Include Mutation root paths (usually false for read-shaped queries) |
| `pathsToRoot.expandConnectionWrappers` | bool | true | Expand connection wrappers in closure (recommended true) |

**Configuration constraints:**
- `nodeBudget ∈ [1, 300]`
- `typesTopK ∈ [1, 50]`
- `fieldsPerType ∈ [1, 20]` (ignored in efficiency modes)
- `childrenPerPickedField ∈ [0, 10]`
- `maxPathHops ∈ [1, 8]`
- `cosWeight, lexWeight ∈ [0, 20]`
- `efficiencyThreshold ∈ [0, 10]`
- `parentCosFloor ∈ [0, 1]`
- `cosineSafetyTopK ∈ [0, 50]`

---

## 4. RRF Type Retrieval (Step 1)

### 4.1 RRF Formula

Reciprocal Rank Fusion combines three rankings into a single score:

```
score(type) = Σ 1 / (RRF_K + rank_i + 1)
```

where `RRF_K = 60` (constant), and `rank_i ∈ {0, 1, 2, ...}` is the 0-based rank in each sub-ranking.

Three sub-rankings are computed:
1. **BM25 score over type-docs**
2. **Trigram score over type-name + field-name tokens**
3. **Cosine similarity over type embeddings** (if embeddings exist; otherwise omitted)

### 4.2 Type Document Structure

Per type, a single "type doc" is built (see `type-index.ts` lines 103–126):

```
TypeName — <type description (truncated to 200 chars)>

Fields:
  fieldName: ReturnType  <field description (truncated to 80 chars)>
  ...

Reachable via:
  - Query.foo.path.to.type
  - Query.bar.another.path
```

The "Reachable via:" section lists up to 8 shortest root paths to the type (computed via reverse-BFS).

### 4.3 Type-Doc Retrieval Filtering

Exclude from type retrieval (lines 199–210):
- Mutation root type (e.g., `Mutation` itself)
- Subscription root type (e.g., `Subscription` itself)
- Types ending in `Connection` or `Edge` (wrapper types — their base type is kept)
- Query root is **kept** (some questions need root-level fields like `Query.search`)

### 4.4 BM25 over Type Docs

**Parameters:**
- K1 = 1.5, B = 0.75 (standard BM25 defaults; see `type-index.ts` lines 28–29)
- Token length floor = 2 (drop single-char tokens)
- Tokenization: split camelCase (e.g., `Repository.stargazerCount` → ["repository", "stargazer", "count"])

**Algorithm:**
1. Tokenize each type doc
2. Compute term frequency (TF) per token per doc
3. Compute inverse document frequency (IDF) per token: `log(1 + (N - df + 0.5) / (df + 0.5))`
4. For each query token, score each doc via the BM25 formula

### 4.5 Trigram over Type Names and Field Names

**Parameters:**
- Token length floor = 3 (drop tokens shorter than 3 chars)
- Postings cap = 800 (limit posting list per trigram to protect against common subwords)

**Algorithm:**
1. For each type: extract type-name tokens + field-name tokens
2. For each token: decompose into anchored trigrams (e.g., `"stars"` → `["^st", "sta", "tar", "ars", "rs$"]`)
3. Per trigram: compute IDF as `log(1 + N / (1 + df))` where df = document frequency
4. For query: tokenize identically, decompose into trigrams, score each doc by sum of matching-trigram weights

Weight per trigram match: `token_norm × idf` where `token_norm = 1 / √(num_trigrams)`.

### 4.6 Cosine Similarity over Type Embeddings

Only applied when:
1. Per-type embeddings exist in the `type_embeddings` table
2. Query embedding is provided

For each type with an embedding, compute cosine similarity between the query embedding and the type embedding:

```
cos_sim(query, type) = (query · type) / (‖query‖ × ‖type‖)
```

Rank types by cosine similarity (highest first).

### 4.7 RRF Fusion

Combine three rankings:

```csharp
var rrf = new Dictionary<string, float>();
for (int i = 0; i < bmRanked.Length; i++) {
    var type = bmRanked[i];
    rrf[type] = rrf.GetValueOrDefault(type, 0f) + 1f / (60f + i + 1f);
}
for (int i = 0; i < triRanked.Length; i++) {
    var type = triRanked[i];
    rrf[type] = rrf.GetValueOrDefault(type, 0f) + 1f / (60f + i + 1f);
}
// if cosine embeddings exist:
for (int i = 0; i < cosRanked.Length; i++) {
    var type = cosRanked[i];
    rrf[type] = rrf.GetValueOrDefault(type, 0f) + 1f / (60f + i + 1f);
}
```

Sort by RRF score (descending), take top `topK` (default 15).

---

## 5. Field Scoring (Step 3)

### 5.1 Cosine and Lexical Signals

Each field is scored by two signals:

1. **Cosine similarity** — distance from query embedding to field embedding (via vector DB)
   - Converted to similarity: `cosine = 1 - cosineDistance`
   - Cached locally during the type loop

2. **Lexical bonus** — how well the field's tokens match the query
   - Computed as: `lexBonus(coord) = max(1 / log₂(2 + bm25_rank), 1 / log₂(2 + tri_rank))`
   - Both BM25 and trigram ranks are precomputed for all coords in step 1
   - If a coord has no BM25 hit, `bm25_rank` is undefined; contribute 0
   - Similarly for trigram rank

### 5.2 Parent-Cosine Floor

When `parentCosFloor > 0`, apply:

```
effCos = max(cos[field], parentCosFloor × typeCos(parent))
```

where:
- `cos[field]` is the field's own cosine similarity to the query
- `typeCos(parent)` is the cosine similarity of the **parent type's embedding** to the query (computed via dot product in line 171–175)
- `parentCosFloor ∈ [0, 1]`; default is 1.0

Intuition: parent types have richer embeddings (all field names + descriptions + paths), so they often have higher cosine to the query than individual generic-named fields. This floor prevents weak field cosines from being discarded when the parent is clearly relevant.

**Note:** If type embeddings don't exist, `typeCos(parent)` returns 0, and this floor has no effect.

### 5.3 Combined Score

After computing `effCos` and `lexBonus`, combine them:

```csharp
// scoreMode = 'add' (default, recommended)
float score = cosWeight × (effCos × effCos) + lexWeight × lex;

// scoreMode = 'cos-gated' (alternative)
float score = effCos × (cosWeight × effCos + lexWeight × lex);
```

With defaults `cosWeight=1.0` and `lexWeight=5.0`:

- **'add':** `score = effCos² + 5 × lex`
- **'cos-gated':** `score = effCos × (effCos + 5 × lex)`

The 'add' mode is current default and recommended (simpler, clearer interpretation).

---

## 6. Field Cost Model (Step 3)

The cost model estimates how many SDL tokens a field adds to the final slice. Costs are used in efficiency modes to avoid overly-expensive fields and to track budget consumption.

### 6.1 Cost Table

| Case | Cost | Notes |
|------|------|-------|
| Scalar return type | 1 | Cheap; just the field signature |
| Enum return type | 2 | Small enum values list |
| Object, return type **already included** | 1 | Just the edge, no new type declaration |
| Connection wrapper, wrapped type **already included** | 2 | Small Connection fields, wrapped already has SDL |
| Interface return type (new) | 6 | New interface declaration + implementations |
| Union return type (new) | 6 | New union declaration + members |
| Object return type (new) | 8 | New object declaration + fields |
| Connection wrapper (new) | 10 | Both Connection wrapper + wrapped type declaration |
| Return type is `Mutation` or `Subscription` | 999 | Hard exclude (write operations not allowed) |

### 6.2 Cost Computation Algorithm

```csharp
float FieldCost(string coordinate)
{
    var edge = snapshot.Edges[coordinate];
    if (edge == null) return 1;
    
    // Hard exclude mutation/subscription
    if (edge.ReturnType == "Mutation" || edge.ReturnType == "Subscription") 
        return 999;
    
    // Known target: type already in the slice
    if (includedTypeNames.Contains(edge.ReturnType)) 
        return 1;
    
    // Connection unwrap: check if wrapped type is included
    if (config.UnwrapConnections) {
        var unwrapped = UnwrapConnection(edge.ReturnType);
        if (unwrapped != null && includedTypeNames.Contains(unwrapped)) 
            return 2;
    }
    
    // New type — cost depends on its kind
    var targetKind = typeKindByName[edge.ReturnType] ?? "scalar";
    
    // Connection that also pulls in a wrapped type (doubly expensive)
    if (config.UnwrapConnections && UnwrapConnection(edge.ReturnType) != null) {
        return targetKind == "object" ? 10 : (targetKind == "enum" ? 2 : 1);
    }
    
    return targetKind switch {
        "scalar" => 1,
        "enum" => 2,
        "interface" => 6,
        "union" => 6,
        "object" => 8,
        _ => 1,
    };
}
```

**Key insight:** The cost is recomputed at decision time using the **current** `includedTypeNames`. This enables dynamic budget tracking in efficiency-global mode (lines 378–395).

### 6.3 Unwrap Connections

Helper function (lines 187–192):

```csharp
string? UnwrapConnection(string typeName)
{
    if (typeName.EndsWith("Connection")) 
        return typeName.Substring(0, typeName.Length - 10);
    if (typeName.EndsWith("Edge")) 
        return typeName.Substring(0, typeName.Length - 4);
    return null;
}
```

### 6.4 Track Included Types

Whenever a field is picked, mark its return type (and wrapped type if applicable) as included:

```csharp
void MarkTypeIncluded(string typeName)
{
    includedTypeNames.Add(typeName);
    if (config.UnwrapConnections) {
        var unwrapped = UnwrapConnection(typeName);
        if (unwrapped != null) 
            includedTypeNames.Add(unwrapped);
    }
}
```

---

## 7. Efficiency-Global Picking (Step 3, `pickMode='efficiency-global'`)

This is the **most cost-aware** picking mode. It is more complex than 'top-k' and 'efficiency-per-type' because it requires two passes: collect during the type loop, then decide globally.

### 7.1 Collection Phase (during type loop, lines 307–320)

For each anchor type's scored fields:

1. Prefilter on a **quality floor**: `score < efficiencyThreshold × cost` → skip
2. Collect all survivors into `globalCandidates` with their score and cost
3. Mark the type as included (for subsequent cost calculations)
4. Store a tentative set of top-6 fields per type (for paths-to-root and recursion to use)

```csharp
foreach (var hit in typeHits) {
    var typeFields = typeIndex.FieldsByType[hit.Type] ?? [];
    GetCosineSim(typeFields);
    var scored = typeFields
        .Select(f => new { Coord = f, Score = FieldScore(f) })
        .OrderByDescending(x => x.Score)
        .ToList();
    
    MarkTypeIncluded(hit.Type);
    
    // Collect for global step
    foreach (var s in scored) {
        float cost = FieldCost(s.Coord);
        if (s.Score < config.EfficiencyThreshold * cost) continue;  // quality floor
        globalCandidates.Add(new GlobalCandidate {
            Type = hit.Type,
            Coord = s.Coord,
            Score = s.Score,
            Cost = cost,
            Eff = s.Score / cost,
        });
    }
    
    // Tentative selection for paths-to-root / recursion
    var pickedFields = scored.Take(6).Select(x => x.Coord).ToList();
    foreach (var c in pickedFields) {
        var edge = snapshot.Edges[c];
        if (edge != null) MarkTypeIncluded(edge.ReturnType);
    }
}
```

### 7.2 Global Picking Phase (lines 378–395)

After the type loop, execute the global pick:

```csharp
if (config.PickMode == "efficiency-global" && globalCandidates.Count > 0) {
    globalCandidates.Sort((a, b) => b.Eff.CompareTo(a.Eff));
    
    int used = 0;
    foreach (var c in globalCandidates) {
        // RE-COST: types may have been added during recursion or paths-to-root
        float currentCost = FieldCost(c.Coord);
        float currentEff = c.Score / currentCost;
        
        // Apply threshold (may have dropped since collection)
        if (currentEff < config.EfficiencyThreshold) continue;
        
        // Budget gate (do not break — others may differ in cost)
        if (used + currentCost > config.GlobalTokenBudget) continue;
        
        if (!selectedCoords.Contains(c.Coord)) {
            selectedCoords.Add(c.Coord);
            used += currentCost;
            
            var edge = snapshot.Edges[c.Coord];
            if (edge != null) MarkTypeIncluded(edge.ReturnType);
        }
    }
    
    trace.Add(new TraceEvent {
        Kind = "seed",
        Coordinate = $"__global_pick__=used={used}/{config.GlobalTokenBudget}",
    });
}
```

**Critical insight:** The `currentCost` is recomputed at decision time (not at collection time) because `includedTypeNames` may have grown during recursion or paths-to-root. This ensures that KNOWN_TARGET edges (cost=1) are properly credited.

---

## 8. Paths-to-Root Closure (Step 5)

### 8.1 Reverse-BFS Algorithm

From each selected type, perform reverse-BFS to find shortest paths back to a root operation type (Query / Subscription / Mutation).

**Input:**
- `targetTypes`: set of types to find roots for
- `expandConnectionWrappers`: if true, also expand each type T with T+Connection and T+Edge (if they exist)

**Algorithm outline (from `paths-to-root.ts` lines 91–174):**

1. Build reverse-adjacency map: `returnType → [(fieldCoord, parentType), ...]`
2. For each target type (with wrappers expanded):
   a. Initialize BFS queue with `{type: targetType, pathReverse: [], depth: 0}`
   b. Process queue in FIFO order:
      - If depth >= maxDepth, skip
      - For each incoming edge (parentType, fieldCoord):
        - If parent is a root type, push result: `path = [fieldCoord, ...]` (reversed to root → target order)
        - Otherwise, push next BFS item onto queue
   c. Deduplicate results by path; collect up to `maxPaths` per type

**Root preference order** (lines 165–171):
1. Query root (read-shaped, most common)
2. Subscription root (real-time, often available)
3. Mutation root (write-shaped, usually excluded)

When multiple roots can reach a target type, rank paths by:
1. Root type preference (query first)
2. Path length (shortest first)
3. Lexicographic order (tie-breaker)

### 8.2 Mutation Path Exclusion

When `includeMutationPaths=false` (default):
- Drop all paths whose root type is the Mutation root
- Even if the type has no Query/Subscription paths (hard exclusion)

When `includeMutationPaths=true`:
- Include Mutation paths

### 8.3 Connection Wrapper Expansion

When `expandConnectionWrappers=true` (default):
- For each target type T, also add:
  - `T + "Connection"` (if it exists in schema)
  - `T + "Edge"` (if it exists in schema)

This is critical for schemas using cursor-based pagination: `User` → `UserConnection` → `edges: [UserEdge]` → `node: User`.

### 8.4 Closure as Union

The closure is the **union** of all field coordinates on any path-to-root for any target type:

```csharp
var closure = new HashSet<string>();
var targets = expandConnectionWrappers 
    ? ExpandWithWrappers(snapshot, anchorTypes) 
    : anchorTypes;

foreach (var type in targets) {
    var paths = PathsToRoot(snapshot, type, options);
    foreach (var path in paths) {
        foreach (var coord in path) {
            closure.Add(coord);
        }
    }
}
```

---

## 9. Document Templates (Step 1)

The strategy uses pre-rendered document text for BM25 and trigram indexing. The main templates used are:

### 9.1 field_signature_with_description

**Applies to:** field members

**Format (from `templates.ts` lines 108–116):**

```
{Parent}.{fieldName}({arg1}: {Type1}, ...): {ReturnType}

{field description}
```

Example:
```
Query.viewer(login: String!): User

The authenticated user, or null if unauthenticated.
```

### 9.2 type_with_paths

**Applies to:** object, interface, union types

**Format (from `templates.ts` lines 250–265):**

```
{SDL definition for the type}

Reachable from:
- Query.repository.owner.repositories
- Query.user.repositories
- ...
```

Example:
```
type Repository {
  name: String!
  stargazerCount: Int!
  ...
}

Reachable from:
- Query.repository
- Query.user.repositories
```

### 9.3 arg_signature_with_description

**Applies to:** arg members

**Format (from `templates.ts` lines 119–128):**

```
{Parent}.{fieldName}({argName}: {ArgType})

{arg description}
```

Example:
```
Query.user(login: String!)

The login name of the user.
```

### 9.4 enum_value_with_description

**Applies to:** enum_value members

**Format (from `templates.ts` lines 131–139):**

```
{EnumName}.{VALUE}

{enum value description}
```

### 9.5 input_field_signature_with_description

**Applies to:** input_field members

**Format (from `templates.ts` lines 142–154):**

```
{InputType}.{fieldName}: {FieldType}

{field description}
```

---

## 10. Runtime Contract and Output

### 10.1 ExploreInput

```csharp
public class ExploreInput
{
    public SchemaSnapshot Snapshot { get; }
    public QueryBundle Query { get; }           // { text: string, embedding: float[] }
    public Dictionary<string, object> Config { get; }  // zod-validated by strategy
}
```

### 10.2 StrategyOutput

```csharp
public class StrategyOutput
{
    public List<ExplorePath> Paths { get; }
    public List<string> SelectedCoordinates { get; }  // all coords in any path (deduplicated, sorted)
    
    public class Timing
    {
        public float LookupMs { get; }  // time for type retrieval + field selection
        public float ExpandMs { get; }  // time for recursion and paths-to-root
    }
    public Timing TimingMs { get; }
    
    public string StoppedBy { get; }     // "node_budget" or "queue_empty"
    public List<TraceEvent> Trace { get; }
    
    public Dictionary<string, float> Coverage { get; }  // metadata (optional)
    public int SeedCount { get; }        // number of types that passed type retrieval
}

public class ExplorePath
{
    public List<string> Coordinates { get; }  // ordered field coords from root to leaf
    public float Score { get; }               // type retrieval score (for this path's anchor type)
}

public class TraceEvent
{
    public string Kind { get; }  // "seed", "pop", "push", "reject", "stop"
    public string Coordinate { get; }
    public List<string> Path { get; }
    public float Score { get; }
    public int Depth { get; }
    public string Reason { get; }  // for stop events
}
```

---

## 11. Known Pitfalls and Bugs to Avoid

1. **Hardcoded root type names:** Never assume root types are named "Query", "Mutation", "Subscription". Always read from `snapshot.RootTypeByOperation` (which parses the schema's `schema { query: X ... }` directive). Shopify uses `QueryRoot`, for example.

2. **Cost-function double-tracking:** The `includedTypeNames` Set must be separate from `selectedCoords`. Some fields may be marked as "included type" without being selected directly (e.g., via recursion), so cost calculations remain accurate. The TS code maintains this invariant carefully (lines 225, 287, 305–306, 318–320, 324–327, 391).

3. **Missing type embeddings:** If the `type_embeddings` table is empty, `typeCos(parent)` silently returns 0. This disables the parent-cos floor even if `parentCosFloor > 0`. The strategy gracefully degrades; this is **not** an error. Document it so implementers don't panic when seeing zero type scores during testing.

4. **Efficiency-global re-costing:** The candidate must be **re-costed** at pick time (line 383), not just at collection time. Costs change as `includedTypeNames` grows. Implementations that cache the initial cost and reuse it will produce incorrect slices.

5. **Cosine distance vs. similarity:** The vector DB returns cosine **distance** (typically 0–1, where 0 = identical, 1 = orthogonal). Convert to similarity as `1 - distance`. The strategy's inline dot-product compute (lines 171–176) returns cosine similarity directly (0–1, where 0 = unrelated, 1 = identical). Be consistent.

6. **BM25 and trigram rank = 1-indexed:** When a coord appears at rank 1 in BM25, its index is 0 in the sorted list, but the formula uses `1 / log2(2 + rank + 1)` where rank is 1-indexed. Line 135 iterates with `(h, i) → lexBm25Rank.set(h.coord, i + 1)`, so rank is indeed 1-indexed.

7. **Paths-to-root with Query-only schemas:** Some schemas (unusual but valid) may have no Query root type (e.g., a schema with only Mutation and Subscription). The closure logic (lines 98–103) will gracefully fall back to other roots or return empty paths. Handle this gracefully; don't assume Query exists.

8. **Token-overlap filtering in synonymy:** The strategy does not currently use synonymy edges (`snapshot.synonymyEdges`), so this pitfall is deferred. But future variants will need to guard against semantically-close fields that have no token overlap.

---

## 12. What We're NOT Porting

The following features are out of scope for the C# port:

- **Other strategies** (`seeded-lex`, `best-first`, `pure-knn`, `seeded-typetree-v1`, etc.)
- **Variants system** (augmenters, critics, rerankers, query expansion)
- **Next.js UI** (dashboard, visualization)
- **Eval framework** (test harness, metrics computation)
- **SQLite-vec storage** (we use HotChocolate's MEAI `VectorStoreCollection` instead, or a compatible vector DB)
- **Per-coordinate embedding caching to SQL** (we assume the vector DB is already populated)
- **RSL-SQL augmentation** (bidirectional slice refinement)
- **CRAG criticism** (precision+recall judging)
- **Cross-encoder reranking** (RRF reordering of paths)

---

## 13. References

**TypeScript Source Files:**
- `seeded-typetree-v2.ts` (main strategy file) — lines 123–436
- `type-index.ts` (type retrieval, RRF) — lines 330–406
- `snapshot.ts` (in-memory index) — lines 62–252
- `bm25.ts` (lexical index) — lines 138–171
- `trigram.ts` (morphological index) — lines 143–186
- `paths-to-root.ts` (closure) — lines 91–231
- `profiles.ts` (index profiles) — lines 24–35
- `templates.ts` (document rendering) — lines 108–265
- `types.ts` (type definitions) — full file
- `run.ts` (orchestrator) — lines 94–

**User-Supplied Specification:**
- Research document (§4.1–§5): five stages, hyperparameters, field cost table, RRF formula, etc.

**Production Configuration (from defaultConfig in seeded-typetree-v2.ts, lines 107–119):**
- `nodeBudget: 60`
- `typesTopK: 15`
- `fieldsPerType: 12`
- `childrenPerPickedField: 4`
- `maxPathHops: 6`
- `cosWeight: 1.0`
- `lexWeight: 5.0`
- `scoreMode: 'add'`
- `pickMode: 'top-k'`
- `efficiencyThreshold: 0.04`
- `perTypeTokenBudget: 80`
- `globalTokenBudget: 800`
- `parentCosFloor: 0`
- `unwrapConnections: true`
- `cosineSafetyTopK: 0`
- `pathsToRoot: { mode: 'on', maxPathsPerType: 5, maxDepth: 6, includeMutationPaths: false, expandConnectionWrappers: true }`

---

## 14. Implementation Checklist

- [ ] Define C# data classes for `SchemaSnapshot`, `EdgeMetadata`, `SchemaMember`, `MemberKind`, `KnnHit`
- [ ] Implement BM25 tokenizer and IDF formula
- [ ] Implement trigram tokenizer and anchor-based decomposition
- [ ] Implement RRF fusion (1 / (60 + rank + 1)) for three rankings
- [ ] Load per-type embeddings from database (optional; graceful fallback if empty)
- [ ] Implement `FieldScore()` with cosine, lex bonus, parent-cos floor, scoreMode='add'|'cos-gated'
- [ ] Implement `FieldCost()` with cost table, Connection unwrap, includedTypeNames tracking
- [ ] Implement three pick modes: top-k, efficiency-per-type, efficiency-global
- [ ] **Critical:** Implement re-costing in efficiency-global phase
- [ ] Implement `MarkTypeIncluded()` with Connection expansion
- [ ] Implement reverse-BFS for paths-to-root
- [ ] Implement root-preference ranking (Query → Subscription → Mutation, then length, then lex)
- [ ] Implement closure union
- [ ] Test edge cases: Mutation-only schemas, Query-only schemas, missing type embeddings
- [ ] Validate all hyperparameters against declared ranges
- [ ] Integrate with HotChocolate server (handle introspection queries, build snapshots)

