using HotChocolate.Types;

namespace HotChocolate.SemanticSearch;

internal static class SchemaIndexer
{
    public static SchemaIndexResult Index(ISchemaDefinition schema)
    {
        var documents = new List<IndexDocument>();
        var reverseMap = new Dictionary<string, List<SchemaCoordinate>>(StringComparer.Ordinal);

        foreach (var type in schema.Types)
        {
            if (type.IsIntrospectionType)
            {
                continue;
            }

            documents.Add(
                new IndexDocument(type.Coordinate, BuildText(type.Coordinate, type.Description))
            );

            switch (type)
            {
                case IComplexTypeDefinition complexType:
                    IndexComplexTypeFields(complexType, documents, reverseMap);
                    break;

                case IEnumTypeDefinition enumType:
                    IndexEnumValues(enumType, documents);
                    break;

                case IInputObjectTypeDefinition inputObjectType:
                    IndexInputObjectFields(inputObjectType, documents);
                    break;
            }
        }

        return new SchemaIndexResult(documents, reverseMap);
    }

    private static void IndexComplexTypeFields(
        IComplexTypeDefinition complexType,
        List<IndexDocument> documents,
        Dictionary<string, List<SchemaCoordinate>> reverseMap
    )
    {
        foreach (var field in complexType.Fields)
        {
            if (field.IsIntrospectionField)
            {
                continue;
            }

            documents.Add(
                new IndexDocument(field.Coordinate, BuildText(field.Coordinate, field.Description))
            );

            var returnType = field.Type.NamedType();

            if (!reverseMap.TryGetValue(returnType.Name, out var references))
            {
                references = [];
                reverseMap[returnType.Name] = references;
            }

            references.Add(field.Coordinate);
        }
    }

    private static void IndexEnumValues(IEnumTypeDefinition enumType, List<IndexDocument> documents)
    {
        foreach (var value in enumType.Values)
        {
            documents.Add(
                new IndexDocument(value.Coordinate, BuildText(value.Coordinate, value.Description))
            );
        }
    }

    private static void IndexInputObjectFields(
        IInputObjectTypeDefinition inputObjectType,
        List<IndexDocument> documents
    )
    {
        foreach (var field in inputObjectType.Fields)
        {
            documents.Add(
                new IndexDocument(field.Coordinate, BuildText(field.Coordinate, field.Description))
            );
        }
    }

    private static string BuildText(SchemaCoordinate coordinate, string? description)
    {
        if (string.IsNullOrEmpty(description))
        {
            return coordinate.ToString();
        }

        return string.Concat(coordinate.ToString(), " ", description);
    }
}

internal readonly record struct SchemaIndexResult(
    List<IndexDocument> Documents,
    Dictionary<string, List<SchemaCoordinate>> ReverseMap
);

internal readonly record struct IndexDocument(SchemaCoordinate Coordinate, string Text);
