namespace HotChocolate.SemanticSearch;

internal static class SchemaSliceDefaults
{
    public const int DefaultDimensions = 1536;
    public const int DefaultK = 40;
    public const int DefaultMaxRootFields = 8;
    public const int DefaultMaxQueryLength = 1024;
    public const float DefaultMinAbsoluteScore = 0.25f;
    public const float DefaultMinRelativeScore = 0.55f;
    public const int DefaultPerVariantBudget = 800;
    public const float DefaultParentCosBlend = 0.30f;
    public const int DefaultMaxExpandedTypes = 40;
    public const float DefaultRelevanceFloor = 0.75f;
    public const float DefaultMaxOverlap = 0.80f;
    public const int DefaultMergeMaxVariants = 10;
    public const int DefaultTypesTopK = 15;
}
