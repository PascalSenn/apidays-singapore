namespace Healthcare.Types;

public sealed record Area(string Name)
{
    public IReadOnlyList<Clinic> GetClinics(Services.HealthcareDataStore store)
        => store.GetClinicsForArea(Name);

    public int GetClinicCount(Services.HealthcareDataStore store)
        => store.GetClinicsForArea(Name).Count;
}
