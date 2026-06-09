namespace HotChocolate.SemanticSearch;

public sealed class SchemaSliceOptions
{
    public int MaxQueryLength { get; set; } = SchemaSliceDefaults.DefaultMaxQueryLength;
    public int Dimensions { get; set; } = SchemaSliceDefaults.DefaultDimensions;

    // ---- per-type-variant SUM-LEGACY ----
    public int TypesTopK { get; set; } = SchemaSliceDefaults.DefaultTypesTopK;
    public float KneedleSensitivity { get; set; } = SchemaSliceDefaults.DefaultKneedleSensitivity;
    public int PerVariantBudget { get; set; } = SchemaSliceDefaults.DefaultPerVariantBudget;
    public float ParentCosBlend { get; set; } = SchemaSliceDefaults.DefaultParentCosBlend;
    public int MaxExpandedTypes { get; set; } = SchemaSliceDefaults.DefaultMaxExpandedTypes;
    public float RelevanceFloor { get; set; } = SchemaSliceDefaults.DefaultRelevanceFloor;
    public int MergeMaxVariants { get; set; } = SchemaSliceDefaults.DefaultMergeMaxVariants;

    // ---- Paths-to-root closure ----
    public int MaxPathsPerType { get; set; } = SchemaSliceDefaults.DefaultMaxPathsPerType;
    public int MaxDepth { get; set; } = SchemaSliceDefaults.DefaultMaxDepth;

    // ---- Cosine-aware render compaction ----
    /// <summary>
    /// Drop query-irrelevant optional arguments / input fields / enum values from
    /// the rendered slice (recall-neutral). Halves token cost on typical schemas.
    /// </summary>
    public bool CompactionEnabled { get; set; } = true;
    public float ArgFloor { get; set; } = SchemaSliceDefaults.DefaultSliceFloor;
    public float InputFloor { get; set; } = SchemaSliceDefaults.DefaultSliceFloor;
    public float EnumFloor { get; set; } = SchemaSliceDefaults.DefaultSliceFloor;

    // ---- Warmup / indexing ----
    public int BatchSize { get; set; } = 64;
    public int MaxConcurrency { get; set; } = 4;
    public TimeSpan WarmupTimeout { get; set; } = TimeSpan.FromSeconds(60);
    public bool FailExecutorOnWarmupError { get; set; }
}
