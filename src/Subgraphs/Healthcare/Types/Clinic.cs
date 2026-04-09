namespace Healthcare.Types;

public sealed record Clinic(
    string Name,
    double Latitude,
    double Longitude,
    string? Telephone,
    string LicenceType,
    IReadOnlyList<string> Programmes);
