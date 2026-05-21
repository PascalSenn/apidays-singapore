using HotChocolate.Types;

namespace HotChocolate.SemanticSearch;

internal readonly record struct SchemaSliceChunkResult(
    List<SliceChunkDocument> Documents,
    Dictionary<string, string> CoordinateToParent,
    Dictionary<string, HashSet<string>> TypeToFields,
    Dictionary<string, List<SchemaCoordinate>> ReverseMap);

internal readonly record struct SliceChunkDocument(
    string Kind,
    string Coordinate,
    string ParentTypeName,
    bool IsRootChild,
    string Text);

internal static class SchemaSliceChunker
{
    public static SchemaSliceChunkResult Build(ISchemaDefinition schema)
    {
        var documents = new List<SliceChunkDocument>();
        var coordinateToParent = new Dictionary<string, string>(StringComparer.Ordinal);
        var typeToFields = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var reverseMap = new Dictionary<string, List<SchemaCoordinate>>(StringComparer.Ordinal);
        var rootTypeNames = CollectRootTypeNames(schema);

        foreach (var type in schema.Types)
        {
            if (type.IsIntrospectionType)
            {
                continue;
            }

            var typeCoord = type.Coordinate.ToString();
            documents.Add(new SliceChunkDocument(
                "Type",
                typeCoord,
                type.Name,
                false,
                SchemaChunkTextBuilder.BuildTypeText(type)));

            switch (type)
            {
                case IComplexTypeDefinition complexType:
                    EmitComplexTypeChunks(
                        complexType,
                        rootTypeNames,
                        documents,
                        coordinateToParent,
                        typeToFields,
                        reverseMap);
                    break;

                case IInputObjectTypeDefinition inputType:
                    EmitInputObjectChunks(
                        inputType,
                        documents,
                        coordinateToParent,
                        typeToFields);
                    break;

                case IEnumTypeDefinition enumType:
                    EmitEnumValueChunks(enumType, documents);
                    break;
            }
        }

        return new SchemaSliceChunkResult(documents, coordinateToParent, typeToFields, reverseMap);
    }

    private static void EmitComplexTypeChunks(
        IComplexTypeDefinition complexType,
        HashSet<string> rootTypeNames,
        List<SliceChunkDocument> documents,
        Dictionary<string, string> coordinateToParent,
        Dictionary<string, HashSet<string>> typeToFields,
        Dictionary<string, List<SchemaCoordinate>> reverseMap)
    {
        var parentName = complexType.Name;
        var isRootChild = rootTypeNames.Contains(parentName);

        if (!typeToFields.ContainsKey(parentName))
        {
            typeToFields[parentName] = new HashSet<string>(StringComparer.Ordinal);
        }

        foreach (var field in complexType.Fields)
        {
            if (field.IsIntrospectionField)
            {
                continue;
            }

            var coordStr = field.Coordinate.ToString();
            documents.Add(new SliceChunkDocument(
                "Field",
                coordStr,
                parentName,
                isRootChild,
                SchemaChunkTextBuilder.BuildFieldText(field, rootTypeNames)));

            coordinateToParent[coordStr] = parentName;
            typeToFields[parentName].Add(coordStr);

            var namedReturn = field.Type.NamedType();
            if (!reverseMap.TryGetValue(namedReturn.Name, out var refs))
            {
                refs = [];
                reverseMap[namedReturn.Name] = refs;
            }
            refs.Add(field.Coordinate);
        }
    }

    private static void EmitInputObjectChunks(
        IInputObjectTypeDefinition inputType,
        List<SliceChunkDocument> documents,
        Dictionary<string, string> coordinateToParent,
        Dictionary<string, HashSet<string>> typeToFields)
    {
        var parentName = inputType.Name;

        if (!typeToFields.ContainsKey(parentName))
        {
            typeToFields[parentName] = new HashSet<string>(StringComparer.Ordinal);
        }

        foreach (var field in inputType.Fields)
        {
            var coordStr = field.Coordinate.ToString();
            documents.Add(new SliceChunkDocument(
                "InputField",
                coordStr,
                parentName,
                false,
                SchemaChunkTextBuilder.BuildInputFieldText(field)));

            coordinateToParent[coordStr] = parentName;
            typeToFields[parentName].Add(coordStr);
        }
    }

    private static void EmitEnumValueChunks(
        IEnumTypeDefinition enumType,
        List<SliceChunkDocument> documents)
    {
        foreach (var value in enumType.Values)
        {
            if (string.IsNullOrWhiteSpace(value.Description))
            {
                continue;
            }

            var coord = $"{enumType.Name}.{value.Name}";
            var text = $"{value.Name} — {value.Description}";
            documents.Add(new SliceChunkDocument(
                "EnumValue",
                coord,
                enumType.Name,
                false,
                text));
        }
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

    public static string BuildChunkId(SliceChunkDocument doc)
        => $"{doc.Kind[0]}|{doc.Coordinate}";
}
