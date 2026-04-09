namespace Dengue.Types;

public sealed record Area(string Name)
{
    public IReadOnlyList<DengueCluster> GetActiveDengueClusters(Services.DengueDataStore store)
        => store.GetClustersForArea(Name);

    public DengueRiskLevel GetDengueRiskLevel(Services.DengueDataStore store)
    {
        var clusters = store.GetClustersForArea(Name);
        if (clusters.Count == 0)
        {
            return DengueRiskLevel.NONE;
        }

        var maxCases = clusters.Max(c => c.CaseCount);
        return maxCases switch
        {
            < 10 => DengueRiskLevel.LOW,
            < 50 => DengueRiskLevel.MODERATE,
            _ => DengueRiskLevel.HIGH
        };
    }
}
