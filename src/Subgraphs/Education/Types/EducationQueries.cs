namespace Education.Types;

/// <summary>
/// Root GraphQL query type for the Education subgraph. Exposes lookups over
/// the MOE General Information of Schools dataset published on
/// <see href="https://data.gov.sg/">data.gov.sg</see>.
/// </summary>
[QueryType]
public static partial class EducationQueries
{
    /// <summary>
    /// Returns every MOE school known to the subgraph, flattened across all
    /// planning areas. The dataset covers MOE-funded primary, secondary,
    /// junior college and mixed-level schools.
    /// </summary>
    /// <param name="store">
    /// Backing in-memory data store that loads the cached
    /// <c>school_name</c> / <c>address</c> / <c>postal_code</c> records from
    /// disk on first access.
    /// </param>
    /// <returns>
    /// A snapshot of all schools, materialised as an in-memory list. The
    /// returned collection is not sorted.
    /// </returns>
    public static IReadOnlyList<School> GetAllSchools(Services.EducationDataStore store)
        => store.GetAllSchools();
}
