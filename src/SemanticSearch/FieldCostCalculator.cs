namespace HotChocolate.SemanticSearch;

/// <summary>
/// Computes the approximate SDL-token cost of including a field in the slice.
/// Mirrors <c>fieldCost()</c> in lib/explore/strategies/seeded-typetree-v2.ts.
/// The cost depends on the *current* <see cref="IncludedTypeNames"/> set, so
/// the same coordinate may return a different cost across calls — that is
/// intentional (see port-spec §6/§7 re-costing).
/// </summary>
internal sealed class FieldCostCalculator
{
    private readonly IReadOnlyDictionary<string, EdgeMetadata> _edges;
    private readonly IReadOnlyDictionary<string, SemanticTypeKind> _typeKindByName;
    private readonly IReadOnlySet<string> _rootTypeNames;
    private readonly string? _mutationRoot;
    private readonly string? _subscriptionRoot;
    private readonly bool _unwrapConnections;

    /// <summary>
    /// Mutable set tracking which type declarations are considered "already in
    /// the slice". Add to this as fields are picked and the strategy will
    /// credit subsequent edges that target the same type.
    /// </summary>
    public HashSet<string> IncludedTypeNames { get; } = new(StringComparer.Ordinal);

    public FieldCostCalculator(
        IReadOnlyDictionary<string, EdgeMetadata> edges,
        IReadOnlyDictionary<string, SemanticTypeKind> typeKindByName,
        IReadOnlySet<string> rootTypeNames,
        string? mutationRoot,
        string? subscriptionRoot,
        bool unwrapConnections)
    {
        _edges = edges;
        _typeKindByName = typeKindByName;
        _rootTypeNames = rootTypeNames;
        _mutationRoot = mutationRoot;
        _subscriptionRoot = subscriptionRoot;
        _unwrapConnections = unwrapConnections;
    }

    /// <summary>
    /// Mark a type as included. When <paramref name="typeName"/> is a
    /// Connection/Edge wrapper and connection-unwrap is enabled, the wrapped
    /// type is also marked so later edges that return the wrapped type get
    /// the KNOWN_TARGET credit (cost = 1).
    /// </summary>
    public void MarkTypeIncluded(string typeName)
    {
        if (string.IsNullOrEmpty(typeName))
        {
            return;
        }
        IncludedTypeNames.Add(typeName);
        if (_unwrapConnections)
        {
            var unwrapped = UnwrapConnection(typeName);
            if (unwrapped is not null)
            {
                IncludedTypeNames.Add(unwrapped);
            }
        }
    }

    public float Cost(string coordinate)
    {
        if (!_edges.TryGetValue(coordinate, out var edge))
        {
            return 1f;
        }
        return Cost(edge);
    }

    public float Cost(EdgeMetadata edge)
    {
        // Hard-exclude mutation/subscription roots.
        if ((_mutationRoot is not null && edge.ReturnType == _mutationRoot)
            || (_subscriptionRoot is not null && edge.ReturnType == _subscriptionRoot))
        {
            return 999f;
        }

        // KNOWN_TARGET: the return type is already declared in the slice.
        if (IncludedTypeNames.Contains(edge.ReturnType))
        {
            return 1f;
        }

        // Connection unwrap: target is a wrapper and its wrapped type is included.
        if (_unwrapConnections)
        {
            var unwrapped = UnwrapConnection(edge.ReturnType);
            if (unwrapped is not null && IncludedTypeNames.Contains(unwrapped))
            {
                return 2f;
            }
        }

        if (!_typeKindByName.TryGetValue(edge.ReturnType, out var kind))
        {
            kind = SemanticTypeKind.Scalar;
        }

        // Connection wrapper that will also pull in the wrapped object type.
        if (_unwrapConnections && UnwrapConnection(edge.ReturnType) is not null)
        {
            return kind switch
            {
                SemanticTypeKind.Object => 10f,
                SemanticTypeKind.Enum => 2f,
                _ => 1f,
            };
        }

        return kind switch
        {
            SemanticTypeKind.Scalar => 1f,
            SemanticTypeKind.Enum => 2f,
            SemanticTypeKind.Interface => 6f,
            SemanticTypeKind.Union => 6f,
            SemanticTypeKind.Object => 8f,
            _ => 1f,
        };
    }

    public static string? UnwrapConnection(string typeName)
    {
        if (typeName is null)
        {
            return null;
        }
        if (typeName.EndsWith("Connection", StringComparison.Ordinal) && typeName.Length > "Connection".Length)
        {
            return typeName[..^"Connection".Length];
        }
        if (typeName.EndsWith("Edge", StringComparison.Ordinal) && typeName.Length > "Edge".Length)
        {
            return typeName[..^"Edge".Length];
        }
        return null;
    }
}
