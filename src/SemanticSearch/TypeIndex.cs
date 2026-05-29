using System.Collections.Frozen;

namespace HotChocolate.SemanticSearch;

/// <summary>
/// Type-level retrieval index: builds one document per object/interface/union
/// type, then exposes RRF-fused BM25 + trigram + (optional) cosine ranking.
/// Mirrors lib/explore/type-index.ts.
/// </summary>
internal sealed class TypeIndex
{
    public const int RrfK = 60;
    private const int TypeDescTrunc = 200;
    private const int FieldDescTrunc = 80;

    public FrozenDictionary<string, string> DocByType { get; }
    public FrozenDictionary<string, IReadOnlyList<IReadOnlyList<string>>> PathsByType { get; }
    public FrozenDictionary<string, IReadOnlyList<string>> FieldsByType { get; }
    public Bm25Index Bm25 { get; }
    public TrigramIndex Trigram { get; }
    /// <summary>Optional per-type embeddings. Empty if not provided.</summary>
    public IReadOnlyDictionary<string, ReadOnlyMemory<float>> TypeEmbeddings { get; }
    /// <summary>Type names eligible to be returned as variant anchors.</summary>
    public FrozenSet<string> RetrievalEligibleTypes { get; }

    private TypeIndex(
        FrozenDictionary<string, string> docByType,
        FrozenDictionary<string, IReadOnlyList<IReadOnlyList<string>>> pathsByType,
        FrozenDictionary<string, IReadOnlyList<string>> fieldsByType,
        Bm25Index bm25,
        TrigramIndex trigram,
        IReadOnlyDictionary<string, ReadOnlyMemory<float>> typeEmbeddings,
        FrozenSet<string> retrievalEligibleTypes)
    {
        DocByType = docByType;
        PathsByType = pathsByType;
        FieldsByType = fieldsByType;
        Bm25 = bm25;
        Trigram = trigram;
        TypeEmbeddings = typeEmbeddings;
        RetrievalEligibleTypes = retrievalEligibleTypes;
    }

    public static TypeIndex Build(
        IReadOnlyDictionary<string, EdgeMetadata> edges,
        IReadOnlyDictionary<string, SemanticTypeKind> typeKindByName,
        IReadOnlyDictionary<string, string?> typeDescriptions,
        IReadOnlyDictionary<string, string?> fieldDescriptions,
        string queryRoot,
        string? mutationRoot,
        string? subscriptionRoot,
        IReadOnlyDictionary<string, ReadOnlyMemory<float>>? typeEmbeddings = null)
    {
        // Group fields by parent type, in insertion order.
        var fieldsByType = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var edge in edges.Values)
        {
            if (!fieldsByType.TryGetValue(edge.Parent, out var list))
            {
                list = [];
                fieldsByType[edge.Parent] = list;
            }
            list.Add(edge.Coordinate);
        }

        // Decide retrieval-eligible types: object/interface/union, exclude ALL root
        // operation types (Query/Mutation/Subscription) and Connection/Edge
        // wrappers. Root types are entry points, not domain entities — when
        // retrieved as a variant anchor they pool-expand into the entire
        // reachable schema and drown out the actual domain-type signal. The
        // variants rooted at domain types reach Query.* fields naturally via
        // paths-to-root closure.
        var typePool = new List<string>();
        foreach (var (name, kind) in typeKindByName)
        {
            if (kind != SemanticTypeKind.Object && kind != SemanticTypeKind.Interface && kind != SemanticTypeKind.Union)
            {
                continue;
            }
            if (name == queryRoot)
            {
                continue;
            }
            if (mutationRoot is not null && name == mutationRoot)
            {
                continue;
            }
            if (subscriptionRoot is not null && name == subscriptionRoot)
            {
                continue;
            }
            if (name.EndsWith("Connection", StringComparison.Ordinal)
                || name.EndsWith("Edge", StringComparison.Ordinal))
            {
                continue;
            }
            typePool.Add(name);
        }

        // Precompute query-rooted shortest paths per type via reverse-BFS over edges.
        var rootSet = new HashSet<string>(StringComparer.Ordinal) { queryRoot };
        var pathsByType = EnumerateAllShortestPaths(edges, typePool, rootSet, maxPaths: 8, maxDepth: 6);

