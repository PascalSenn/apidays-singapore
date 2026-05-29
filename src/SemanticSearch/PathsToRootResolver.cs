namespace HotChocolate.SemanticSearch;

/// <summary>
/// Reverse-BFS paths-to-root closure with root-preference ordering.
/// Mirrors lib/explore/paths-to-root.ts.
///
/// Paths are ranked by (root preference, shortest, lexicographic).
/// Mutation paths are dropped unless explicitly requested.
/// </summary>
internal sealed class PathsToRootResolver
{
    private readonly IReadOnlyDictionary<string, EdgeMetadata> _edges;
    private readonly IReadOnlySet<string> _rootTypeNames;
    private readonly IReadOnlyList<string> _rootPreference;
    private readonly string? _mutationRoot;
    private readonly IReadOnlySet<string> _knownObjectLikeTypes;
    private readonly Dictionary<string, List<IncomingEdge>> _reverseAdjacency;

    public PathsToRootResolver(
        IReadOnlyDictionary<string, EdgeMetadata> edges,
        IReadOnlySet<string> rootTypeNames,
        IReadOnlyList<string> rootPreference,
        string? mutationRoot,
        IReadOnlySet<string> knownObjectLikeTypes)
    {
        _edges = edges;
        _rootTypeNames = rootTypeNames;
        _rootPreference = rootPreference;
        _mutationRoot = mutationRoot;
        _knownObjectLikeTypes = knownObjectLikeTypes;

        _reverseAdjacency = new Dictionary<string, List<IncomingEdge>>(StringComparer.Ordinal);
        foreach (var edge in edges.Values)
        {
            if (!_reverseAdjacency.TryGetValue(edge.ReturnType, out var arr))
            {
                arr = [];
                _reverseAdjacency[edge.ReturnType] = arr;
            }
            arr.Add(new IncomingEdge(edge.Coordinate, edge.Parent));
        }
    }

    public List<IReadOnlyList<string>> PathsToRoot(
        string targetType,
        int maxPaths = 5,
        int maxDepth = 6,
        bool includeMutationPaths = false)
    {
        if (_rootTypeNames.Contains(targetType))
        {
            return [[]];
        }

        var found = new List<Found>();
        var collectCap = maxPaths * 4;

        var queue = new Queue<Frontier>();
        queue.Enqueue(new Frontier(targetType, [], new HashSet<string>(StringComparer.Ordinal)));

        while (queue.Count > 0 && found.Count < collectCap)
        {
            var cur = queue.Dequeue();
            if (cur.PathReverse.Count >= maxDepth)
            {
                continue;
            }
            if (!_reverseAdjacency.TryGetValue(cur.Type, out var incoming))
            {
                continue;
            }

            foreach (var edge in incoming)
            {
                if (cur.Visited.Contains(edge.FieldCoord))
                {
                    continue;
                }
                var nextVisited = new HashSet<string>(cur.Visited, StringComparer.Ordinal)
                {
                    edge.FieldCoord,
                };
                var nextPathReverse = new List<string>(cur.PathReverse.Count + 1)
                {
                    edge.FieldCoord,
                };
                nextPathReverse.AddRange(cur.PathReverse);

                if (_rootTypeNames.Contains(edge.ParentType))
                {
                    var forward = new List<string>(nextPathReverse);
                    forward.Reverse();
                    found.Add(new Found(forward, edge.ParentType));
                    if (found.Count >= collectCap)
                    {
                        break;
                    }
                }
                else
                {
                    queue.Enqueue(new Frontier(edge.ParentType, nextPathReverse, nextVisited));
                }
            }
        }

        IEnumerable<Found> pool = found;
        if (!includeMutationPaths && _mutationRoot is not null)
        {
            pool = pool.Where(f => f.RootType != _mutationRoot);
        }

        var ordered = pool
            .OrderBy(f => PrefIdx(f.RootType))
            .ThenBy(f => f.Path.Count)
            .ThenBy(f => string.Join('|', f.Path), StringComparer.Ordinal)
            .Take(maxPaths)
            .Select(f => (IReadOnlyList<string>)f.Path)
            .ToList();
        return ordered;
    }

    /// <summary>
    /// Compute the union of all coordinates on any path-to-root for any target
    /// type. Optionally expands each type with its Connection/Edge wrappers.
    /// </summary>
    public List<string> Closure(
        IReadOnlyCollection<string> targetTypes,
        int maxPaths = 5,
        int maxDepth = 6,
        bool includeMutationPaths = false,
        bool expandConnectionWrappers = true)
    {
        var targets = expandConnectionWrappers
            ? ExpandWithWrappers(targetTypes)
            : new List<string>(targetTypes);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var target in targets)
        {
            var paths = PathsToRoot(target, maxPaths, maxDepth, includeMutationPaths);
            foreach (var path in paths)
            {
                foreach (var coord in path)
                {
                    if (seen.Add(coord))
                    {
                        result.Add(coord);
                    }
                }
            }
        }
        return result;
    }

    public List<string> ExpandWithWrappers(IReadOnlyCollection<string> typeNames)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var t in typeNames)
        {
            if (seen.Add(t))
            {
                result.Add(t);
            }
            foreach (var suffix in new[] { "Connection", "Edge" })
            {
                var wrapped = t + suffix;
                if (_knownObjectLikeTypes.Contains(wrapped) && seen.Add(wrapped))
                {
                    result.Add(wrapped);
                }
            }
        }
        return result;
    }

    private int PrefIdx(string rootName)
    {
        for (var i = 0; i < _rootPreference.Count; i++)
        {
            if (_rootPreference[i] == rootName)
            {
                return i;
            }
        }
        return _rootPreference.Count;
    }

    private readonly record struct IncomingEdge(string FieldCoord, string ParentType);

    private sealed record Frontier(string Type, List<string> PathReverse, HashSet<string> Visited);

    private sealed record Found(List<string> Path, string RootType);
}
