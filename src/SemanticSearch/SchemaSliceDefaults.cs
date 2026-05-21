namespace HotChocolate.SemanticSearch;

internal static class SchemaSliceDefaults
{
    public const int DefaultDimensions = 1536;
    public const int DefaultK = 40;
    public const int DefaultMaxRootFields = 8;
    public const int DefaultMaxQueryLength = 1024;
    public const float DefaultMinAbsoluteScore = 0.25f;
    public const float DefaultMinRelativeScore = 0.55f;
}
