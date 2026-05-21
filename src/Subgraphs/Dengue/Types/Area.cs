namespace Dengue.Types;

/// <summary>
/// A named Singapore planning area or locality (for example
/// <c>"Tampines"</c>). The Dengue subgraph extends this federated entity with
/// dengue-specific fields derived from the NEA dengue clusters dataset.
/// </summary>
/// <param name="Name">
/// The canonical area name used to match this <see cref="Area"/> against
/// dengue clusters. Must be one of the names produced by
/// <see cref="Services.GeoUtils.FindNearestArea"/>.
/// </param>
public sealed record Area(string Name)
{
    /// <summary>
    /// Returns every active NEA dengue cluster whose centroid falls inside
    /// this area.
    /// </summary>
    /// <param name="store">
    /// The shared <see cref="Services.DengueDataStore"/> that owns the
    /// area-to-clusters index. Resolved by the DI container.
    /// </param>
    /// <returns>
    /// The clusters associated with <see cref="Name"/>, or an empty list if no
    /// clusters are currently active in the area. Each item exposes the
    /// upstream <c>CASE_SIZE</c>, <c>HOMES</c>, <c>PUBLIC_PLACES</c> and
    /// <c>CONSTRUCTION_SITES</c> fields.
    /// </returns>
    public IReadOnlyList<DengueCluster> GetActiveDengueClusters(Services.DengueDataStore store)
        => store.GetClustersForArea(Name);

    /// <summary>
    /// Computes a coarse <see cref="DengueRiskLevel"/> for this area based on
    /// the largest active cluster it contains.
    /// </summary>
    /// <param name="store">
    /// The shared <see cref="Services.DengueDataStore"/>. Resolved by the DI
    /// container.
    /// </param>
    /// <returns>
    /// <see cref="DengueRiskLevel.NONE"/> when no active clusters are
    /// associated with the area;
    /// <see cref="DengueRiskLevel.LOW"/> when the largest cluster reports
    /// fewer than ten cases;
    /// <see cref="DengueRiskLevel.MODERATE"/> when the largest cluster
    /// reports between ten and forty-nine cases;
    /// <see cref="DengueRiskLevel.HIGH"/> when the largest cluster reports
    /// fifty or more cases.
    /// </returns>
    /// <remarks>
    /// The thresholds are a heuristic computed entirely within this subgraph
    /// from the dataset's <c>CASE_SIZE</c> values and are not an official NEA
    /// risk classification.
    /// </remarks>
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
