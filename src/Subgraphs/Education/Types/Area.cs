namespace Education.Types;

/// <summary>
/// Federated <c>Area</c> entity as seen by the Education subgraph. The
/// canonical definition lives in another subgraph; here we only extend areas
/// with the schools the MOE General Information of Schools dataset places in
/// them. The planning area is derived from the dataset's <c>dgp_code</c>
/// column.
/// </summary>
/// <param name="Name">
/// Planning area name in title case (for example <c>"Tampines"</c>,
/// <c>"Sengkang"</c>). Acts as the lookup key into
/// <see cref="Services.EducationDataStore"/>.
/// </param>
public sealed record Area(string Name)
{
    /// <summary>
    /// Returns every school the dataset places inside this area.
    /// </summary>
    /// <param name="store">
    /// Backing data store used to resolve schools by area name.
    /// </param>
    /// <returns>
    /// All schools whose <c>dgp_code</c> maps to <see cref="Name"/>. Empty
    /// when the area has no MOE schools (for example purely industrial
    /// planning areas).
    /// </returns>
    public IReadOnlyList<School> GetSchools(Services.EducationDataStore store)
        => store.GetSchoolsForArea(Name);

    /// <summary>
    /// Returns the number of MOE schools recorded in this area. Convenience
    /// projection that avoids transferring the full school list when callers
    /// only need a count.
    /// </summary>
    /// <param name="store">
    /// Backing data store used to resolve schools by area name.
    /// </param>
    /// <returns>
    /// Count of schools in the area, or <c>0</c> when the area is not present
    /// in the dataset.
    /// </returns>
    public int GetSchoolCount(Services.EducationDataStore store)
        => store.GetSchoolsForArea(Name).Count;
}