        var docByType = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var typeName in typePool)
        {
            var desc = typeDescriptions.GetValueOrDefault(typeName);
            var fldCoords = fieldsByType.GetValueOrDefault(typeName) ?? [];
            var paths = pathsByType.GetValueOrDefault(typeName) ?? [];
            docByType[typeName] = BuildTypeDoc(typeName, desc, fldCoords, edges, fieldDescriptions, paths);
        }

        var bm25 = Bm25Index.Build(docByType.Select(
            kvp => new KeyValuePair<string, string>(kvp.Key, kvp.Value)));

        // Trigram tokens for each type: type name + field names (BM25-tokenized).
        var trigramDocs = new List<KeyValuePair<string, IReadOnlyCollection<string>>>();
        foreach (var typeName in typePool)
        {
            var tokens = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in Bm25Index.Tokenize(typeName))
            {
                if (t.Length >= TrigramIndex.TokenLengthFloor)
                {
                    tokens.Add(t);
                }
            }
            foreach (var coord in fieldsByType.GetValueOrDefault(typeName) ?? [])
            {
                var dot = coord.IndexOf('.');
                if (dot < 0)
                {
                    continue;
                }
                var fieldName = coord[(dot + 1)..];
                foreach (var t in Bm25Index.Tokenize(fieldName))
                {
                    if (t.Length >= TrigramIndex.TokenLengthFloor)
                    {
                        tokens.Add(t);
                    }
                }
            }
            trigramDocs.Add(new KeyValuePair<string, IReadOnlyCollection<string>>(typeName, tokens));
        }
        var trigram = TrigramIndex.Build(trigramDocs);

        var frozenFieldsByType = fieldsByType.ToFrozenDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<string>)kvp.Value,
            StringComparer.Ordinal);

        var frozenPathsByType = pathsByType.ToFrozenDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<IReadOnlyList<string>>)kvp.Value,
            StringComparer.Ordinal);

        var frozenDocs = docByType.ToFrozenDictionary(StringComparer.Ordinal);

        var eligible = typePool.ToFrozenSet(StringComparer.Ordinal);
        return new TypeIndex(
            frozenDocs,
            frozenPathsByType,
            frozenFieldsByType,
            bm25,
            trigram,
            typeEmbeddings ?? new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal),
            eligible);
    }

    /// <summary>
    /// RRF-fused type ranking. When <paramref name="queryEmbedding"/> is
    /// provided and per-type embeddings exist, cosine over type embeddings is
    /// added as a third channel.
    /// </summary>
    public List<TypeHit> SearchTypes(string query, int topK, ReadOnlyMemory<float>? queryEmbedding)
    {
        var bmHits = Bm25.Search(query, topK: 200);
        var triHits = Trigram.Search(query, topK: 200);

        var rrf = new Dictionary<string, float>(StringComparer.Ordinal);
        for (var i = 0; i < bmHits.Count; i++)
        {
            var typeName = bmHits[i].Key;
            rrf[typeName] = rrf.GetValueOrDefault(typeName) + 1f / (RrfK + i + 1f);
        }
        for (var i = 0; i < triHits.Count; i++)
        {
            var typeName = triHits[i].Key;
            rrf[typeName] = rrf.GetValueOrDefault(typeName) + 1f / (RrfK + i + 1f);
        }

        if (queryEmbedding is { } qe && TypeEmbeddings.Count > 0)
        {
            var cosScores = new List<KeyValuePair<string, float>>(TypeEmbeddings.Count);
            foreach (var (typeName, vec) in TypeEmbeddings)
            {
                if (!RetrievalEligibleTypes.Contains(typeName))
                {
                    continue;
                }
                cosScores.Add(new KeyValuePair<string, float>(typeName, CosineSim(qe.Span, vec.Span)));
            }
            cosScores.Sort(static (a, b) => b.Value.CompareTo(a.Value));
            for (var i = 0; i < cosScores.Count; i++)
            {
                var typeName = cosScores[i].Key;
                rrf[typeName] = rrf.GetValueOrDefault(typeName) + 1f / (RrfK + i + 1f);
            }
        }

        var ordered = rrf
            .Where(kvp => RetrievalEligibleTypes.Contains(kvp.Key))
            .Select(kvp => new TypeHit(kvp.Key, kvp.Value))
            .OrderByDescending(h => h.Score)
            .Take(topK)
            .ToList();
        return ordered;
    }

    private static string BuildTypeDoc(
        string typeName,
        string? description,
        IReadOnlyList<string> fieldCoords,
        IReadOnlyDictionary<string, EdgeMetadata> edges,
        IReadOnlyDictionary<string, string?> fieldDescriptions,
        IReadOnlyList<IReadOnlyList<string>> paths)
    {
        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrWhiteSpace(description))
        {
            sb.Append(typeName).Append(" — ").Append(Truncate(description!, TypeDescTrunc));
        }
        else
        {
            sb.Append(typeName);
        }

        if (fieldCoords.Count > 0)
        {
            sb.Append("\n\nFields:");
            foreach (var coord in fieldCoords)
            {
                var fieldName = coord[(coord.IndexOf('.') + 1)..];
                var ret = edges.TryGetValue(coord, out var e) ? e.ReturnType : "";
                sb.Append("\n  ").Append(fieldName).Append(": ").Append(ret);
                if (fieldDescriptions.TryGetValue(coord, out var fd) && !string.IsNullOrWhiteSpace(fd))
                {
                    sb.Append("  ").Append(Truncate(fd!, FieldDescTrunc));
                }
            }
        }

        if (paths.Count > 0)
        {
            sb.Append("\n\nReachable via:");
            foreach (var p in paths.Take(8))
            {
                sb.Append("\n  - ").Append(string.Join('.', p));
            }
        }

        return sb.ToString();
    }

    private static string Truncate(string s, int n)
    {
        var trimmed = System.Text.RegularExpressions.Regex.Replace(s.Trim(), "\\s+", " ");
        if (trimmed.Length <= n)
        {
            return trimmed;
        }
        return trimmed[..(n - 1)] + "…";
    }

    private static Dictionary<string, IReadOnlyList<IReadOnlyList<string>>> EnumerateAllShortestPaths(
        IReadOnlyDictionary<string, EdgeMetadata> edges,
        IReadOnlyList<string> typePool,
        IReadOnlySet<string> rootTypeNames,
        int maxPaths,
        int maxDepth)
    {
        // Reverse-adjacency: returnType -> list of (coord, parentType)
        var incoming = new Dictionary<string, List<(string Coord, string Parent)>>(StringComparer.Ordinal);
        foreach (var e in edges.Values)
        {
            if (!incoming.TryGetValue(e.ReturnType, out var arr))
            {
                arr = [];
                incoming[e.ReturnType] = arr;
            }
            arr.Add((e.Coordinate, e.Parent));
        }

        var result = new Dictionary<string, IReadOnlyList<IReadOnlyList<string>>>(StringComparer.Ordinal);
        foreach (var target in typePool)
        {
            if (rootTypeNames.Contains(target))
            {
                result[target] = [Array.Empty<string>()];
                continue;
            }

            var pathsForType = new List<IReadOnlyList<string>>();
            var seenAtType = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<(string Type, List<string> Path, int Depth)>();
            queue.Enqueue((target, [], 0));
            while (queue.Count > 0 && pathsForType.Count < maxPaths)
            {
                var (type, path, depth) = queue.Dequeue();
                if (depth >= maxDepth)
                {
                    continue;
                }
                if (!incoming.TryGetValue(type, out var inEdges))
                {
                    continue;
                }
                foreach (var (coord, parent) in inEdges)
                {
                    var newPath = new List<string>(path.Count + 1) { coord };
                    newPath.AddRange(path);
                    if (rootTypeNames.Contains(parent))
                    {
                        pathsForType.Add(newPath);
                        if (pathsForType.Count >= maxPaths)
                        {
                            break;
                        }
                    }
                    else
                    {
                        var key = parent + "@" + (depth + 1);
                        if (!seenAtType.Add(key))
                        {
                            continue;
                        }
                        queue.Enqueue((parent, newPath, depth + 1));
                    }
                }
            }
            result[target] = pathsForType;
        }
        return result;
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

internal readonly record struct TypeHit(string Type, float Score);
