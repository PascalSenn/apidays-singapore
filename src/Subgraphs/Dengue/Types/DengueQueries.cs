namespace Dengue.Types;

/// <summary>
/// Top-level GraphQL query fields exposed by the Dengue subgraph.
/// </summary>
/// <remarks>
/// The Dengue subgraph surfaces the NEA dengue clusters GeoJSON dataset
/// published on <see href="https://data.gov.sg"/>. Cluster data is loaded
/// once and served from an in-memory index built by
/// <see cref="Services.DengueDataStore"/>.
/// </remarks>
[QueryType]
public static partial class DengueQueries
{
    /// <summary>
    /// Returns every currently active dengue cluster reported by the NEA,
    /// regardless of locality or area.
    /// </summary>
    /// <param name="store">
    /// The shared <see cref="Services.DengueDataStore"/> that loads and caches
    /// the NEA dengue clusters dataset. Resolved by the DI container.
    /// </param>
    /// <returns>
    /// A snapshot list of <see cref="DengueCluster"/> records, one per active
    /// NEA cluster. Empty if the upstream dataset could not be loaded.
    /// </returns>
    /// <example>
    /// <code language="graphql">
    /// query {
    ///   allDengueClusters {
    ///     locality
    ///     caseCount
    ///   }
    /// }
    /// </code>
    /// </example>
    public static IReadOnlyList<DengueCluster> GetAllDengueClusters(Services.DengueDataStore store)
        => store.GetAllClusters();
}
