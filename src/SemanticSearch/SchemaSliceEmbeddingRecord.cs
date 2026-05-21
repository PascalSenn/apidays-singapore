using Microsoft.Extensions.VectorData;

namespace HotChocolate.SemanticSearch;

internal sealed class SchemaSliceEmbeddingRecord
{
    [VectorStoreKey]
    public required string Id { get; init; }

    [VectorStoreData(IsIndexed = true)]
    public required string Fingerprint { get; init; }

    [VectorStoreData(IsIndexed = true)]
    public required string Kind { get; init; }

    [VectorStoreData(IsIndexed = true)]
    public required string ParentTypeName { get; init; }

    [VectorStoreData(IsIndexed = true)]
    public required bool IsRootChild { get; init; }

    [VectorStoreData]
    public required string Coordinate { get; init; }

    [VectorStoreData]
    public required string Text { get; init; }

    [VectorStoreData]
    public required string TextHash { get; init; }

    [VectorStoreVector(SchemaSliceDefaults.DefaultDimensions)]
    public required ReadOnlyMemory<float> Embedding { get; init; }
}
