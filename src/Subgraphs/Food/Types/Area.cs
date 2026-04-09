namespace Food.Types;

public sealed record Area(string Name)
{
    public IReadOnlyList<HawkerCentre> GetHawkerCentres(Services.FoodDataStore store)
        => store.GetHawkerCentresForArea(Name);
}
