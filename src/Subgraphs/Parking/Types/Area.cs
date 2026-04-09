namespace Parking.Types;

public sealed record Area(string Name)
{
    public IReadOnlyList<Carpark> GetCarparks(Services.ParkingService client)
        => client.GetCarparksForArea(Name);

    public CarparkSummary GetCarparkSummary(Services.ParkingService client)
        => client.GetCarparkSummary(Name);
}
