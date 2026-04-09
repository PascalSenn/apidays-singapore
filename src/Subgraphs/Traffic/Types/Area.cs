namespace Traffic.Types;

public sealed record Area(string Name)
{
    public IReadOnlyList<TrafficCamera> GetTrafficCameras(Services.TrafficApiClient client)
        => client.GetCamerasForArea(Name);

    public int GetAvailableTaxis(Services.TaxiApiClient client)
        => client.GetTaxiCountForArea(Name);

    public IReadOnlyList<MrtStation> GetMrtStations(Services.TrafficApiClient client)
        => client.GetStationsForArea(Name);
}
