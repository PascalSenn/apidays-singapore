using HotChocolate.Language;

namespace HotChocolate.SemanticSearch;

internal sealed class SchemaSliceRewriter
{
    private static readonly HashSet<string> _builtInScalars = new(StringComparer.Ordinal)
    {
        "String", "Int", "Float", "Boolean", "ID",
    };

    private readonly HashSet<string> _queryFieldsToKeep;
    private readonly HashSet<string> _reachableTypes;
    private readonly HashSet<string> _usedDirectiveNames;
    private readonly string _queryTypeName;
    private readonly string? _mutationTypeName;
    private readonly string? _subscriptionTypeName;

    public SchemaSliceRewriter(
        HashSet<string> queryFieldsToKeep,
        HashSet<string> reachableTypes,
        HashSet<string> usedDirectiveNames,
        string queryTypeName,
        string? mutationTypeName = null,
        string? subscriptionTypeName = null)
    {
        _queryFieldsToKeep = queryFieldsToKeep;
        _reachableTypes = reachableTypes;
        _usedDirectiveNames = usedDirectiveNames;
        _queryTypeName = queryTypeName;
        _mutationTypeName = mutationTypeName;
        _subscriptionTypeName = subscriptionTypeName;
    }

    public DocumentNode Rewrite(DocumentNode document)
    {
        var candidates = new List<IDefinitionNode>();

        foreach (var def in document.Definitions)
        {
            switch (def)
            {
                case ObjectTypeDefinitionNode obj
                    when string.Equals(obj.Name.Value, _queryTypeName, StringComparison.Ordinal):
                    var keptFields = obj.Fields
                        .Where(f => _queryFieldsToKeep.Contains(f.Name.Value))
                        .ToList();
                    if (keptFields.Count > 0)
                    {
                        candidates.Add(obj.WithFields(keptFields));
                    }
                    break;

                case ObjectTypeDefinitionNode obj
                    when IsExcludedRootType(obj.Name.Value):
                    break;

                case ObjectTypeDefinitionNode obj:
                    if (_reachableTypes.Contains(obj.Name.Value))
                    {
                        candidates.Add(def);
                    }
                    break;

                case InterfaceTypeDefinitionNode iface:
                    if (_reachableTypes.Contains(iface.Name.Value))
                    {
                        candidates.Add(def);
                    }
                    break;

                case UnionTypeDefinitionNode union:
                    if (_reachableTypes.Contains(union.Name.Value))
                    {
                        candidates.Add(def);
                    }
                    break;

                case EnumTypeDefinitionNode enumNode:
                    if (_reachableTypes.Contains(enumNode.Name.Value))
                    {
                        candidates.Add(def);
                    }
                    break;

                case InputObjectTypeDefinitionNode inputObj:
                    if (_reachableTypes.Contains(inputObj.Name.Value))
                    {
                        candidates.Add(def);
                    }
                    break;

                case ScalarTypeDefinitionNode scalar:
                    if (_reachableTypes.Contains(scalar.Name.Value)
                        && !_builtInScalars.Contains(scalar.Name.Value))
                    {
                        candidates.Add(def);
                    }
                    break;

                case DirectiveDefinitionNode directive:
                    if (_usedDirectiveNames.Contains(directive.Name.Value))
                    {
                        candidates.Add(def);
                    }
                    break;

                case SchemaDefinitionNode schemaDef:
                    var queryOps = schemaDef.OperationTypes
                        .Where(op => op.Operation == OperationType.Query)
                        .ToList();
                    if (queryOps.Count > 0)
                    {
                        candidates.Add(schemaDef.WithOperationTypes(queryOps));
                    }
                    break;
            }
        }

        var referencedNames = CollectReferencedTypeNames(candidates);
        referencedNames.Add(_queryTypeName);

        var kept = new List<IDefinitionNode>();
        foreach (var def in candidates)
        {
            switch (def)
            {
                case SchemaDefinitionNode:
                case DirectiveDefinitionNode:
                    kept.Add(def);
                    break;

                case INamedSyntaxNode named:
                    if (referencedNames.Contains(named.Name.Value))
                    {
                        kept.Add(def);
                    }
                    break;
            }
        }

        return document.WithDefinitions(kept);
    }

    private bool IsExcludedRootType(string typeName)
    {
        if (_mutationTypeName is not null
            && string.Equals(typeName, _mutationTypeName, StringComparison.Ordinal))
        {
            return true;
        }
        if (_subscriptionTypeName is not null
            && string.Equals(typeName, _subscriptionTypeName, StringComparison.Ordinal))
        {
            return true;
        }
        return false;
    }

    private static HashSet<string> CollectReferencedTypeNames(
        List<IDefinitionNode> definitions)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var def in definitions)
        {
            switch (def)
            {
                case ObjectTypeDefinitionNode obj:
                    foreach (var field in obj.Fields)
                    {
                        names.Add(ExtractNamedType(field.Type));
                        foreach (var arg in field.Arguments)
                        {
                            names.Add(ExtractNamedType(arg.Type));
                        }
                    }
                    foreach (var iface in obj.Interfaces)
                    {
                        names.Add(iface.Name.Value);
                    }
                    break;

                case InterfaceTypeDefinitionNode iface:
                    foreach (var field in iface.Fields)
                    {
                        names.Add(ExtractNamedType(field.Type));
                        foreach (var arg in field.Arguments)
                        {
                            names.Add(ExtractNamedType(arg.Type));
                        }
                    }
                    break;

                case UnionTypeDefinitionNode union:
                    foreach (var member in union.Types)
                    {
                        names.Add(member.Name.Value);
                    }
                    break;

                case InputObjectTypeDefinitionNode input:
                    foreach (var field in input.Fields)
                    {
                        names.Add(ExtractNamedType(field.Type));
                    }
                    break;
            }
        }

        return names;
    }

    private static string ExtractNamedType(ITypeNode type)
    {
        return type switch
        {
            NamedTypeNode named => named.Name.Value,
            NonNullTypeNode nonNull => ExtractNamedType(nonNull.Type),
            ListTypeNode list => ExtractNamedType(list.Type),
            _ => string.Empty,
        };
    }
}
