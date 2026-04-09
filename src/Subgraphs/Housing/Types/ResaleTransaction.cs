namespace Housing.Types;

public sealed record ResaleTransaction(
    string Month,
    string FlatType,
    string Block,
    string StreetName,
    string StoreyRange,
    float FloorAreaSqm,
    float ResalePrice,
    string RemainingLease);
