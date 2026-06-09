using HotChocolate.Language;

namespace HotChocolate.SemanticSearch;

/// <summary>
/// Slims a schema document for return: always prunes directives (usages on every
/// node, plus directive definitions), and removes descriptions unless they were
/// explicitly opted back in. LLM callers are not charged tokens for directives or
/// prose they did not ask for.
/// </summary>
internal static class SchemaDescriptionStripper
{
    private static readonly IReadOnlyList<DirectiveNode> _noDirectives = [];

    /// <summary>
    /// Renders <paramref name="schema"/> as SDL with directives pruned and (unless
    /// <paramref name="includeDescriptions"/>) descriptions removed.
    /// </summary>
    public static string ToSdl(ISchemaDefinition schema, bool includeDescriptions)
        => Strip(Utf8GraphQLParser.Parse(schema.ToString()), stripDescriptions: !includeDescriptions)
            .ToString(true);

    /// <summary>
    /// Returns a copy of <paramref name="document"/> with all directives pruned
    /// (usages on types/fields/arguments/input-fields/enum-values, and every
    /// directive definition) and, when <paramref name="stripDescriptions"/>,
    /// descriptions removed.
    /// </summary>
    public static DocumentNode Strip(DocumentNode document, bool stripDescriptions = true)
    {
        var definitions = new List<IDefinitionNode>(document.Definitions.Count);
        foreach (var definition in document.Definitions)
        {
            if (definition is DirectiveDefinitionNode)
            {
                continue; // prune directive definitions entirely
            }
            definitions.Add(StripDefinition(definition, stripDescriptions));
        }

        return document.WithDefinitions(definitions);
    }

    private static IDefinitionNode StripDefinition(IDefinitionNode definition, bool stripDescriptions)
    {
        switch (definition)
        {
            case ObjectTypeDefinitionNode obj:
                return Describe(
                    obj.WithDirectives(_noDirectives).WithFields(StripFields(obj.Fields, stripDescriptions)),
                    stripDescriptions);

            case InterfaceTypeDefinitionNode iface:
                return Describe(
                    iface.WithDirectives(_noDirectives).WithFields(StripFields(iface.Fields, stripDescriptions)),
                    stripDescriptions);

            case InputObjectTypeDefinitionNode input:
                return Describe(
                    input.WithDirectives(_noDirectives).WithFields(StripInputValues(input.Fields, stripDescriptions)),
                    stripDescriptions);

            case EnumTypeDefinitionNode enumType:
                return Describe(
                    enumType.WithDirectives(_noDirectives).WithValues(StripEnumValues(enumType.Values, stripDescriptions)),
                    stripDescriptions);

            case UnionTypeDefinitionNode union:
                return Describe(union.WithDirectives(_noDirectives), stripDescriptions);

            case ScalarTypeDefinitionNode scalar:
                return Describe(scalar.WithDirectives(_noDirectives), stripDescriptions);

            case SchemaDefinitionNode schema:
                return Describe(schema.WithDirectives(_noDirectives), stripDescriptions);

            default:
                return definition;
        }
    }

    private static IReadOnlyList<FieldDefinitionNode> StripFields(
        IReadOnlyList<FieldDefinitionNode> fields, bool stripDescriptions)
    {
        if (fields.Count == 0)
        {
            return fields;
        }

        var stripped = new List<FieldDefinitionNode>(fields.Count);
        foreach (var field in fields)
        {
            var node = field
                .WithDirectives(_noDirectives)
                .WithArguments(StripInputValues(field.Arguments, stripDescriptions));
            stripped.Add(stripDescriptions ? node.WithDescription(null) : node);
        }

        return stripped;
    }

    private static IReadOnlyList<InputValueDefinitionNode> StripInputValues(
        IReadOnlyList<InputValueDefinitionNode> values, bool stripDescriptions)
    {
        if (values.Count == 0)
        {
            return values;
        }

        var stripped = new List<InputValueDefinitionNode>(values.Count);
        foreach (var value in values)
        {
            var node = value.WithDirectives(_noDirectives);
            stripped.Add(stripDescriptions ? node.WithDescription(null) : node);
        }

        return stripped;
    }

    private static IReadOnlyList<EnumValueDefinitionNode> StripEnumValues(
        IReadOnlyList<EnumValueDefinitionNode> values, bool stripDescriptions)
    {
        if (values.Count == 0)
        {
            return values;
        }

        var stripped = new List<EnumValueDefinitionNode>(values.Count);
        foreach (var value in values)
        {
            var node = value.WithDirectives(_noDirectives);
            stripped.Add(stripDescriptions ? node.WithDescription(null) : node);
        }

        return stripped;
    }

    private static ObjectTypeDefinitionNode Describe(ObjectTypeDefinitionNode n, bool strip)
        => strip ? n.WithDescription(null) : n;

    private static InterfaceTypeDefinitionNode Describe(InterfaceTypeDefinitionNode n, bool strip)
        => strip ? n.WithDescription(null) : n;

    private static InputObjectTypeDefinitionNode Describe(InputObjectTypeDefinitionNode n, bool strip)
        => strip ? n.WithDescription(null) : n;

    private static EnumTypeDefinitionNode Describe(EnumTypeDefinitionNode n, bool strip)
        => strip ? n.WithDescription(null) : n;

    private static UnionTypeDefinitionNode Describe(UnionTypeDefinitionNode n, bool strip)
        => strip ? n.WithDescription(null) : n;

    private static ScalarTypeDefinitionNode Describe(ScalarTypeDefinitionNode n, bool strip)
        => strip ? n.WithDescription(null) : n;

    private static SchemaDefinitionNode Describe(SchemaDefinitionNode n, bool strip)
        => strip ? n.WithDescription(null) : n;
}
