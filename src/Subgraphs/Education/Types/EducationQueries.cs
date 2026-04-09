namespace Education.Types;

[QueryType]
public static partial class EducationQueries
{
    public static IReadOnlyList<School> GetAllSchools(Services.EducationDataStore store)
        => store.GetAllSchools();
}
