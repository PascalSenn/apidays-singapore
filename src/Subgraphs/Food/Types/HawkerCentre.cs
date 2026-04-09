namespace Food.Types;

public sealed record HawkerCentre(
    string Name,
    double Latitude,
    double Longitude,
    string Status,
    int CookedFoodStalls,
    string? PhotoUrl);
