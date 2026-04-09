namespace Traffic.Types;

public sealed record MrtStation(
    string Name,
    double Latitude,
    double Longitude,
    int ExitCount);
