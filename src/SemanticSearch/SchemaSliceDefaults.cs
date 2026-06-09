namespace HotChocolate.SemanticSearch;

internal static class SchemaSliceDefaults
{
    public const int DefaultDimensions = 1536;
    public const int DefaultMaxQueryLength = 1024;

    // ---- per-type-variant SUM-LEGACY (ptv-merge-blend30-sum-legacy) ----
    public const int DefaultTypesTopK = 15;
    public const float DefaultKneedleSensitivity = 0.05f;
    public const int DefaultPerVariantBudget = 800;
    public const float DefaultParentCosBlend = 0.30f;
    public const int DefaultMaxExpandedTypes = 40;
    public const float DefaultRelevanceFloor = 0.75f;
    public const int DefaultMergeMaxVariants = 10;

    // ---- paths-to-root closure ----
    public const int DefaultMaxPathsPerType = 5;
    public const int DefaultMaxDepth = 6;

    // ---- cosine-aware render compaction ----
    // Cosine floor below which an optional argument / input field / enum value is
    // dropped from the rendered slice. Recall-neutral (coords never move).
    public const float DefaultSliceFloor = 0.30f;
}
