namespace HotChocolate.SemanticSearch;

/// <summary>
/// Configuration for <see cref="SeededTypeTreeStrategy"/> — the
/// per-type-variant + relevance-gated merge + parent-cos blend approach.
/// Defaults follow the production spec (ptv-merge-blend30).
/// </summary>
internal sealed class SeededTypeTreeConfig
{
    // ---- Type retrieval ----
    public int TypesTopK { get; init; } = 15;
    public float MinTypeScore { get; init; } = 0f;

    // ---- Per-variant picker ----
    public int PerVariantBudget { get; init; } = 800;
    public float EfficiencyThreshold { get; init; } = 0.02f;
    public int MaxExpandedTypes { get; init; } = 40;

    // ---- Field scoring ----
    public float CosWeight { get; init; } = 1.0f;
    public float LexWeight { get; init; } = 5.0f;
    public ParentCosMode ParentCosMode { get; init; } = ParentCosMode.Blend;
    public float ParentCosBlend { get; init; } = 0.30f;
    public float ParentCosFloor { get; init; } = 1.0f;       // legacy floor-mode coefficient
    public bool UnwrapConnections { get; init; } = true;

    // ---- Variant aggregation ----
    public VariantScoreMode VariantScoreMode { get; init; } = VariantScoreMode.Sum;

    // ---- Merge gates ----
    public float RelevanceFloor { get; init; } = 0.75f;
    public float MaxOverlap { get; init; } = 0.80f;
    public int MergeMaxVariants { get; init; } = 10;

    // ---- Paths-to-root ----
    public PathsToRootConfig PathsToRoot { get; init; } = new();
}

internal sealed class PathsToRootConfig
{
    public bool Enabled { get; init; } = true;
    public int MaxPathsPerType { get; init; } = 5;
    public int MaxDepth { get; init; } = 6;
    public bool IncludeMutationPaths { get; init; } = false;
    public bool ExpandConnectionWrappers { get; init; } = true;
}

internal enum ParentCosMode
{
    /// <summary>effCos = max(fieldCos, alpha * parentCos). Legacy behavior — flattens.</summary>
    Floor,
    /// <summary>effCos = alpha * parentCos + (1 - alpha) * fieldCos. Production default.</summary>
    Blend,
    /// <summary>effCos = (fieldCos &lt; 0.3) ? max(fieldCos, alpha * parentCos) : fieldCos.</summary>
    Rescue,
}

internal enum VariantScoreMode
{
    Sum,
    MeanXLogN,
    AnchorRrf,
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
    public float AnchorRrfScore { get; set; }
    public float AnchorTypeCos { get; set; }
    public float Score { get; set; }
    public int NumPicked { get; set; }
    public float UsedTokens { get; set; }
    public int CoordCount { get; set; }
    public string MergeDecision { get; set; } = string.Empty;
    // "winner" | "merged" | "skip:gateA-typecos" | "skip:gateB-overlap" | "skip:cap" | "skip:pickless"
    public float JaccardWithMerged { get; set; }
    public List<PickRecord> Picks { get; } = [];
    public int PathClosureAdded { get; set; }
}

internal readonly record struct PickRecord(
    string Coord,
    float Score,
    float Cost,
    float Efficiency,
    string Decision); // "picked" | "skip:threshold" | "skip:budget" | future use

