namespace Dengue.Types;

[QueryType]
public static partial class DengueQueries
{
    public static IReadOnlyList<DengueCluster> GetAllDengueClusters(Services.DengueDataStore store)
        => store.GetAllClusters();
}
