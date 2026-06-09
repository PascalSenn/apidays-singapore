using HotChocolate.Types;

namespace HotChocolate.SemanticSearch;

internal readonly record struct SchemaSliceChunkResult(
    List<SliceChunkDocument> Documents,
    Dictionary<string, string> CoordinateToParent,
    Dictionary<string, HashSet<string>> TypeToFields,
    Dictionary<string, List<SchemaCoordinate>> ReverseMap,
    Dictionary<string, EdgeMetadata> Edges,
    Dictionary<string, SemanticTypeKind> TypeKindByName,
    Dictionary<string, string?> TypeDescriptions,
    Dictionary<string, string?> FieldDescriptions);

internal readonly record struct SliceChunkDocument(
    string Kind,
    string Coordinate,
    string ParentTypeName,
    bool IsRootChild,
    string Text);

internal static class SchemaSliceChunker
{
    /// <param name="includeElements">
    /// Emit the sub-element axis (argument / input-field / enum-value chunks) used
    /// by cosine-aware render compaction. Skipped when compaction is disabled so
    /// the warmup does not pay to embed elements nothing will read.
    /// </param>
    public static SchemaSliceChunkResult Build(ISchemaDefinition schema, bool includeElements = true)
    {
        var documents = new List<SliceChunkDocument>();
        var coordinateToParent = new Dictionary<string, string>(StringComparer.Ordinal);
        var typeToFields = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var reverseMap = new Dictionary<string, List<SchemaCoordinate>>(StringComparer.Ordinal);
        var edges = new Dictionary<string, EdgeMetadata>(StringComparer.Ordinal);
        var typeKindByName = new Dictionary<string, SemanticTypeKind>(StringComparer.Ordinal);
        var typeDescriptions = new Dictionary<string, string?>(StringComparer.Ordinal);
        var fieldDescriptions = new Dictionary<string, string?>(StringComparer.Ordinal);
        var rootTypeNames = CollectRootTypeNames(schema);

        foreach (var type in schema.Types)
        {
            if (type.IsIntrospectionType)
            {
                continue;
            }

            typeKindByName[type.Name] = MapTypeKind(type);
            typeDescriptions[type.Name] = type.Description;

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
                        reverseMap,
                        edges,
                        fieldDescriptions,
                        includeElements);
                    break;

                case IInputObjectTypeDefinition inputType:
                    EmitInputObjectChunks(
                        inputType,
                        documents,
                        coordinateToParent,
                        typeToFields,
                        fieldDescriptions,
                        includeElements);
                    break;

                case IEnumTypeDefinition enumType when includeElements:
                    EmitEnumValueChunks(enumType, documents);
                    break;
            }
        }

        return new SchemaSliceChunkResult(
            documents,
            coordinateToParent,
            typeToFields,
            reverseMap,
            edges,
            typeKindByName,
            typeDescriptions,
            fieldDescriptions);
    }

    private static void EmitComplexTypeChunks(
        IComplexTypeDefinition complexType,
        HashSet<string> rootTypeNames,
        List<SliceChunkDocument> documents,
        Dictionary<string, string> coordinateToParent,
        Dictionary<string, HashSet<string>> typeToFields,
        Dictionary<string, List<SchemaCoordinate>> reverseMap,
        Dictionary<string, EdgeMetadata> edges,
        Dictionary<string, string?> fieldDescriptions,
        bool includeElements)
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
            var fieldText = SchemaChunkTextBuilder.BuildFieldText(field, rootTypeNames);
            documents.Add(new SliceChunkDocument(
                "Field",
                coordStr,
                parentName,
                isRootChild,
                fieldText));

            // Element axis: one embedding per argument (key arg:Parent.field(argName)).
            if (includeElements)
            {
                foreach (var arg in field.Arguments)
                {
                    documents.Add(new SliceChunkDocument(
                        "Element",
                        $"arg:{parentName}.{field.Name}({arg.Name})",
                        parentName,
                        isRootChild,
                        SchemaChunkTextBuilder.BuildArgumentElementText(parentName, field.Name, arg)));
                }
            }

            coordinateToParent[coordStr] = parentName;
            typeToFields[parentName].Add(coordStr);
            fieldDescriptions[coordStr] = fieldText;

            var namedReturn = field.Type.NamedType();
            if (!reverseMap.TryGetValue(namedReturn.Name, out var refs))
            {
                refs = [];
                reverseMap[namedReturn.Name] = refs;
            }
            refs.Add(field.Coordinate);

            var requiredArgs = 0;
            var totalArgs = 0;
            foreach (var arg in field.Arguments)
            {
                totalArgs++;
                if (arg.Type.IsNonNullType())
                {
                    requiredArgs++;
                }
            }

            edges[coordStr] = new EdgeMetadata(
                Parent: parentName,
                Field: field.Name,
                Coordinate: coordStr,
                ReturnType: namedReturn.Name,
                IsList: field.Type.IsListType(),
                IsNonNull: field.Type.IsNonNullType(),
                RequiredArgCount: requiredArgs,
                TotalArgCount: totalArgs);
        }
    }

    private static void EmitInputObjectChunks(
        IInputObjectTypeDefinition inputType,
        List<SliceChunkDocument> documents,
        Dictionary<string, string> coordinateToParent,
        Dictionary<string, HashSet<string>> typeToFields,
        Dictionary<string, string?> fieldDescriptions,
        bool includeElements)
    {
        var parentName = inputType.Name;

        if (!typeToFields.ContainsKey(parentName))
        {
            typeToFields[parentName] = new HashSet<string>(StringComparer.Ordinal);
        }

        foreach (var field in inputType.Fields)
        {
            var coordStr = field.Coordinate.ToString();
            var text = SchemaChunkTextBuilder.BuildInputFieldText(field);
            documents.Add(new SliceChunkDocument(
                "InputField",
                coordStr,
                parentName,
                false,
                text));

            coordinateToParent[coordStr] = parentName;
            typeToFields[parentName].Add(coordStr);
            fieldDescriptions[coordStr] = text;

            // Element axis: one embedding per input field (key in:InputType.field).
            if (includeElements)
            {
                documents.Add(new SliceChunkDocument(
                    "Element",
                    $"in:{coordStr}",
                    parentName,
                    false,
                    SchemaChunkTextBuilder.BuildInputFieldElementText(field)));
            }
        }
    }

    private static void EmitEnumValueChunks(
        IEnumTypeDefinition enumType,
        List<SliceChunkDocument> documents)
    {
        // Element axis: one embedding per enum value (key enum:EnumType.VALUE).
        foreach (var value in enumType.Values)
        {
            documents.Add(new SliceChunkDocument(
                "Element",
                $"enum:{enumType.Name}.{value.Name}",
                enumType.Name,
                false,
                SchemaChunkTextBuilder.BuildEnumValueElementText(
                    enumType.Name, value.Name, value.Description)));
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

    private static SemanticTypeKind MapTypeKind(ITypeDefinition type)
        => type switch
        {
            IObjectTypeDefinition => SemanticTypeKind.Object,
            IInterfaceTypeDefinition => SemanticTypeKind.Interface,
            IUnionTypeDefinition => SemanticTypeKind.Union,
            IEnumTypeDefinition => SemanticTypeKind.Enum,
            IInputObjectTypeDefinition => SemanticTypeKind.Input,
            _ => SemanticTypeKind.Scalar,
        };
}
