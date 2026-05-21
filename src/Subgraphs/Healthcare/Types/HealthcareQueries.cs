namespace Healthcare.Types;

/// <summary>
/// GraphQL root query type for the Healthcare subgraph, exposing MOH-licensed
/// clinics in Singapore sourced from data.gov.sg.
/// </summary>
[QueryType]
public static partial class HealthcareQueries
{
    /// <summary>
    /// Returns every MOH-licensed clinic currently loaded by the subgraph.
    /// </summary>
    /// <remarks>
    /// The data is loaded once per process from a local disk cache and, if the
    /// cache is missing, downloaded from data.gov.sg's
    /// "MOH Licensed Healthcare Institutions" dataset. The resulting list reflects
    /// the upstream feature collection in dataset order.
    /// </remarks>
    /// <param name="store">
    /// The <see cref="Services.HealthcareDataStore"/> singleton injected by the
    /// GraphQL request scope, which owns the in-memory clinic index.
    /// </param>
    /// <returns>
    /// A read-only list of every known <see cref="Clinic"/>. The list is empty
    /// when the upstream dataset could not be fetched and no cache is present.
    /// </returns>
    public static IReadOnlyList<Clinic> GetAllClinics(Services.HealthcareDataStore store)
        => store.GetAllClinics();
}
