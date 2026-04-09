namespace Parking.Types;

public sealed record CarparkSummary(int TotalCarparks, int TotalLots, int TotalAvailable)
{
    public float OccupancyPercent => TotalLots > 0
        ? (float)(TotalLots - TotalAvailable) / TotalLots * 100
        : 0;
}
