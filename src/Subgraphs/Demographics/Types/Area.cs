namespace Demographics.Types;

public sealed record Area(string Name)
{
    public Population? GetPopulation(Services.DemographicsDataStore store)
        => store.GetPopulation(Name);
}
