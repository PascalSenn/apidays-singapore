namespace Traffic.Types;

[QueryType]
public static partial class TrafficQueries
{
    public static IReadOnlyList<TrafficCamera> GetTrafficCameras(Services.TrafficApiClient client)
        => client.GetAllCameras();

    public static int GetTotalAvailableTaxis(Services.TaxiApiClient client)
        => client.GetTotalTaxiCount();
}
