namespace Demographics.Types;

[QueryType]
public static partial class DemographicsQueries
{
    public static int GetTotalPopulation(Services.DemographicsDataStore store)
        => store.GetTotalPopulation();
}
