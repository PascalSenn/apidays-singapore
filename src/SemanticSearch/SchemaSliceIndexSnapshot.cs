using System.Collections.Frozen;
using System.Runtime.InteropServices;
using HotChocolate.Language;
using Microsoft.Extensions.VectorData;

namespace HotChocolate.SemanticSearch;

internal sealed class SchemaSliceIndexSnapshot(
    string fingerprint,
    VectorStoreCollection<string, SchemaSliceEmbeddingRecord> collection,
    Lazy<DocumentNode> parsedDocument,
    FrozenSet<string> rootTypeNames,
    FrozenDictionary<string, string> coordinateToParent,
    FrozenDictionary<string, FrozenSet<string>> typeToFields,
    FrozenDictionary<string, FrozenSet<string>> typeAnchors,
    FrozenDictionary<string, FrozenSet<string>> coordinateAnchors,
    FrozenDictionary<string, SchemaCoordinate[]> reverseMap,
    SchemaSliceOptions frozenOptions
) : IDisposable
{
    public string Fingerprint { get; } = fingerprint;
    public VectorStoreCollection<string, SchemaSliceEmbeddingRecord> Collection { get; } = collection;
    public Lazy<DocumentNode> ParsedDocument { get; } = parsedDocument;
    public FrozenSet<string> RootTypeNames { get; } = rootTypeNames;
    public FrozenDictionary<string, string> CoordinateToParent { get; } = coordinateToParent;
    public FrozenDictionary<string, FrozenSet<string>> TypeToFields { get; } = typeToFields;
    public FrozenDictionary<string, FrozenSet<string>> TypeAnchors { get; } = typeAnchors;
    public FrozenDictionary<string, FrozenSet<string>> CoordinateAnchors { get; } = coordinateAnchors;
    public FrozenDictionary<string, SchemaCoordinate[]> ReverseMap { get; } = reverseMap;
    public SchemaSliceOptions FrozenOptions { get; } = frozenOptions;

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

    public void Dispose() { }
}