/// <summary>
/// Per-type-variant + relevance-gated merge + parent-cos blend strategy.
/// One variant per retrieved candidate type. Each variant builds an
/// independent slice via greedy pool-expand on its own budget, scored by
/// sum of effCos² over picks. Variants are merged in score order if they
/// pass two gates: (A) anchor relevance vs. winner, (B) jaccard novelty
/// vs. accumulated merged set.
/// </summary>
internal static class SeededTypeTreeStrategy
{
    public static SeededTypeTreeResult Run(
        SchemaSliceIndexSnapshot snapshot,
        string query,
        ReadOnlyMemory<float> queryEmbedding,
        SeededTypeTreeConfig config)
    {
        var diagnostics = new SliceDiagnostics { BudgetLimit = config.PerVariantBudget };

        // ---- Lex-rank precompute (shared across all variants) ----
        var bmHits = snapshot.Bm25.Search(query, topK: 200);
        var triHits = snapshot.Trigram.Search(query, topK: 200);
        var bm25Rank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < bmHits.Count; i++)
        {
            bm25Rank[bmHits[i].Key] = i + 1;
        }
        var triRank = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < triHits.Count; i++)
        {
            triRank[triHits[i].Key] = i + 1;
        }

        float LexBonus(string coord)
        {
            var br = bm25Rank.GetValueOrDefault(coord, 0);
            var tr = triRank.GetValueOrDefault(coord, 0);
            var fromBm25 = br > 0 ? 1f / MathF.Log2(2 + br) : 0f;
            var fromTri = tr > 0 ? 1f / MathF.Log2(2 + tr) : 0f;
            return MathF.Max(fromBm25, fromTri);
        }

        // ---- Cosine caches (shared) ----
        var fieldCosCache = new Dictionary<string, float>(StringComparer.Ordinal);
        float FieldCos(string coord)
        {
            if (fieldCosCache.TryGetValue(coord, out var v))
            {
                return v;
            }
            if (!snapshot.CoordinateEmbeddings.TryGetValue(coord, out var vec))
            {
                fieldCosCache[coord] = 0f;
                return 0f;
            }
            var sim = CosineSim(queryEmbedding.Span, vec.Span);
            fieldCosCache[coord] = sim;
            return sim;
        }

        var typeCosCache = new Dictionary<string, float>(StringComparer.Ordinal);
        float TypeCos(string typeName)
        {
            if (typeCosCache.TryGetValue(typeName, out var v))
            {
                return v;
            }
            if (!snapshot.TypeIndex.TypeEmbeddings.TryGetValue(typeName, out var vec))
            {
                typeCosCache[typeName] = 0f;
                return 0f;
            }
            var sim = CosineSim(queryEmbedding.Span, vec.Span);
            typeCosCache[typeName] = sim;
            return sim;
        }

        float EffCos(string coord)
        {
            var fCos = FieldCos(coord);
            var pCos = 0f;
            if (snapshot.Edges.TryGetValue(coord, out var edge))
            {
                pCos = TypeCos(edge.Parent);
            }
            return ApplyParentCos(fCos, pCos, config);
        }

        float FieldScoreFor(string coord)
        {
            var eff = EffCos(coord);
            return config.CosWeight * eff * eff + config.LexWeight * LexBonus(coord);
        }

        // ---- Step 1: Type retrieval ----
        var typeHits = snapshot.TypeIndex
            .SearchTypes(query, config.TypesTopK, queryEmbedding)
            .Where(h => h.Score >= config.MinTypeScore)
            .ToList();
        diagnostics.TopTypeHits = typeHits.Take(config.TypesTopK).ToList();

        if (typeHits.Count == 0)
        {
            return new SeededTypeTreeResult([], typeHits, 0, diagnostics);
        }

        // ---- Step 2: Per-variant build ----
        var variants = new List<Variant>(typeHits.Count);
        foreach (var hit in typeHits)
        {
            var variantDiag = new VariantDiag
            {
                Anchor = hit.Type,
                AnchorRrfScore = hit.Score,
                AnchorTypeCos = TypeCos(hit.Type),
            };
            diagnostics.Variants.Add(variantDiag);

            var v = BuildVariant(
                snapshot, hit, config, FieldScoreFor, EffCos, variantDiag);
            variants.Add(v);
        }

        // ---- Step 3: Variant scoring + relevance-gated merge ----
        var scored = variants
            .Select(v => (Variant: v, Score: ScoreVariant(v, config)))
            .OrderByDescending(t => t.Score)
            .ThenBy(t => t.Variant.Anchor, StringComparer.Ordinal)
            .ToList();

        // Pickless variants score 0; they should not become winner unless every
        // variant is pickless (in which case we return empty).
        var firstWithPicks = scored.FirstOrDefault(t => t.Variant.NumPicked > 0);
        if (firstWithPicks.Variant is null)
        {
            // Nothing useful — record decisions and return empty
            foreach (var t in scored)
            {
                var vd = diagnostics.Variants.First(d => d.Anchor == t.Variant.Anchor);
                vd.MergeDecision = "skip:pickless";
                vd.Score = t.Score;
                vd.CoordCount = t.Variant.Coords.Count;
            }
            return new SeededTypeTreeResult([], typeHits, typeHits.Count, diagnostics);
        }

        var merged = new HashSet<string>(firstWithPicks.Variant.Coords, StringComparer.Ordinal);
        var winnerTypeCos = TypeCos(firstWithPicks.Variant.Anchor);
        var floor = config.RelevanceFloor * winnerTypeCos;
        var mergedCount = 1;

        // Mark winner
        var winnerDiag = diagnostics.Variants.First(d => d.Anchor == firstWithPicks.Variant.Anchor);
        winnerDiag.MergeDecision = "winner";
        winnerDiag.Score = firstWithPicks.Score;
        winnerDiag.CoordCount = firstWithPicks.Variant.Coords.Count;

        foreach (var t in scored)
        {
            if (ReferenceEquals(t.Variant, firstWithPicks.Variant))
            {
                continue;
            }

            var vDiag = diagnostics.Variants.First(d => d.Anchor == t.Variant.Anchor);
            vDiag.Score = t.Score;
            vDiag.CoordCount = t.Variant.Coords.Count;

            if (t.Variant.NumPicked == 0)
            {
                vDiag.MergeDecision = "skip:pickless";
                continue;
            }
            if (mergedCount >= config.MergeMaxVariants)
            {
                vDiag.MergeDecision = "skip:cap";
                continue;
            }

            // Gate A — anchor relevance
            var vTypeCos = TypeCos(t.Variant.Anchor);
            if (vTypeCos < floor)
            {
                vDiag.MergeDecision = "skip:gateA-typecos";
                continue;
            }

            // Gate B — content novelty (jaccard with currently merged set)
            var overlap = JaccardSimilarity(t.Variant.Coords, merged);
            vDiag.JaccardWithMerged = overlap;
            if (overlap > config.MaxOverlap)
            {
                vDiag.MergeDecision = "skip:gateB-overlap";
                continue;
            }

            // Accept
            foreach (var c in t.Variant.Coords)
            {
                merged.Add(c);
            }
            mergedCount++;
            vDiag.MergeDecision = "merged";
        }

        var sorted = merged.OrderBy(s => s, StringComparer.Ordinal).ToList();
        return new SeededTypeTreeResult(sorted, typeHits, typeHits.Count, diagnostics);
    }

    /// <summary>
    /// Build one variant: greedy pool-expand picker rooted at <paramref name="hit"/>.
    /// The pool starts with the anchor's fields and grows whenever a pick
    /// exposes a new object type (its fields are spliced in).
    /// </summary>
    private static Variant BuildVariant(
        SchemaSliceIndexSnapshot snapshot,
        TypeHit hit,
        SeededTypeTreeConfig config,
        Func<string, float> fieldScore,
        Func<string, float> effCos,
        VariantDiag diag)
    {
        var anchorType = hit.Type;
        var selected = new HashSet<string>(StringComparer.Ordinal);
        var costCalc = new FieldCostCalculator(
            snapshot.Edges,
            snapshot.TypeKindByName,
            snapshot.RootTypeNames,
            snapshot.MutationRoot,
            snapshot.SubscriptionRoot,
            config.UnwrapConnections);
        costCalc.MarkTypeIncluded(anchorType);

        var usedTokens = 0f;
        var sumEffCosSq = 0f;
        var numPicked = 0;

        if (!snapshot.TypeIndex.FieldsByType.TryGetValue(anchorType, out var anchorFields)
            || anchorFields.Count == 0)
        {
            return new Variant(anchorType, hit.Score, selected, sumEffCosSq, numPicked);
        }

        var pool = new List<string>(anchorFields);
        var inPool = new HashSet<string>(pool, StringComparer.Ordinal);
        var expandedTypes = new HashSet<string>(StringComparer.Ordinal) { anchorType };

        while (pool.Count > 0 && usedTokens < config.PerVariantBudget)
        {
            if (expandedTypes.Count > config.MaxExpandedTypes)
            {
                break;
            }

            // Find argmax by efficiency, with re-cost at decision time
            string? bestCoord = null;
            var bestScore = 0f;
            var bestCost = 0f;
            var bestEff = 0f;
            foreach (var c in pool)
            {
                if (selected.Contains(c))
                {
                    continue;
                }
                var score = fieldScore(c);
                var cost = costCalc.Cost(c);
                if (cost <= 0f)
                {
                    continue;
                }
                var eff = score / cost;
                if (eff < config.EfficiencyThreshold)
                {
                    continue;
                }
                if (usedTokens + cost > config.PerVariantBudget)
                {
                    continue;
                }
                if (bestCoord is null || eff > bestEff)
                {
                    bestCoord = c;
                    bestScore = score;
                    bestCost = cost;
                    bestEff = eff;
                }
            }

            if (bestCoord is null)
            {
                break;
            }

            selected.Add(bestCoord);
            usedTokens += bestCost;
            var ec = effCos(bestCoord);
            sumEffCosSq += ec * ec;
            numPicked++;
            diag.Picks.Add(new PickRecord(bestCoord, bestScore, bestCost, bestEff, "picked"));

            // Expand pool if return type is a new object (or connection-wrapper of one)
            if (snapshot.Edges.TryGetValue(bestCoord, out var edge))
            {
                var returnType = edge.ReturnType;
                costCalc.MarkTypeIncluded(returnType);

                var expandInto = config.UnwrapConnections
                    ? (FieldCostCalculator.UnwrapConnection(returnType) ?? returnType)
                    : returnType;

                if (!string.IsNullOrEmpty(expandInto)
                    && snapshot.FanOut.ContainsKey(expandInto)
                    && !expandedTypes.Contains(expandInto)
                    && snapshot.TypeIndex.FieldsByType.TryGetValue(expandInto, out var newFields))
                {
                    expandedTypes.Add(expandInto);
                    foreach (var f in newFields)
                    {
                        if (!inPool.Contains(f) && !selected.Contains(f))
                        {
                            pool.Add(f);
                            inPool.Add(f);
                        }
                    }
                }
            }
        }

        // Paths-to-root closure: every kept type's path back to a root is included
        var preClosureCount = selected.Count;
        if (config.PathsToRoot.Enabled)
        {
            var anchorTypes = new HashSet<string>(StringComparer.Ordinal) { anchorType };
            foreach (var c in selected)
            {
                if (snapshot.Edges.TryGetValue(c, out var edge))
                {
                    anchorTypes.Add(edge.Parent);
                    anchorTypes.Add(edge.ReturnType);
                }
            }
            var closure = snapshot.PathsResolver.Closure(
                anchorTypes,
                maxPaths: config.PathsToRoot.MaxPathsPerType,
                maxDepth: config.PathsToRoot.MaxDepth,
                includeMutationPaths: config.PathsToRoot.IncludeMutationPaths,
                expandConnectionWrappers: config.PathsToRoot.ExpandConnectionWrappers);
            foreach (var coord in closure)
            {
                selected.Add(coord);
            }
        }

        diag.NumPicked = numPicked;
        diag.UsedTokens = usedTokens;
        diag.PathClosureAdded = selected.Count - preClosureCount;
        return new Variant(anchorType, hit.Score, selected, sumEffCosSq, numPicked);
    }

    private static float ScoreVariant(Variant v, SeededTypeTreeConfig config)
    {
        if (v.NumPicked == 0)
        {
            return 0f;
        }
        return config.VariantScoreMode switch
        {
            VariantScoreMode.Sum        => v.SumEffCosSq,
            VariantScoreMode.MeanXLogN  => v.SumEffCosSq / v.NumPicked * MathF.Log2(2 + v.NumPicked),
            VariantScoreMode.AnchorRrf  => v.AnchorRrfScore * v.SumEffCosSq,
            _ => v.SumEffCosSq,
        };
    }

    internal static float JaccardSimilarity(IReadOnlyCollection<string> a, IReadOnlyCollection<string> b)
    {
        if (a.Count == 0 && b.Count == 0)
        {
            return 0f;
        }
        var aSet = a as HashSet<string> ?? new HashSet<string>(a, StringComparer.Ordinal);
        var bSet = b as HashSet<string> ?? new HashSet<string>(b, StringComparer.Ordinal);
        var smaller = aSet.Count <= bSet.Count ? aSet : bSet;
        var larger = aSet.Count > bSet.Count ? aSet : bSet;
        var inter = 0;
        foreach (var x in smaller)
        {
            if (larger.Contains(x))
            {
                inter++;
            }
        }
        var union = aSet.Count + bSet.Count - inter;
        return union == 0 ? 0f : (float)inter / union;
    }

    internal static float ApplyParentCos(float fieldCos, float parentCos, SeededTypeTreeConfig config)
    {
        return config.ParentCosMode switch
        {
            ParentCosMode.Floor  => MathF.Max(fieldCos, config.ParentCosFloor * parentCos),
            ParentCosMode.Blend  => config.ParentCosBlend * parentCos + (1f - config.ParentCosBlend) * fieldCos,
            ParentCosMode.Rescue => fieldCos < 0.3f
                ? MathF.Max(fieldCos, config.ParentCosBlend * parentCos)
                : fieldCos,
            _ => fieldCos,
        };
    }

    /// <summary>
    /// Lexical bonus from a coordinate's BM25 and trigram ranks (1-indexed).
    /// </summary>
    internal static float ComputeLexBonus(int bm25Rank, int triRank)
    {
        var fromBm25 = bm25Rank > 0 ? 1f / MathF.Log2(2 + bm25Rank) : 0f;
        var fromTri = triRank > 0 ? 1f / MathF.Log2(2 + triRank) : 0f;
        return MathF.Max(fromBm25, fromTri);
    }

    /// <summary>
    /// Field score combining cosine and lexical bonus, with parent-cos applied
    /// per the configured mode.
    /// </summary>
    internal static float ComputeFieldScore(
        float fieldCos,
        float lexBonus,
        float parentTypeCos,
        SeededTypeTreeConfig config)
    {
        var eff = ApplyParentCos(fieldCos, parentTypeCos, config);
        return config.CosWeight * eff * eff + config.LexWeight * lexBonus;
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

    internal sealed record Variant(
        string Anchor,
        float AnchorRrfScore,
        HashSet<string> Coords,
        float SumEffCosSq,
        int NumPicked);
}
