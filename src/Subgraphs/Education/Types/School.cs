namespace Education.Types;

public sealed record School(
    string Name,
    string Address,
    string PostalCode,
    SchoolLevel Level,
    string Zone,
    IReadOnlyList<string> SpecialProgrammes);
