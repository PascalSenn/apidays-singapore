namespace Food.Types;

[QueryType]
public static partial class FoodQueries
{
    public static IReadOnlyList<HawkerCentre> GetAllHawkerCentres(Services.FoodDataStore store)
        => store.GetAllHawkerCentres();
}
