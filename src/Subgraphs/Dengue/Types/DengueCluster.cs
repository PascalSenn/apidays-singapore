namespace Dengue.Types;

public sealed record DengueCluster(
    string Locality,
    int CaseCount,
    int BreedingSitesHomes,
    int BreedingSitesPublicPlaces,
    int BreedingSitesConstruction);
