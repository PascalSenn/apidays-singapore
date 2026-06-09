namespace HotChocolate.SemanticSearch;

/// <summary>
/// Numeric tunables for <see cref="SeededTypeTreeStrategy"/>. No modes — a single
/// code path, configured purely by cosine thresholds and budgets.
/// </summary>
internal sealed class SeededTypeTreeConfig
{
    public int TypesTopK { get; init; } = 15;             // types retrieved before the kneedle cut
    public float KneedleSensitivity { get; init; } = 0.05f;
    public int PerVariantBudget { get; init; } = 800;     // greedy expansion budget per anchor
    public float EfficiencyThreshold { get; init; } = 0.04f;
    public int MaxExpandedTypes { get; init; } = 40;      // cap on types expanded per variant
    public float PoolEntryTypeCosFloor { get; init; } = 0.25f; // don't expand into types below this typeCos
    public float CosWeight { get; init; } = 4.0f;
    public float LexWeight { get; init; } = 1.5f;
    public float ParentCosBlend { get; init; } = 0.30f;   // how much a field inherits its parent's cosine
    public int VariantTopK { get; init; } = 20;           // top-K effCos² summed in variant scoring
    public float RelevanceFloor { get; init; } = 0.75f;   // merge iff typeCos >= floor * winnerTypeCos
    public int MergeMaxVariants { get; init; } = 10;
    public int RootFamilyDepth { get; init; } = 1;        // hops a root field's family unwraps
    public int PathsMaxPerType { get; init; } = 5;
    public int PathsMaxDepth { get; init; } = 6;
    public float ColdPruneTau { get; init; } = 0.20f;     // 0 = off; drop cold object branches (leaves kept)
}

internal sealed record SeededTypeTreeResult(
    IReadOnlyList<string> SelectedCoordinates,
    IReadOnlyList<TypeHit> TypeHits,
    int SeedCount,
    SliceDiagnostics Diagnostics);

internal sealed class SliceDiagnostics
{
    public List<TypeHit> TopTypeHits { get; set; } = [];
    public List<VariantDiag> Variants { get; } = [];
    public int BudgetLimit { get; set; }
}

internal sealed class VariantDiag
{
    public string Anchor { get; set; } = string.Empty;
    public float AnchorTypeCos { get; set; }
    public float Score { get; set; }
    public int NumPicked { get; set; }
    public int CoordCount { get; set; }
    public string MergeDecision { get; set; } = string.Empty;
}

/// <summary>
/// Consolidated single-path schema slicer. Retrieves the types best matching the
/// query (typeCos = max field cosine — no separate type embeddings), builds one
/// budgeted greedy field-expansion per anchor, merges the relevant ones, then
/// adds the structure that makes the result a usable rooted schema (paths-to-root,
/// connection traversal, root-collection entries) and prunes cold object branches.
/// The lexical signal is computed in-strategy over field names; the legacy
/// TypeIndex / BM25 / trigram indexes are not consulted.
/// </summary>
internal static class SeededTypeTreeStrategy
{
    public static SeededTypeTreeResult Run(
        SchemaSliceIndexSnapshot snapshot,
        string query,
        ReadOnlyMemory<float> queryEmbedding,
        SeededTypeTreeConfig config)
        => Run(snapshot, [query], [queryEmbedding], config);

