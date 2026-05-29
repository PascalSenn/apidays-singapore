namespace HotChocolate.SemanticSearch;

/// <summary>
/// Metadata for one field edge in the schema (parent → field → return type).
/// </summary>
internal sealed record EdgeMetadata(
    string Parent,
    string Field,
    string Coordinate,
    string ReturnType,
    bool IsList,
    bool IsNonNull,
    int RequiredArgCount,
    int TotalArgCount);

/// <summary>
/// Kinds of schema members that <see cref="EdgeMetadata"/> can refer to as a
/// return type (used by the field cost model).
/// </summary>
internal enum SemanticTypeKind
{
    Scalar,
    Enum,
    Object,
    Interface,
    Union,
    Input,
}
