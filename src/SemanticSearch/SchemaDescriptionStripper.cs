using HotChocolate.Language;

namespace HotChocolate.SemanticSearch;

/// <summary>
/// Removes GraphQL descriptions from a schema document. Semantic search returns
/// trimmed SDL by default so callers (typically LLMs) are not charged tokens for
/// prose they did not ask for; descriptions can be opted back in per request.
/// </summary>
internal static class SchemaDescriptionStripper
{
    /// <summary>
    /// Renders <paramref name="schema"/> as SDL, dropping every description unless
    /// <paramref name="includeDescriptions"/> is <c>true</c>.
    /// </summary>
    public static string ToSdl(ISchemaDefinition schema, bool includeDescriptions)
    {
        var sdl = schema.ToString();
        if (includeDescriptions)
        {
            return sdl;
        }

        return Strip(Utf8GraphQLParser.Parse(sdl)).ToString(true);
    }

    /// <summary>
    /// Returns a copy of <paramref name="document"/> with all type-system
    /// descriptions removed (types, fields, arguments, input fields, enum values).
    /// </summary>
    public static DocumentNode Strip(DocumentNode document)
    {
        var definitions = new List<IDefinitionNode>(document.Definitions.Count);
        foreach (var definition in document.Definitions)
        {
            definitions.Add(StripDefinition(definition));
        }

        return document.WithDefinitions(definitions);
    }

    private static IDefinitionNode StripDefinition(IDefinitionNode definition)
    {
        switch (definition)
        {
            case ObjectTypeDefinitionNode obj:
                return obj.WithDescription(null).WithFields(StripFields(obj.Fields));

            case InterfaceTypeDefinitionNode iface:
                return iface.WithDescription(null).WithFields(StripFields(iface.Fields));

            case InputObjectTypeDefinitionNode input:
                return input.WithDescription(null).WithFields(StripInputValues(input.Fields));

            case EnumTypeDefinitionNode enumType:
                return enumType.WithDescription(null).WithValues(StripEnumValues(enumType.Values));

            case UnionTypeDefinitionNode union:
                return union.WithDescription(null);

            case ScalarTypeDefinitionNode scalar:
                return scalar.WithDescription(null);

            case DirectiveDefinitionNode directive:
                return directive.WithDescription(null).WithArguments(StripInputValues(directive.Arguments));

            case SchemaDefinitionNode schema:
                return schema.WithDescription(null);

            default:
                return definition;
        }
    }

    private static IReadOnlyList<FieldDefinitionNode> StripFields(
        IReadOnlyList<FieldDefinitionNode> fields)
    {
        if (fields.Count == 0)
        {
            return fields;
        }

        var stripped = new List<FieldDefinitionNode>(fields.Count);
        foreach (var field in fields)
        {
            stripped.Add(field.WithDescription(null).WithArguments(StripInputValues(field.Arguments)));
        }

        return stripped;
    }

    private static IReadOnlyList<InputValueDefinitionNode> StripInputValues(
        IReadOnlyList<InputValueDefinitionNode> values)
    {
        if (values.Count == 0)
        {
            return values;
        }

        var stripped = new List<InputValueDefinitionNode>(values.Count);
        foreach (var value in values)
        {
            stripped.Add(value.WithDescription(null));
        }

        return stripped;
    }

    private static IReadOnlyList<EnumValueDefinitionNode> StripEnumValues(
        IReadOnlyList<EnumValueDefinitionNode> values)
    {
        if (values.Count == 0)
        {
            return values;
        }

        var stripped = new List<EnumValueDefinitionNode>(values.Count);
        foreach (var value in values)
        {
            stripped.Add(value.WithDescription(null));
        }

        return stripped;
    }
}