    /// <summary>
    /// Max-signal merge for several queries: a single coherent expansion in which
    /// every field's cosine is the <em>max</em> over the query vectors (and the
    /// lexical signal spans all query texts). The shared structural breadth
    /// (paths-to-root, connection spine, root entries) is paid once rather than per
    /// query, so the marginal cost of an extra query is small while the stronger
    /// of the cosines still drives retrieval, scoring, and the cold-prune.
    /// </summary>
    public static SeededTypeTreeResult Run(
        SchemaSliceIndexSnapshot snapshot,
        IReadOnlyList<string> queries,
        IReadOnlyList<ReadOnlyMemory<float>> queryEmbeddings,
        SeededTypeTreeConfig config)
    {
        var diagnostics = new SliceDiagnostics { BudgetLimit = config.PerVariantBudget };

        // fieldsByType from the edge graph; a type is "object-like" if it has fields.
        var fieldsByType = new Dictionary<string, List<EdgeMetadata>>(StringComparer.Ordinal);
        foreach (var edge in snapshot.Edges.Values)
        {
            if (!fieldsByType.TryGetValue(edge.Parent, out var list))
            {
                list = [];
                fieldsByType[edge.Parent] = list;
            }
            list.Add(edge);
        }

        var cosCache = new Dictionary<string, float>(StringComparer.Ordinal);
        float Cos(string coord)
        {
            if (cosCache.TryGetValue(coord, out var v))
            {
                return v;
            }
            var sim = 0f;
            if (snapshot.CoordinateEmbeddings.TryGetValue(coord, out var vec))
            {
                var max = float.NegativeInfinity;
                foreach (var qe in queryEmbeddings)
                {
                    var s = CosineSim(qe.Span, vec.Span);
                    if (s > max)
                    {
                        max = s;
                    }
                }
                sim = max;
            }
            cosCache[coord] = sim;
            return sim;
        }

        var typeCosCache = new Dictionary<string, float>(StringComparer.Ordinal);
        float TypeCos(string type)
        {
            if (typeCosCache.TryGetValue(type, out var v))
            {
                return v;
            }
            var max = 0f;
            if (fieldsByType.TryGetValue(type, out var fields))
            {
                foreach (var f in fields)
                {
                    var c = Cos(f.Coordinate);
                    if (c > max)
                    {
                        max = c;
                    }
                }
            }
            typeCosCache[type] = max;
            return max;
        }

        var lexBonus = BuildLexBonus(snapshot.Edges.Values, string.Join(' ', queries));

        // ---- 1. type retrieval (by typeCos) + kneedle cut ----
        var ranked = new List<TypeHit>();
        foreach (var type in fieldsByType.Keys)
        {
            if (snapshot.RootTypeNames.Contains(type))
            {
                continue;
            }
            ranked.Add(new TypeHit(type, TypeCos(type)));
        }
        ranked.Sort(static (a, b) =>
        {
            var c = b.Score.CompareTo(a.Score);
            return c != 0 ? c : string.CompareOrdinal(a.Type, b.Type);
        });
        var typeHits = ranked.Count > config.TypesTopK ? ranked.GetRange(0, config.TypesTopK) : ranked;
        if (typeHits.Count >= 3)
        {
            var knee = KneedleCut(typeHits, config.KneedleSensitivity);
            if (knee < typeHits.Count)
            {
                typeHits = typeHits.GetRange(0, knee);
            }
        }
        diagnostics.TopTypeHits = typeHits;
        if (typeHits.Count == 0)
        {
            return new SeededTypeTreeResult([], typeHits, 0, diagnostics);
        }

        // ---- 2. one budgeted greedy variant per anchor ----
        var variants = new List<Variant>();
        foreach (var hit in typeHits)
        {
            var v = BuildVariant(hit.Type, snapshot, config, fieldsByType, Cos, TypeCos, lexBonus);
            if (v.Coords.Count > 0)
            {
                variants.Add(v);
            }
        }
        if (variants.Count == 0)
        {
            return new SeededTypeTreeResult([], typeHits, typeHits.Count, diagnostics);
        }

        // ---- 3. score variants: anchor relevance × concentration of its best fields ----
        float ScoreVariant(Variant v)
            => v.EffCosSq.Count == 0 ? 0f : v.AnchorTypeCos * SumTopK(v.EffCosSq, config.VariantTopK);

        var scored = variants
            .Select(v => (Variant: v, Score: ScoreVariant(v)))
            .OrderByDescending(t => t.Score)
            .ThenBy(t => t.Variant.Anchor, StringComparer.Ordinal)
            .ToList();

        // ---- 4. merge winner with other relevant-enough anchors ----
        var winner = scored[0].Variant;
        var coords = new HashSet<string>(winner.Coords, StringComparer.Ordinal);
        var floor = config.RelevanceFloor * winner.AnchorTypeCos;
        var mergedCount = 1;
        foreach (var (variant, score) in scored)
        {
            var vd = new VariantDiag
            {
                Anchor = variant.Anchor,
                AnchorTypeCos = variant.AnchorTypeCos,
                Score = score,
                NumPicked = variant.EffCosSq.Count,
                CoordCount = variant.Coords.Count,
            };
            diagnostics.Variants.Add(vd);

            if (ReferenceEquals(variant, winner))
            {
                vd.MergeDecision = "winner";
                continue;
            }
            if (mergedCount >= config.MergeMaxVariants)
            {
                vd.MergeDecision = "skip:cap";
                continue;
            }
            if (variant.AnchorTypeCos < floor)
            {
                vd.MergeDecision = "skip:floor";
                continue;
            }
            foreach (var c in variant.Coords)
            {
                coords.Add(c);
            }
            mergedCount++;
            vd.MergeDecision = "merged";
        }

        // ---- 5. make the slice a usable rooted schema ----
        AddPathsToRoot(snapshot, config, coords);
        EmitConnectionTraversal(coords, snapshot);
        EmitRootEntries(coords, snapshot, config.RootFamilyDepth);
        EmitConnectionTraversal(coords, snapshot); // new root collections may themselves be connections

        // ---- 6. cold-branch prune (leaves always survive) ----
        PruneColdBranches(snapshot, fieldsByType, Cos, coords, config.ColdPruneTau);

        var sorted = coords.OrderBy(c => c, StringComparer.Ordinal).ToList();
        return new SeededTypeTreeResult(sorted, typeHits, typeHits.Count, diagnostics);
    }

