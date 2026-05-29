using System.Collections.Frozen;
using HotChocolate.Types;

namespace HotChocolate.SemanticSearch;

internal readonly record struct AnchorResult(
    FrozenDictionary<string, FrozenSet<string>> TypeAnchors,
    FrozenDictionary<string, FrozenSet<string>> CoordinateAnchors);

internal readonly record struct ClosureResult(
    HashSet<string> ReachableTypes,
    HashSet<string> UsedDirectiveNames);

internal static class SchemaForwardWalker
{
    public static AnchorResult ComputeAnchors(ISchemaDefinition schema)
    {
        var rootTypeNames = CollectRootTypeNames(schema);
        var typeAnchors = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var coordinateAnchors = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        foreach (var field in schema.QueryType.Fields)
        {
            if (field.IsIntrospectionField)
            {
                continue;
            }

            var rootCoord = field.Coordinate.ToString();

            AddAnchor(coordinateAnchors, rootCoord, rootCoord);

            var visited = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<ITypeDefinition>();
            SeedFieldEdges(field, queue, visited, schema);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                AddAnchor(typeAnchors, current.Name, rootCoord);
                WalkTypeEdges(current, rootCoord, visited, queue, typeAnchors, coordinateAnchors, rootTypeNames, schema);
            }
        }

        return new AnchorResult(
            typeAnchors.ToFrozenDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value.ToFrozenSet(StringComparer.Ordinal),
                StringComparer.Ordinal),
            coordinateAnchors.ToFrozenDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value.ToFrozenSet(StringComparer.Ordinal),
                StringComparer.Ordinal));
    }

    public static ClosureResult ComputeClosure(
        ISchemaDefinition schema,
        IReadOnlyList<string> rootFieldNames)
    {
        var reachableTypes = new HashSet<string>(StringComparer.Ordinal);
        var usedDirectiveNames = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<ITypeDefinition>();

        var queryType = schema.QueryType;
        foreach (var rootFieldName in rootFieldNames)
        {
            var field = queryType.Fields[rootFieldName];

            EnqueueForClosure(field.Type.NamedType(), visited, queue, reachableTypes);
            foreach (var arg in field.Arguments)
            {
                EnqueueForClosure(arg.Type.NamedType(), visited, queue, reachableTypes);
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            reachableTypes.Add(current.Name);

            switch (current)
            {
                case IComplexTypeDefinition complex:
                    foreach (var field in complex.Fields)
                    {
                        if (field.IsIntrospectionField)
                        {
                            continue;
                        }

                        EnqueueForClosure(field.Type.NamedType(), visited, queue, reachableTypes);
                        foreach (var arg in field.Arguments)
                        {
                            EnqueueForClosure(arg.Type.NamedType(), visited, queue, reachableTypes);
                        }
                    }

                    if (current is IObjectTypeDefinition obj)
                    {
                        foreach (var iface in obj.Implements)
                        {
                            EnqueueForClosure(iface, visited, queue, reachableTypes);
                        }
                    }
                    break;

                case IUnionTypeDefinition union:
                    foreach (var member in union.Types)
                    {
                        EnqueueForClosure(member, visited, queue, reachableTypes);
                    }
                    break;

                case IInputObjectTypeDefinition input:
                    foreach (var field in input.Fields)
                    {
                        EnqueueForClosure(field.Type.NamedType(), visited, queue, reachableTypes);
                    }
                    break;
            }
        }

        return new ClosureResult(reachableTypes, usedDirectiveNames);
    }

    private static void WalkTypeEdges(
        ITypeDefinition current,
        string rootCoord,
        HashSet<string> visited,
        Queue<ITypeDefinition> queue,
        Dictionary<string, HashSet<string>> typeAnchors,
        Dictionary<string, HashSet<string>> coordinateAnchors,
        HashSet<string> rootTypeNames,
        ISchemaDefinition schema)
    {
        switch (current)
        {
            case IComplexTypeDefinition complex:
                foreach (var field in complex.Fields)
                {
                    if (field.IsIntrospectionField)
                    {
                        continue;
                    }

                    AddAnchor(coordinateAnchors, field.Coordinate.ToString(), rootCoord);

                    var returnType = field.Type.NamedType();
                    EnqueueNamedType(returnType, visited, queue);

                    foreach (var arg in field.Arguments)
                    {
                        var argType = arg.Type.NamedType();
                        EnqueueNamedType(argType, visited, queue);
                    }
                }

                if (current is IObjectTypeDefinition obj)
                {
                    foreach (var iface in obj.Implements)
                    {
                        EnqueueNamedType(iface, visited, queue);
                    }
                }
                break;

            case IUnionTypeDefinition union:
                foreach (var member in union.Types)
                {
                    EnqueueNamedType(member, visited, queue);
                }
                break;

            case IInputObjectTypeDefinition input:
                foreach (var field in input.Fields)
                {
                    AddAnchor(coordinateAnchors, field.Coordinate.ToString(), rootCoord);
                    var fieldType = field.Type.NamedType();
                    EnqueueNamedType(fieldType, visited, queue);
                }
                break;
        }
    }

    private static void SeedFieldEdges(
        IOutputFieldDefinition field,
        Queue<ITypeDefinition> queue,
        HashSet<string> visited,
        ISchemaDefinition schema)
    {
        var returnType = field.Type.NamedType();
        EnqueueNamedType(returnType, visited, queue);

        foreach (var arg in field.Arguments)
        {
            var argType = arg.Type.NamedType();
            EnqueueNamedType(argType, visited, queue);
        }
    }

    private static void EnqueueNamedType(
        ITypeDefinition type,
        HashSet<string> visited,
        Queue<ITypeDefinition> queue)
    {
        if (type is IScalarTypeDefinition)
        {
            return;
        }

        if (visited.Add(type.Name))
        {
            queue.Enqueue(type);
        }
    }

    private static void EnqueueForClosure(
        ITypeDefinition type,
        HashSet<string> visited,
        Queue<ITypeDefinition> queue,
        HashSet<string> reachableTypes)
    {
        if (!visited.Add(type.Name))
        {
            return;
        }

        if (type is IScalarTypeDefinition)
        {
            reachableTypes.Add(type.Name);
            return;
        }

        queue.Enqueue(type);
    }

    private static void AddAnchor(
        Dictionary<string, HashSet<string>> map,
        string key,
        string rootCoord)
    {
        if (!map.TryGetValue(key, out var set))
        {
            set = new HashSet<string>(StringComparer.Ordinal);
            map[key] = set;
        }
        set.Add(rootCoord);
    }

    private static HashSet<string> CollectRootTypeNames(ISchemaDefinition schema)
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { schema.QueryType.Name };
        if (schema.MutationType is not null)
        {
            names.Add(schema.MutationType.Name);
        }
        if (schema.SubscriptionType is not null)
        {
            names.Add(schema.SubscriptionType.Name);
        }
        return names;
    }

}
