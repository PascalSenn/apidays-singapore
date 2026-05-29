namespace HotChocolate.SemanticSearch;

public sealed class SchemaSliceOptions
{
    public int K { get; set; } = SchemaSliceDefaults.DefaultK;
    public int MaxRootFields { get; set; } = SchemaSliceDefaults.DefaultMaxRootFields;
    public int MaxQueryLength { get; set; } = SchemaSliceDefaults.DefaultMaxQueryLength;
    public float MinAbsoluteScore { get; set; } = SchemaSliceDefaults.DefaultMinAbsoluteScore;
    public float MinRelativeScore { get; set; } = SchemaSliceDefaults.DefaultMinRelativeScore;
    public int Dimensions { get; set; } = SchemaSliceDefaults.DefaultDimensions;
    public int PerVariantBudget { get; set; } = SchemaSliceDefaults.DefaultPerVariantBudget;
    public int TypesTopK { get; set; } = SchemaSliceDefaults.DefaultTypesTopK;
    public float ParentCosBlend { get; set; } = SchemaSliceDefaults.DefaultParentCosBlend;
    public int MaxExpandedTypes { get; set; } = SchemaSliceDefaults.DefaultMaxExpandedTypes;
    public float RelevanceFloor { get; set; } = SchemaSliceDefaults.DefaultRelevanceFloor;
    public float MaxOverlap { get; set; } = SchemaSliceDefaults.DefaultMaxOverlap;
    public int MergeMaxVariants { get; set; } = SchemaSliceDefaults.DefaultMergeMaxVariants;
    public int BatchSize { get; set; } = 64;
    public int MaxConcurrency { get; set; } = 4;
    public TimeSpan WarmupTimeout { get; set; } = TimeSpan.FromSeconds(60);
    public bool FailExecutorOnWarmupError { get; set; }
}
