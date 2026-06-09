using System.Collections.Frozen;
using HotChocolate;
using HotChocolate.Language;
using HotChocolate.SemanticSearch;
using Microsoft.Extensions.AI;

namespace SemanticSearch.Tests;

/// <summary>
/// Builds a <see cref="SchemaSliceIndexSnapshot"/> directly from a parsed
/// <see cref="DocumentNode"/> for tests. Mirrors the indexing pipeline the
/// production provider runs against a live HotChocolate schema, but operates
/// on AST nodes so we can drive the strategy from raw SDL fixtures.
/// </summary>
internal static class SchemaSnapshotBuilder
{
    public static async Task<SchemaSliceIndexSnapshot> BuildAsync(
        string sdl,
        IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
        int batchSize = 32)
    {
        var doc = Utf8GraphQLParser.Parse(sdl);

        // Resolve root operation type names (handles non-default names like QueryRoot).
        var queryRoot = "Query";
        string? mutationRoot = null;
        string? subscriptionRoot = null;
        foreach (var def in doc.Definitions)
        {
            if (def is SchemaDefinitionNode schemaDef)
            {
                foreach (var op in schemaDef.OperationTypes)
                {
                    switch (op.Operation)
                    {
                        case OperationType.Query:
                            queryRoot = op.Type.Name.Value;
                            break;
                        case OperationType.Mutation:
                            mutationRoot = op.Type.Name.Value;
                            break;
                        case OperationType.Subscription:
                            subscriptionRoot = op.Type.Name.Value;
                            break;
                    }
                }
            }
        }
        // If no explicit schema block, fall back to default names if they exist.
        if (mutationRoot is null && HasType(doc, "Mutation"))
        {
            mutationRoot = "Mutation";
        }
        if (subscriptionRoot is null && HasType(doc, "Subscription"))
        {
            subscriptionRoot = "Subscription";
        }

        var edges = new Dictionary<string, EdgeMetadata>(StringComparer.Ordinal);
        var typeKindByName = new Dictionary<string, SemanticTypeKind>(StringComparer.Ordinal);
        var typeDescriptions = new Dictionary<string, string?>(StringComparer.Ordinal);
        var fieldDescriptions = new Dictionary<string, string?>(StringComparer.Ordinal);
        var coordinateToParent = new Dictionary<string, string>(StringComparer.Ordinal);
        var typeToFields = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var reverseMap = new Dictionary<string, List<SchemaCoordinate>>(StringComparer.Ordinal);

        foreach (var def in doc.Definitions)
        {
            switch (def)
            {
                case ObjectTypeDefinitionNode obj:
                    typeKindByName[obj.Name.Value] = SemanticTypeKind.Object;
                    typeDescriptions[obj.Name.Value] = obj.Description?.Value;
                    EmitFields(obj.Name.Value, obj.Fields, edges, fieldDescriptions,
                        coordinateToParent, typeToFields, reverseMap);
                    break;
                case InterfaceTypeDefinitionNode iface:
                    typeKindByName[iface.Name.Value] = SemanticTypeKind.Interface;
                    typeDescriptions[iface.Name.Value] = iface.Description?.Value;
                    EmitFields(iface.Name.Value, iface.Fields, edges, fieldDescriptions,
                        coordinateToParent, typeToFields, reverseMap);
                    break;
                case UnionTypeDefinitionNode union:
                    typeKindByName[union.Name.Value] = SemanticTypeKind.Union;
                    typeDescriptions[union.Name.Value] = union.Description?.Value;
                    break;
                case EnumTypeDefinitionNode enumDef:
                    typeKindByName[enumDef.Name.Value] = SemanticTypeKind.Enum;
                    typeDescriptions[enumDef.Name.Value] = enumDef.Description?.Value;
                    break;
                case ScalarTypeDefinitionNode scalar:
                    typeKindByName[scalar.Name.Value] = SemanticTypeKind.Scalar;
                    typeDescriptions[scalar.Name.Value] = scalar.Description?.Value;
                    break;
                case InputObjectTypeDefinitionNode input:
                    typeKindByName[input.Name.Value] = SemanticTypeKind.Input;
                    typeDescriptions[input.Name.Value] = input.Description?.Value;
                    foreach (var field in input.Fields)
                    {
                        var coord = $"{input.Name.Value}.{field.Name.Value}";
                        coordinateToParent[coord] = input.Name.Value;
                        if (!typeToFields.TryGetValue(input.Name.Value, out var set))
                        {
                            set = new HashSet<string>(StringComparer.Ordinal);
                            typeToFields[input.Name.Value] = set;
                        }
                        set.Add(coord);
                        var text = $"{coord}: {field.Type}\n{field.Description?.Value ?? string.Empty}";
                        fieldDescriptions[coord] = text;
                    }
                    break;
            }
        }

        // Built-in scalars must be present so type kinds resolve.
        foreach (var builtin in new[] { "String", "Int", "Float", "Boolean", "ID" })
        {
            typeKindByName.TryAdd(builtin, SemanticTypeKind.Scalar);
        }

        // Compute embeddings for each field/input field text.
        var coordinateEmbeddings = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        var entries = fieldDescriptions.ToList();
        for (var i = 0; i < entries.Count; i += batchSize)
        {
            var batch = entries.Skip(i).Take(batchSize).ToList();
            var texts = batch.Select(e => e.Value ?? string.Empty).ToList();
            var generated = await embeddingGenerator.GenerateAsync(texts).ConfigureAwait(false);
            for (var j = 0; j < batch.Count; j++)
            {
                coordinateEmbeddings[batch[j].Key] = generated[j].Vector;
            }
        }

        // Approximate each type's embedding as the mean of its field vectors so
        // the type-cosine RRF channel, the parent-cos blend, and the relevance-
        // gated merge are actually exercised (production embeds Type chunks
        // directly; the mean is a no-extra-call stand-in for tests).
        var typeEmbeddings = new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal);
        foreach (var (typeName, coords) in typeToFields)
        {
            float[]? sum = null;
            var count = 0;
            foreach (var coord in coords)
            {
                if (!coordinateEmbeddings.TryGetValue(coord, out var vec))
                {
                    continue;
                }
                var span = vec.Span;
                sum ??= new float[span.Length];
                if (sum.Length != span.Length)
                {
                    continue;
                }
                for (var k = 0; k < span.Length; k++)
                {
                    sum[k] += span[k];
                }
                count++;
            }
            if (sum is not null && count > 0)
            {
                for (var k = 0; k < sum.Length; k++)
                {
                    sum[k] /= count;
                }
                typeEmbeddings[typeName] = sum;
            }
        }

