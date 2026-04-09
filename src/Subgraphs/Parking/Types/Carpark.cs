namespace Parking.Types;

public sealed record Carpark(
    string CarparkNumber,
    string Address,
    double Latitude,
    double Longitude,
    int TotalLots,
    int AvailableLots,
    string LotType,
    string CarparkType);