    internal sealed record Variant(string Anchor, float AnchorTypeCos, HashSet<string> Coords, List<float> EffCosSq);

    private static Variant BuildVariant(
        string anchor,
        SchemaSliceIndexSnapshot snapshot,
        SeededTypeTreeConfig config,
        Dictionary<string, List<EdgeMetadata>> fieldsByType,
        Func<string, float> cos,
        Func<string, float> typeCos,
        Func<string, float> lexBonus)
    {
        var coords = new HashSet<string>(StringComparer.Ordinal);
        var effCosSq = new List<float>();
        var anchorTypeCos = typeCos(anchor);
        var included = new HashSet<string>(StringComparer.Ordinal) { anchor };
        if (FieldCostCalculator.UnwrapConnection(anchor) is { } anchorNode)
        {
            included.Add(anchorNode);
        }

        if (!fieldsByType.TryGetValue(anchor, out var anchorFields) || anchorFields.Count == 0)
        {
            return new Variant(anchor, anchorTypeCos, coords, effCosSq);
        }

        float EffCos(string coord)
        {
            var own = cos(coord);
            if (!snapshot.Edges.TryGetValue(coord, out var edge))
            {
                return own;
            }
            return config.ParentCosBlend * typeCos(edge.Parent) + (1f - config.ParentCosBlend) * own;
        }
        float FieldScore(string coord)
        {
            var ec = EffCos(coord);
            return config.CosWeight * ec * ec + config.LexWeight * lexBonus(coord);
        }
        // Cost = how much NEW schema a field drags in (keeps the expansion clustered).
        float FieldCost(string coord)
        {
            if (!snapshot.Edges.TryGetValue(coord, out var edge))
            {
                return 1f;
            }
            var rt = edge.ReturnType;
            if ((snapshot.MutationRoot is not null && rt == snapshot.MutationRoot)
                || (snapshot.SubscriptionRoot is not null && rt == snapshot.SubscriptionRoot))
            {
                return 999f;
            }
            if (included.Contains(rt))
            {
                return 1f;
            }
            var unwrapped = FieldCostCalculator.UnwrapConnection(rt);
            if (unwrapped is not null && included.Contains(unwrapped))
            {
                return 2f;
            }
            if (!fieldsByType.ContainsKey(rt))
            {
                return 1f; // scalar / enum / union (no fields)
            }
            return unwrapped is not null ? 10f : 8f; // fresh connection : fresh object
        }

        var pool = new List<PoolEntry>();
        var inPool = new HashSet<string>(StringComparer.Ordinal);
        var expanded = new HashSet<string>(StringComparer.Ordinal) { anchor };

        void AddType(string type, int hop)
        {
            if (expanded.Contains(type) || expanded.Count >= config.MaxExpandedTypes)
            {
                return;
            }
            if (hop > 0 && typeCos(type) < config.PoolEntryTypeCosFloor)
            {
                return;
            }
            expanded.Add(type);
            if (!fieldsByType.TryGetValue(type, out var fields))
            {
                return;
            }
            foreach (var f in fields)
            {
                if (inPool.Add(f.Coordinate) && !coords.Contains(f.Coordinate))
                {
                    pool.Add(new PoolEntry(f.Coordinate, FieldScore(f.Coordinate), hop));
                }
            }
        }

        foreach (var f in anchorFields)
        {
            if (inPool.Add(f.Coordinate))
            {
                pool.Add(new PoolEntry(f.Coordinate, FieldScore(f.Coordinate), 0));
            }
        }

        var used = 0f;
        while (used < config.PerVariantBudget && pool.Count > 0)
        {
            var bestIdx = -1;
            var bestEff = float.NegativeInfinity;
            var bestCost = 0f;
            for (var k = 0; k < pool.Count; k++)
            {
                var p = pool[k];
                if (coords.Contains(p.Coord))
                {
                    continue;
                }
                var cost = FieldCost(p.Coord);
                var eff = p.Score / cost;
                if (eff < config.EfficiencyThreshold || used + cost > config.PerVariantBudget)
                {
                    continue;
                }
                if (eff > bestEff)
                {
                    bestEff = eff;
                    bestIdx = k;
                    bestCost = cost;
                }
            }
            if (bestIdx < 0)
            {
                break;
            }

            var win = pool[bestIdx];
            pool[bestIdx] = pool[^1];
            pool.RemoveAt(pool.Count - 1);
            coords.Add(win.Coord);
            used += bestCost;
            var ec = EffCos(win.Coord);
            effCosSq.Add(ec * ec);

            if (snapshot.Edges.TryGetValue(win.Coord, out var edge))
            {
                var rt = edge.ReturnType;
                included.Add(rt);
                if (FieldCostCalculator.UnwrapConnection(rt) is { } node)
                {
                    included.Add(node);
                    // Expand THROUGH the connection wrapper (meta-fields become candidates)
                    // and into the node type.
                    if (snapshot.FanOut.ContainsKey(rt))
                    {
                        AddType(rt, win.Hop + 1);
                    }
                    if (snapshot.FanOut.ContainsKey(node))
                    {
                        AddType(node, win.Hop + 1);
                    }
                }
                else if (snapshot.FanOut.ContainsKey(rt))
                {
                    AddType(rt, win.Hop + 1);
                }
            }
        }

        AddPathsToRootFor(snapshot, config, anchor, coords);
        return new Variant(anchor, anchorTypeCos, coords, effCosSq);
    }

