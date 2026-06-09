using HotChocolate.Language;

namespace HotChocolate.SemanticSearch;

/// <summary>
/// Diffs a computed slice against a schema the caller already has, returning only
/// what's new. Types absent from the caller's schema are emitted in full; types
/// the caller already has are emitted as <c>extend</c> declarations carrying only
/// their new fields / enum values / union members. Comparison is by name, which
/// matches <c>extend</c> semantics (it adds members; it cannot alter existing
/// ones). The schema operation block is omitted — the caller already has its root.
/// </summary>
internal static class SchemaSliceDiff
{
    private static readonly IReadOnlyList<DirectiveNode> _noDirectives = [];
    private static readonly IReadOnlyList<NamedTypeNode> _noInterfaces = [];

    public static DocumentNode Diff(DocumentNode slice, DocumentNode existing)
    {
        var knownTypes = new HashSet<string>(StringComparer.Ordinal);
        var knownMembers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        IndexExisting(existing, knownTypes, knownMembers);

        HashSet<string> Members(string type)
            => knownMembers.TryGetValue(type, out var s) ? s : [];

        var definitions = new List<IDefinitionNode>();
        foreach (var def in slice.Definitions)
        {
            switch (def)
            {
                case ObjectTypeDefinitionNode o:
                    if (!knownTypes.Contains(o.Name.Value))
                    {
                        definitions.Add(o);
                    }
                    else
                    {
                        var newFields = NewFields(o.Fields, Members(o.Name.Value));
                        if (newFields.Count > 0)
                        {
                            definitions.Add(new ObjectTypeExtensionNode(
                                null, o.Name, _noDirectives, _noInterfaces, newFields));
                        }
                    }
                    break;

                case InterfaceTypeDefinitionNode i:
                    if (!knownTypes.Contains(i.Name.Value))
                    {
                        definitions.Add(i);
                    }
                    else
                    {
                        var newFields = NewFields(i.Fields, Members(i.Name.Value));
                        if (newFields.Count > 0)
                        {
                            definitions.Add(new InterfaceTypeExtensionNode(
                                null, i.Name, _noDirectives, _noInterfaces, newFields));
                        }
                    }
                    break;

                case InputObjectTypeDefinitionNode inp:
                    if (!knownTypes.Contains(inp.Name.Value))
                    {
                        definitions.Add(inp);
                    }
                    else
                    {
                        var newFields = inp.Fields.Where(f => !Members(inp.Name.Value).Contains(f.Name.Value)).ToList();
                        if (newFields.Count > 0)
                        {
                            definitions.Add(new InputObjectTypeExtensionNode(
                                null, inp.Name, _noDirectives, newFields));
                        }
                    }
                    break;

                case EnumTypeDefinitionNode e:
                    if (!knownTypes.Contains(e.Name.Value))
                    {
                        definitions.Add(e);
                    }
                    else
                    {
                        var newValues = e.Values.Where(v => !Members(e.Name.Value).Contains(v.Name.Value)).ToList();
                        if (newValues.Count > 0)
                        {
                            definitions.Add(new EnumTypeExtensionNode(null, e.Name, _noDirectives, newValues));
                        }
                    }
                    break;

                case UnionTypeDefinitionNode u:
                    if (!knownTypes.Contains(u.Name.Value))
                    {
                        definitions.Add(u);
                    }
                    else
                    {
                        var newMembers = u.Types.Where(t => !Members(u.Name.Value).Contains(t.Name.Value)).ToList();
                        if (newMembers.Count > 0)
                        {
                            definitions.Add(new UnionTypeExtensionNode(null, u.Name, _noDirectives, newMembers));
                        }
                    }
                    break;

                case ScalarTypeDefinitionNode s:
                    if (!knownTypes.Contains(s.Name.Value))
                    {
                        definitions.Add(s); // a new scalar has no body to extend
                    }
                    break;

                // The schema operation block is the caller's; never part of a diff.
                case SchemaDefinitionNode:
                    break;
            }
        }

        return slice.WithDefinitions(definitions);
    }

    private static List<FieldDefinitionNode> NewFields(
        IReadOnlyList<FieldDefinitionNode> fields, HashSet<string> known)
        => fields.Where(f => !known.Contains(f.Name.Value)).ToList();

    private static void IndexExisting(
        DocumentNode existing,
        HashSet<string> knownTypes,
        Dictionary<string, HashSet<string>> knownMembers)
    {
        void Add(string type, IEnumerable<string> members)
        {
            knownTypes.Add(type);
            if (!knownMembers.TryGetValue(type, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                knownMembers[type] = set;
            }
            foreach (var m in members)
            {
                set.Add(m);
            }
        }

        foreach (var def in existing.Definitions)
        {
            switch (def)
            {
                case ObjectTypeDefinitionNode o:
                    Add(o.Name.Value, o.Fields.Select(f => f.Name.Value));
                    break;
                case ObjectTypeExtensionNode o:
                    Add(o.Name.Value, o.Fields.Select(f => f.Name.Value));
                    break;
                case InterfaceTypeDefinitionNode i:
                    Add(i.Name.Value, i.Fields.Select(f => f.Name.Value));
                    break;
                case InterfaceTypeExtensionNode i:
                    Add(i.Name.Value, i.Fields.Select(f => f.Name.Value));
                    break;
                case InputObjectTypeDefinitionNode inp:
                    Add(inp.Name.Value, inp.Fields.Select(f => f.Name.Value));
                    break;
                case InputObjectTypeExtensionNode inp:
                    Add(inp.Name.Value, inp.Fields.Select(f => f.Name.Value));
                    break;
                case EnumTypeDefinitionNode e:
                    Add(e.Name.Value, e.Values.Select(v => v.Name.Value));
                    break;
                case EnumTypeExtensionNode e:
                    Add(e.Name.Value, e.Values.Select(v => v.Name.Value));
                    break;
                case UnionTypeDefinitionNode u:
                    Add(u.Name.Value, u.Types.Select(t => t.Name.Value));
                    break;
                case UnionTypeExtensionNode u:
                    Add(u.Name.Value, u.Types.Select(t => t.Name.Value));
                    break;
                case ScalarTypeDefinitionNode s:
                    Add(s.Name.Value, []);
                    break;
            }
        }
    }
}
