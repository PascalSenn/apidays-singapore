namespace HotChocolate.SemanticSearch;

internal sealed record SliceResult(
    string Sdl,
    string Mode,
    IReadOnlyList<string> Roots,
    int HitCount,
    SliceDiagnostics? Diagnostics = null);