    private readonly record struct PoolEntry(string Coord, float Score, int Hop);

    // ─── Lexical signal: BM25-ish token overlap + character-trigram, fused by max ───

    private static Func<string, float> BuildLexBonus(IEnumerable<EdgeMetadata> fields, string query)
    {
        var qTokens = new HashSet<string>(Tokenize(query), StringComparer.Ordinal);
        if (qTokens.Count == 0)
        {
            return static _ => 0f;
        }
        var qTris = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in qTokens)
        {
            for (var k = 0; k + 3 <= t.Length; k++)
            {
                qTris.Add(t.Substring(k, 3));
            }
        }

        var scored = new List<(string Coord, int Tok, int Tri)>();
        foreach (var f in fields)
        {
            var ft = Tokenize(f.Field);
            var tok = 0;
            foreach (var t in ft)
            {
                if (qTokens.Contains(t))
                {
                    tok++;
                }
            }
            var text = string.Concat(ft);
            var tri = 0;
            for (var k = 0; k + 3 <= text.Length; k++)
            {
                if (qTris.Contains(text.Substring(k, 3)))
                {
                    tri++;
                }
            }
            if (tok > 0 || tri > 0)
            {
                scored.Add((f.Coordinate, tok, tri));
            }
        }

        var bmRank = new Dictionary<string, int>(StringComparer.Ordinal);
        var triRank = new Dictionary<string, int>(StringComparer.Ordinal);
        var byTok = scored.Where(s => s.Tok > 0)
            .OrderByDescending(s => s.Tok).ThenBy(s => s.Coord, StringComparer.Ordinal).ToList();
        for (var k = 0; k < byTok.Count && k < 200; k++)
        {
            bmRank[byTok[k].Coord] = k + 1;
        }
        var byTri = scored.Where(s => s.Tri > 0)
            .OrderByDescending(s => s.Tri).ThenBy(s => s.Coord, StringComparer.Ordinal).ToList();
        for (var k = 0; k < byTri.Count && k < 200; k++)
        {
            triRank[byTri[k].Coord] = k + 1;
        }

