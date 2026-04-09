namespace Healthcare.Types;

[QueryType]
public static partial class HealthcareQueries
{
    public static IReadOnlyList<Clinic> GetAllClinics(Services.HealthcareDataStore store)
        => store.GetAllClinics();
}
