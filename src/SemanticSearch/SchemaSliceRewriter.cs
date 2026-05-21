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

    public SchemaSliceRewriter(
        HashSet<string> queryFieldsToKeep,
        HashSet<string> reachableTypes,
        HashSet<string> usedDirectiveNames,
        string queryTypeName)
    {
        _queryFieldsToKeep = queryFieldsToKeep;
        _reachableTypes = reachableTypes;
        _usedDirectiveNames = usedDirectiveNames;
        _queryTypeName = queryTypeName;
    }

    public DocumentNode Rewrite(DocumentNode document)
    {
        var kept = new List<IDefinitionNode>();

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
                        kept.Add(obj.WithFields(keptFields));
                    }
                    break;

                case ObjectTypeDefinitionNode obj
                    when obj.Name.Value is "Mutation" or "Subscription":
                    break;

                case ObjectTypeDefinitionNode obj:
                    if (_reachableTypes.Contains(obj.Name.Value))
                    {
                        kept.Add(def);
                    }
                    break;

                case InterfaceTypeDefinitionNode iface:
                    if (_reachableTypes.Contains(iface.Name.Value))
                    {
                        kept.Add(def);
                    }
                    break;

                case UnionTypeDefinitionNode union:
                    if (_reachableTypes.Contains(union.Name.Value))
                    {
                        kept.Add(def);
                    }
                    break;

                case EnumTypeDefinitionNode enumNode:
                    if (_reachableTypes.Contains(enumNode.Name.Value))
                    {
                        kept.Add(def);
                    }
                    break;

                case InputObjectTypeDefinitionNode inputObj:
                    if (_reachableTypes.Contains(inputObj.Name.Value))
                    {
                        kept.Add(def);
                    }
                    break;

                case ScalarTypeDefinitionNode scalar:
                    if (_reachableTypes.Contains(scalar.Name.Value)
                        && !_builtInScalars.Contains(scalar.Name.Value))
                    {
                        kept.Add(def);
                    }
                    break;

                case DirectiveDefinitionNode directive:
                    if (_usedDirectiveNames.Contains(directive.Name.Value))
                    {
                        kept.Add(def);
                    }
                    break;

                case SchemaDefinitionNode schemaDef:
                    var queryOps = schemaDef.OperationTypes
                        .Where(op => op.Operation == OperationType.Query)
                        .ToList();
                    if (queryOps.Count > 0)
                    {
                        kept.Add(schemaDef.WithOperationTypes(queryOps));
                    }
                    break;

                default:
                    kept.Add(def);
                    break;
            }
        }

        return document.WithDefinitions(kept);
    }
}
