namespace Dengue.Types;

/// <summary>
/// Represents a single active dengue cluster reported by the National
/// Environment Agency (NEA) of Singapore.
/// </summary>
/// <remarks>
/// Backed by the NEA dengue clusters GeoJSON dataset published on
/// <see href="https://data.gov.sg"/>. Each cluster corresponds to one
/// <c>Feature</c> in the source GeoJSON, with the polygon geometry summarised
/// to a single centroid in <see cref="Services.DengueDataStore"/> and the
/// numeric breakdowns lifted from the feature's <c>properties</c> block.
/// </remarks>
/// <param name="Locality">
/// Human-readable name of the affected locality, sourced from the dataset's
/// <c>LOCALITY</c> field (for example <c>"Aljunied Crescent / Sims Drive"</c>).
/// Defaults to <c>"Unknown"</c> when the upstream feature has no locality.
/// </param>
/// <param name="CaseCount">
/// Number of confirmed dengue cases inside the cluster, sourced from the
/// dataset's <c>CASE_SIZE</c> field. Used as the input to the simple
/// risk-banding heuristic in <see cref="Area.GetDengueRiskLevel"/>.
/// </param>
/// <param name="BreedingSitesHomes">
/// Count of <em>Aedes</em> mosquito breeding habitats found in private homes
/// within the cluster, sourced from the dataset's <c>HOMES</c> field.
/// </param>
/// <param name="BreedingSitesPublicPlaces">
/// Count of breeding habitats found in public places (parks, drains, common
/// areas, etc.) within the cluster, sourced from the dataset's
/// <c>PUBLIC_PLACES</c> field.
/// </param>
/// <param name="BreedingSitesConstruction">
/// Count of breeding habitats found at construction sites within the cluster,
/// sourced from the dataset's <c>CONSTRUCTION_SITES</c> field.
/// </param>
public sealed record DengueCluster(
    string Locality,
    int CaseCount,
    int BreedingSitesHomes,
    int BreedingSitesPublicPlaces,
    int BreedingSitesConstruction);