        var rootTypeNames = new HashSet<string>(StringComparer.Ordinal) { queryRoot };
        if (mutationRoot is not null)
        {
            rootTypeNames.Add(mutationRoot);
        }
        if (subscriptionRoot is not null)
        {
            rootTypeNames.Add(subscriptionRoot);
        }
        var rootPreference = new List<string> { queryRoot };
        if (subscriptionRoot is not null)
        {
            rootPreference.Add(subscriptionRoot);
        }
        if (mutationRoot is not null)
        {
            rootPreference.Add(mutationRoot);
        }

        var lazyDoc = new Lazy<DocumentNode>(() => doc);

        // Frozen views; pass empty TypeAnchors / CoordinateAnchors because they
        // are only used by the legacy slicer path (and the new strategy doesn't
        // need them).
        var coordToParentFrozen = coordinateToParent.ToFrozenDictionary(StringComparer.Ordinal);
        var typeToFieldsFrozen = typeToFields.ToFrozenDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.ToFrozenSet(StringComparer.Ordinal),
            StringComparer.Ordinal);
        var reverseMapFrozen = reverseMap.ToFrozenDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.ToArray(),
            StringComparer.Ordinal);

        var emptyAnchors = new Dictionary<string, FrozenSet<string>>(StringComparer.Ordinal)
            .ToFrozenDictionary(StringComparer.Ordinal);

        return new SchemaSliceIndexSnapshot(
            fingerprint: "test-" + Guid.NewGuid().ToString("N"),
            collection: null!,
            parsedDocument: lazyDoc,
            rootTypeNames: rootTypeNames.ToFrozenSet(StringComparer.Ordinal),
            rootTypePreference: rootPreference,
            queryRoot: queryRoot,
            mutationRoot: mutationRoot,
            subscriptionRoot: subscriptionRoot,
            coordinateToParent: coordToParentFrozen,
            typeToFields: typeToFieldsFrozen,
            typeAnchors: emptyAnchors,
            coordinateAnchors: emptyAnchors,
            reverseMap: reverseMapFrozen,
            edges: edges,
            typeKindByName: typeKindByName,
            typeDescriptions: typeDescriptions,
            fieldDescriptions: fieldDescriptions,
            coordinateEmbeddings: coordinateEmbeddings,
            typeEmbeddings: typeEmbeddings,
            elementEmbeddings: new Dictionary<string, ReadOnlyMemory<float>>(StringComparer.Ordinal),
            frozenOptions: new SchemaSliceOptions());
    }

    private static bool HasType(DocumentNode doc, string name)
    {
        foreach (var def in doc.Definitions)
        {
            if (def is INamedSyntaxNode named && named.Name.Value == name)
            {
                return true;
            }
        }
        return false;
    }

    private static void EmitFields(
        string parentName,
        IReadOnlyList<FieldDefinitionNode> fields,
        Dictionary<string, EdgeMetadata> edges,
        Dictionary<string, string?> fieldDescriptions,
        Dictionary<string, string> coordinateToParent,
        Dictionary<string, HashSet<string>> typeToFields,
        Dictionary<string, List<SchemaCoordinate>> reverseMap)
    {
        if (!typeToFields.TryGetValue(parentName, out var fieldSet))
        {
            fieldSet = new HashSet<string>(StringComparer.Ordinal);
            typeToFields[parentName] = fieldSet;
        }
        foreach (var field in fields)
        {
            var coord = $"{parentName}.{field.Name.Value}";
            fieldSet.Add(coord);
            coordinateToParent[coord] = parentName;

            var returnTypeName = ExtractNamedType(field.Type);
            var isList = ContainsList(field.Type);
            var isNonNull = field.Type is NonNullTypeNode;
            var totalArgs = field.Arguments.Count;
            var requiredArgs = field.Arguments.Count(a => a.Type is NonNullTypeNode);

            edges[coord] = new EdgeMetadata(
                Parent: parentName,
                Field: field.Name.Value,
                Coordinate: coord,
                ReturnType: returnTypeName,
                IsList: isList,
                IsNonNull: isNonNull,
                RequiredArgCount: requiredArgs,
                TotalArgCount: totalArgs);

            // Text for BM25/trigram/embeddings.
            var desc = field.Description?.Value;
            var argList = string.Join(", ", field.Arguments.Select(a => $"{a.Name.Value}: {a.Type}"));
            var sig = argList.Length > 0
                ? $"{coord}({argList}): {field.Type}"
                : $"{coord}: {field.Type}";
            var text = desc is not null ? $"{sig}\n{desc}" : sig;
            fieldDescriptions[coord] = text;

            if (!reverseMap.TryGetValue(returnTypeName, out var refs))
            {
                refs = [];
                reverseMap[returnTypeName] = refs;
            }
            refs.Add(SchemaCoordinate.Parse(coord));
        }
    }

    private static string ExtractNamedType(ITypeNode type)
        => type switch
        {
            NamedTypeNode n => n.Name.Value,
            NonNullTypeNode nn => ExtractNamedType(nn.Type),
            ListTypeNode l => ExtractNamedType(l.Type),
            _ => string.Empty,
        };

    private static bool ContainsList(ITypeNode type)
        => type switch
        {
            ListTypeNode => true,
            NonNullTypeNode nn => ContainsList(nn.Type),
            _ => false,
        };
}
