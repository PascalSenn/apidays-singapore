namespace HotChocolate.SemanticSearch;

/// <summary>
/// Configuration for <see cref="PureKnnSliceStrategy"/>. <see cref="K"/> is the
/// only retrieval knob; the remaining values bound the paths-to-root closure
/// that makes the slice reachable from a root operation type.
/// </summary>
internal sealed class KnnSliceConfig
{
    /// <summary>Number of nearest field coordinates to retrieve.</summary>
    public int K { get; init; } = 40;

    /// <summary>
    /// Optional cosine-similarity floor. Hits strictly below it are dropped
    /// before the top-K cut. <c>null</c> (the default) applies no floor — every
    /// candidate competes, including anti-correlated (negative cosine) ones.
    /// </summary>
    public float? MinSimilarity { get; init; }

    // ---- Paths-to-root closure ----
    public int MaxPathsPerType { get; init; } = SchemaSliceDefaults.DefaultMaxPathsPerType;
    public int MaxDepth { get; init; } = SchemaSliceDefaults.DefaultMaxDepth;
    public bool IncludeMutationPaths { get; init; }
    public bool ExpandConnectionWrappers { get; init; } = true;
}

internal readonly record struct KnnHit(string Coordinate, float Similarity);

internal sealed record KnnSliceResult(
    IReadOnlyList<string> SelectedCoordinates,
    int HitCount,
    KnnSliceDiagnostics Diagnostics);

internal sealed class KnnSliceDiagnostics
{
    public int K { get; init; }
    public float? MinSimilarity { get; init; }
    public IReadOnlyList<KnnHit> Hits { get; init; } = [];
    public int SelectedBeforeClosure { get; init; }
    public int ClosureAdded { get; init; }
}

/// <summary>
/// Pure k-nearest-neighbour schema slicing — the simplest thing that works.
///
/// <list type="number">
/// <item>Rank every indexed field coordinate by cosine similarity to the query
/// embedding and keep the top-K.</item>
/// <item>Add the paths-to-root closure over the picked coordinates' parent and
/// return types so the resulting slice is reachable from a root operation.</item>
/// </list>
///
/// No type retrieval, lexical scoring, variants, merge, or budget — K is the
/// only knob. The closure is the single piece of graph awareness, required so
/// the rendered SDL is executable.
/// </summary>
internal static class PureKnnSliceStrategy
{
    public static KnnSliceResult Run(
        SchemaSliceIndexSnapshot snapshot,
        ReadOnlyMemory<float> queryEmbedding,
        KnnSliceConfig config)
    {
        // ---- Step 1: global cosine top-K over all indexed field coordinates ----
        var ranked = new List<KnnHit>(snapshot.CoordinateEmbeddings.Count);
        foreach (var (coordinate, vector) in snapshot.CoordinateEmbeddings)
        {
            var similarity = CosineSimilarity(queryEmbedding.Span, vector.Span);
            if (config.MinSimilarity is { } floor && similarity < floor)
            {
                continue;
            }
            ranked.Add(new KnnHit(coordinate, similarity));
        }

        // Highest similarity first; ties broken by coordinate for determinism.
        ranked.Sort(static (a, b) =>
        {
            var byScore = b.Similarity.CompareTo(a.Similarity);
            return byScore != 0 ? byScore : string.CompareOrdinal(a.Coordinate, b.Coordinate);
        });

        // Clamp K to a sane range so a misconfigured K never throws or over-reads.
        var k = Math.Max(0, config.K);
        var hits = ranked.Count > k ? ranked.GetRange(0, k) : ranked;

        var selected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hit in hits)
        {
            selected.Add(hit.Coordinate);
        }
        var selectedBeforeClosure = selected.Count;

        // ---- Step 2: paths-to-root closure so the slice is structurally valid ----
        // Anchor on the type each hit lives on, plus its return type only when that
        // is object-like. Scalar/enum return types (Int, String, …) must never be
        // closure targets — a path-to-root over "Int" drags in every Int-returning
        // field in the schema.
        var anchorTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var coordinate in selected)
        {
            if (snapshot.Edges.TryGetValue(coordinate, out var edge))
            {
                anchorTypes.Add(edge.Parent);
                if (snapshot.KnownObjectLikeTypes.Contains(edge.ReturnType))
                {
                    anchorTypes.Add(edge.ReturnType);
                }
            }
        }

        if (anchorTypes.Count > 0)
        {
            var closure = snapshot.PathsResolver.Closure(
                anchorTypes,
                maxPaths: config.MaxPathsPerType,
                maxDepth: config.MaxDepth,
                includeMutationPaths: config.IncludeMutationPaths,
                expandConnectionWrappers: config.ExpandConnectionWrappers);
            foreach (var coordinate in closure)
            {
                selected.Add(coordinate);
            }
        }

        var sorted = selected.OrderBy(static c => c, StringComparer.Ordinal).ToList();
        var diagnostics = new KnnSliceDiagnostics
        {
            K = config.K,
            MinSimilarity = config.MinSimilarity,
            Hits = hits,
            SelectedBeforeClosure = selectedBeforeClosure,
            ClosureAdded = selected.Count - selectedBeforeClosure,
        };
        return new KnnSliceResult(sorted, hits.Count, diagnostics);
    }

    private static float CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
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
