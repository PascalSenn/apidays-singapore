using System.Collections.Frozen;
using System.Runtime.InteropServices;
using HotChocolate.Language;
using Microsoft.Extensions.VectorData;

namespace HotChocolate.SemanticSearch;

internal sealed class SchemaSliceIndexSnapshot : IDisposable
{
    public SchemaSliceIndexSnapshot(
        string fingerprint,
        VectorStoreCollection<string, SchemaSliceEmbeddingRecord> collection,
        Lazy<DocumentNode> parsedDocument,
        FrozenSet<string> rootTypeNames,
        IReadOnlyList<string> rootTypePreference,
        string queryRoot,
        string? mutationRoot,
        string? subscriptionRoot,
        FrozenDictionary<string, string> coordinateToParent,
        FrozenDictionary<string, FrozenSet<string>> typeToFields,
        FrozenDictionary<string, FrozenSet<string>> typeAnchors,
        FrozenDictionary<string, FrozenSet<string>> coordinateAnchors,
        FrozenDictionary<string, SchemaCoordinate[]> reverseMap,
        IReadOnlyDictionary<string, EdgeMetadata> edges,
        IReadOnlyDictionary<string, SemanticTypeKind> typeKindByName,
        IReadOnlyDictionary<string, string?> typeDescriptions,
        IReadOnlyDictionary<string, string?> fieldDescriptions,
        IReadOnlyDictionary<string, ReadOnlyMemory<float>> coordinateEmbeddings,
        IReadOnlyDictionary<string, ReadOnlyMemory<float>> typeEmbeddings,
        IReadOnlyDictionary<string, ReadOnlyMemory<float>> elementEmbeddings,
        SchemaSliceOptions frozenOptions)
    {
        Fingerprint = fingerprint;
        Collection = collection;
        ParsedDocument = parsedDocument;
        RootTypeNames = rootTypeNames;
        RootTypePreference = rootTypePreference;
        QueryRoot = queryRoot;
        MutationRoot = mutationRoot;
        SubscriptionRoot = subscriptionRoot;
        CoordinateToParent = coordinateToParent;
        TypeToFields = typeToFields;
        TypeAnchors = typeAnchors;
        CoordinateAnchors = coordinateAnchors;
        ReverseMap = reverseMap;
        Edges = edges;
        TypeKindByName = typeKindByName;
        TypeDescriptions = typeDescriptions;
        FieldDescriptions = fieldDescriptions;
        CoordinateEmbeddings = coordinateEmbeddings;
        ElementEmbeddings = elementEmbeddings;
        FrozenOptions = frozenOptions;

        var objectLike = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, kind) in typeKindByName)
        {
            if (kind is SemanticTypeKind.Object or SemanticTypeKind.Interface or SemanticTypeKind.Union)
            {
                objectLike.Add(name);
            }
        }
        KnownObjectLikeTypes = objectLike;

        TypeIndex = TypeIndex.Build(
            edges,
            typeKindByName,
            typeDescriptions,
            fieldDescriptions,
            queryRoot,
            mutationRoot,
            subscriptionRoot,
            typeEmbeddings);

        // Per-coordinate BM25 / trigram over the rendered chunk text.
        Bm25 = Bm25Index.Build(fieldDescriptions.Select(
            kvp => new KeyValuePair<string, string>(kvp.Key, kvp.Value ?? string.Empty)));

        var trigramDocs = new List<KeyValuePair<string, IReadOnlyCollection<string>>>();
        foreach (var (coord, _) in fieldDescriptions)
        {
            // coordinate tokens: parent + member name
            var tokens = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in Bm25Index.Tokenize(coord))
            {
                if (t.Length >= TrigramIndex.TokenLengthFloor)
                {
                    tokens.Add(t);
                }
            }
            trigramDocs.Add(new KeyValuePair<string, IReadOnlyCollection<string>>(coord, tokens));
        }
        Trigram = TrigramIndex.Build(trigramDocs);

        PathsResolver = new PathsToRootResolver(
            edges,
            rootTypeNames,
            rootTypePreference,
            mutationRoot,
            KnownObjectLikeTypes);

        FanOut = BuildFanOut(edges);
    }

    public string Fingerprint { get; }
    public VectorStoreCollection<string, SchemaSliceEmbeddingRecord> Collection { get; }
    public Lazy<DocumentNode> ParsedDocument { get; }
    public FrozenSet<string> RootTypeNames { get; }
    public IReadOnlyList<string> RootTypePreference { get; }
    public string QueryRoot { get; }
    public string? MutationRoot { get; }
    public string? SubscriptionRoot { get; }
    public FrozenDictionary<string, string> CoordinateToParent { get; }
    public FrozenDictionary<string, FrozenSet<string>> TypeToFields { get; }
    public FrozenDictionary<string, FrozenSet<string>> TypeAnchors { get; }
    public FrozenDictionary<string, FrozenSet<string>> CoordinateAnchors { get; }
    public FrozenDictionary<string, SchemaCoordinate[]> ReverseMap { get; }
    public IReadOnlyDictionary<string, EdgeMetadata> Edges { get; }
    public IReadOnlyDictionary<string, SemanticTypeKind> TypeKindByName { get; }
    public IReadOnlyDictionary<string, string?> TypeDescriptions { get; }
    public IReadOnlyDictionary<string, string?> FieldDescriptions { get; }
    public IReadOnlyDictionary<string, ReadOnlyMemory<float>> CoordinateEmbeddings { get; }

    /// <summary>
    /// Per-sub-element embeddings (arguments, input fields, enum values) keyed by
    /// <c>arg:Parent.field(argName)</c> / <c>in:InputType.field</c> /
    /// <c>enum:EnumType.VALUE</c>. Drives cosine-aware render compaction.
    /// </summary>
    public IReadOnlyDictionary<string, ReadOnlyMemory<float>> ElementEmbeddings { get; }

    public IReadOnlySet<string> KnownObjectLikeTypes { get; }
    public TypeIndex TypeIndex { get; }
    public Bm25Index Bm25 { get; }
    public TrigramIndex Trigram { get; }
    public PathsToRootResolver PathsResolver { get; }
    public IReadOnlyDictionary<string, int> FanOut { get; }
    public SchemaSliceOptions FrozenOptions { get; }

    public List<SchemaCoordinatePath> FindPathsToRoot(
        SchemaCoordinate coordinate,
        int maxPaths,
        CancellationToken ct)
    {
        var startTypeName = coordinate.Name;
        var paths = new List<SchemaCoordinatePath>();

        if (RootTypeNames.Contains(startTypeName))
        {
            if (coordinate.MemberName is not null)
            {
                paths.Add(new SchemaCoordinatePath([coordinate]));
            }
            return paths;
        }

        var queue = new Queue<(string TypeName, List<SchemaCoordinate> Path)>();
        queue.Enqueue((startTypeName, []));
        var visited = new HashSet<string>(StringComparer.Ordinal) { startTypeName };

        while (queue.Count > 0 && paths.Count < maxPaths)
        {
            ct.ThrowIfCancellationRequested();
            var (currentType, currentPath) = queue.Dequeue();

            if (!ReverseMap.TryGetValue(currentType, out var references))
            {
                continue;
            }

            foreach (var reference in references)
            {
                if (!visited.Add(reference.Name))
                {
                    continue;
                }

                var newPath = new List<SchemaCoordinate>(currentPath.Count + 1) { reference };
                newPath.AddRange(currentPath);

                if (RootTypeNames.Contains(reference.Name))
                {
                    if (coordinate.MemberName is not null)
                    {
                        newPath.Add(coordinate);
                    }
                    paths.Add(new SchemaCoordinatePath(CollectionsMarshal.AsSpan(newPath)));
                    if (paths.Count >= maxPaths)
                    {
                        break;
                    }
                }
                else
                {
                    queue.Enqueue((reference.Name, newPath));
                }
            }
        }

        paths.Sort(static (a, b) => a.Count.CompareTo(b.Count));
        return paths;
    }

    private static Dictionary<string, int> BuildFanOut(IReadOnlyDictionary<string, EdgeMetadata> edges)
    {
        var fanOut = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var edge in edges.Values)
        {
            fanOut[edge.Parent] = fanOut.GetValueOrDefault(edge.Parent) + 1;
        }
        return fanOut;
    }

    /// <summary>
    /// Cosine relevance of a sub-element to the query, or <c>-1</c> when the
    /// element has no embedding (treated as irrelevant by the renderer).
    /// </summary>
    public float ElementRelevance(ReadOnlyMemory<float> queryVector, string elementKey)
    {
        if (!ElementEmbeddings.TryGetValue(elementKey, out var vec))
        {
            return -1f;
        }

        var a = queryVector.Span;
        var b = vec.Span;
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
            return -1f;
        }
        return dot / (MathF.Sqrt(na) * MathF.Sqrt(nb));
    }

    public void Dispose() { }
}