        return coord =>
        {
            var fromBm = bmRank.TryGetValue(coord, out var b) ? 1f / MathF.Log2(2 + b) : 0f;
            var fromTri = triRank.TryGetValue(coord, out var t) ? 1f / MathF.Log2(2 + t) : 0f;
            return MathF.Max(fromBm, fromTri);
        };
    }

    private static List<string> Tokenize(string s)
    {
        var result = new List<string>();
        var sb = new System.Text.StringBuilder();
        foreach (var ch in s.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else
            {
                if (sb.Length > 1)
                {
                    result.Add(sb.ToString());
                }
                sb.Clear();
            }
        }
        if (sb.Length > 1)
        {
            result.Add(sb.ToString());
        }
        return result;
    }

    // ─── Kneedle elbow cut ───────────────────────────────────────────────────

    internal static int KneedleCut(IReadOnlyList<TypeHit> hits, float sensitivity)
    {
        var n = hits.Count;
        if (n < 3)
        {
            return n;
        }
        var maxScore = hits[0].Score;
        var minScore = hits[n - 1].Score;
        var range = maxScore - minScore;
        if (range <= 0f)
        {
            return n;
        }
        var bestKnee = -1;
        var bestExcess = 0f;
        for (var i = 1; i <= n - 2; i++)
        {
            var excess = (hits[i].Score - minScore) / range - (1f - (float)i / (n - 1));
            if (excess > bestExcess)
            {
                bestExcess = excess;
                bestKnee = i;
            }
        }
        return bestKnee < 0 || bestExcess < sensitivity ? n : bestKnee + 1;
    }

    private static float SumTopK(IReadOnlyList<float> values, int k)
    {
        if (values.Count == 0 || k <= 0)
        {
            return 0f;
        }
        if (values.Count <= k)
        {
            var all = 0f;
            foreach (var x in values)
            {
                all += x;
            }
            return all;
        }
        var sorted = new List<float>(values);
        sorted.Sort(static (a, b) => b.CompareTo(a));
        var sum = 0f;
        for (var i = 0; i < k; i++)
        {
            sum += sorted[i];
        }
        return sum;
    }

    // ─── Paths-to-root ───────────────────────────────────────────────────────

    private static void AddPathsToRoot(
        SchemaSliceIndexSnapshot snapshot, SeededTypeTreeConfig config, HashSet<string> coords)
    {
        var anchorTypes = TypesTouchedBy(coords, snapshot);
        foreach (var c in snapshot.PathsResolver.Closure(
            anchorTypes, config.PathsMaxPerType, config.PathsMaxDepth,
            includeMutationPaths: false, expandConnectionWrappers: true))
        {
            coords.Add(c);
        }
    }

    private static void AddPathsToRootFor(
        SchemaSliceIndexSnapshot snapshot, SeededTypeTreeConfig config, string anchor, HashSet<string> coords)
    {
        var anchorTypes = TypesTouchedBy(coords, snapshot);
        anchorTypes.Add(anchor);
        foreach (var c in snapshot.PathsResolver.Closure(
            anchorTypes, config.PathsMaxPerType, config.PathsMaxDepth,
            includeMutationPaths: false, expandConnectionWrappers: true))
        {
            coords.Add(c);
        }
    }

    // ─── Connection / root-entry emission ────────────────────────────────────

    private static bool IsConnectionLike(string typeName, SchemaSliceIndexSnapshot snapshot)
        => FieldCostCalculator.UnwrapConnection(typeName) is not null
            && snapshot.KnownObjectLikeTypes.Contains(typeName);

    private static string? ConnectionNodeType(string connType, SchemaSliceIndexSnapshot snapshot)
    {
        if (snapshot.TypeToFields.TryGetValue(connType, out var fields))
        {
            foreach (var coord in fields)
            {
                if (snapshot.Edges.TryGetValue(coord, out var e)
                    && string.Equals(e.Field, "nodes", StringComparison.Ordinal))
                {
                    return e.ReturnType;
                }
            }
            foreach (var coord in fields)
            {
                if (snapshot.Edges.TryGetValue(coord, out var e)
                    && string.Equals(e.Field, "edges", StringComparison.Ordinal)
                    && snapshot.TypeToFields.TryGetValue(e.ReturnType, out var edgeFields))
                {
                    foreach (var ec in edgeFields)
                    {
                        if (snapshot.Edges.TryGetValue(ec, out var ee)
                            && string.Equals(ee.Field, "node", StringComparison.Ordinal))
                        {
                            return ee.ReturnType;
                        }
                    }
                }
            }
        }
        var stripped = FieldCostCalculator.UnwrapConnection(connType);
        return stripped is not null && snapshot.KnownObjectLikeTypes.Contains(stripped) ? stripped : null;
    }

    private static HashSet<string> TypesTouchedBy(
        IReadOnlyCollection<string> coords, SchemaSliceIndexSnapshot snapshot)
    {
        var types = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in coords)
        {
            if (snapshot.Edges.TryGetValue(c, out var e))
            {
                types.Add(e.Parent);
                types.Add(e.ReturnType);
            }
        }
        return types;
    }

    /// <summary>§6.3 — force nodes/edges(→node) on every selected connection type.</summary>
    internal static void EmitConnectionTraversal(HashSet<string> coords, SchemaSliceIndexSnapshot snapshot)
    {
        var toAdd = new List<string>();
        foreach (var type in TypesTouchedBy(coords, snapshot))
        {
            if (!IsConnectionLike(type, snapshot)
                || !snapshot.TypeToFields.TryGetValue(type, out var fields))
            {
                continue;
            }
            foreach (var coord in fields)
            {
                if (!snapshot.Edges.TryGetValue(coord, out var e))
                {
                    continue;
                }
                if (string.Equals(e.Field, "nodes", StringComparison.Ordinal)
                    || string.Equals(e.Field, "node", StringComparison.Ordinal))
                {
                    toAdd.Add(coord);
                }
                else if (string.Equals(e.Field, "edges", StringComparison.Ordinal))
                {
                    toAdd.Add(coord);
                    if (snapshot.TypeToFields.TryGetValue(e.ReturnType, out var edgeFields))
                    {
                        foreach (var ec in edgeFields)
                        {
                            if (snapshot.Edges.TryGetValue(ec, out var ee)
                                && string.Equals(ee.Field, "node", StringComparison.Ordinal))
                            {
                                toAdd.Add(ec);
                            }
                        }
                    }
                }
            }
        }
        foreach (var c in toAdd)
        {
            coords.Add(c);
        }
    }

    /// <summary>Bounded return-type family of a root field (unwrapping connections to the node).</summary>
    private static HashSet<string> RootFieldFamily(string returnType, int depth, SchemaSliceIndexSnapshot snapshot)
    {
        var family = new HashSet<string>(StringComparer.Ordinal);
        var cur = returnType;
        var hops = 0;
        while (cur is not null && family.Add(cur))
        {
            if (!IsConnectionLike(cur, snapshot))
            {
                break;
            }
            var node = ConnectionNodeType(cur, snapshot);
            if (node is null)
            {
                break;
            }
            if (hops >= Math.Max(1, depth))
            {
                family.Add(node);
                break;
            }
            cur = node;
            hops++;
        }
        return family;
    }

    /// <summary>§6.2 — emit query-root fields whose return-type family hits a selected type.</summary>
    internal static void EmitRootEntries(
        HashSet<string> coords, SchemaSliceIndexSnapshot snapshot, int rootFamilyDepth = 1)
    {
        if (!snapshot.TypeToFields.TryGetValue(snapshot.QueryRoot, out var rootFields))
        {
            return;
        }
        var selectedTypes = TypesTouchedBy(coords, snapshot);
        if (selectedTypes.Count == 0)
        {
            return;
        }
        foreach (var rootCoord in rootFields)
        {
            if (coords.Contains(rootCoord) || !snapshot.Edges.TryGetValue(rootCoord, out var e))
            {
                continue;
            }
            foreach (var fam in RootFieldFamily(e.ReturnType, rootFamilyDepth, snapshot))
            {
                if (selectedTypes.Contains(fam))
                {
                    coords.Add(rootCoord);
                    break;
                }
            }
        }
    }

    // ─── Cold-branch prune ───────────────────────────────────────────────────

    /// <summary>
    /// Drop object subtrees the expansion opened that hold no field ≥ τ. Every
    /// LEAF (scalar/enum return) is kept, so a cold must-leaf survives; only cold
    /// object connectors into cold subtrees are removed.
    /// </summary>
    private static void PruneColdBranches(
        SchemaSliceIndexSnapshot snapshot,
        Dictionary<string, List<EdgeMetadata>> fieldsByType,
        Func<string, float> cos,
        HashSet<string> coords,
        float tau)
    {
        if (tau <= 0f)
        {
            return;
        }

        var adj = new Dictionary<string, List<(string Coord, string Ret)>>(StringComparer.Ordinal);
        foreach (var c in coords)
        {
            if (!snapshot.Edges.TryGetValue(c, out var e))
            {
                continue;
            }
            if (!adj.TryGetValue(e.Parent, out var list))
            {
                list = [];
                adj[e.Parent] = list;
            }
            list.Add((c, e.ReturnType));
        }

        var memo = new Dictionary<string, bool>(StringComparer.Ordinal);
        var inProgress = new HashSet<string>(StringComparer.Ordinal);
        bool HasWarm(string type)
        {
            if (memo.TryGetValue(type, out var m))
            {
                return m;
            }
            if (!inProgress.Add(type))
            {
                return false; // cycle guard
            }
            var warm = false;
            if (adj.TryGetValue(type, out var children))
            {
                foreach (var (coord, ret) in children)
                {
                    if (cos(coord) >= tau || HasWarm(ret))
                    {
                        warm = true;
                        break;
                    }
                }
            }
            inProgress.Remove(type);
            memo[type] = warm;
            return warm;
        }

        foreach (var c in coords.ToList())
        {
            if (!snapshot.Edges.TryGetValue(c, out var e))
            {
                continue;
            }
            var parentLive = snapshot.RootTypeNames.Contains(e.Parent) || HasWarm(e.Parent);
            var isLeaf = !fieldsByType.ContainsKey(e.ReturnType);
            if (!(parentLive && (isLeaf || cos(c) >= tau || HasWarm(e.ReturnType))))
            {
                coords.Remove(c);
            }
        }
    }

    private static float CosineSim(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length)
        {
            var n = Math.Min(a.Length, b.Length);
            a = a[..n];
            b = b[..n];
        }
        float dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        if (na == 0 || nb == 0)
        {
            return 0;
        }
        return dot / (MathF.Sqrt(na) * MathF.Sqrt(nb));
    }
}
