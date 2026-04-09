namespace Education.Types;

public sealed record Area(string Name)
{
    public IReadOnlyList<School> GetSchools(Services.EducationDataStore store)
        => store.GetSchoolsForArea(Name);

    public int GetSchoolCount(Services.EducationDataStore store)
        => store.GetSchoolsForArea(Name).Count;
}
