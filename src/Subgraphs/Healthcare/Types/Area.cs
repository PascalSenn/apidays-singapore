namespace Healthcare.Types;

/// <summary>
/// Represents a Singapore planning area (e.g. <c>"Tampines"</c>,
/// <c>"Bukit Merah"</c>) as used to bucket MOH-licensed clinics by their
/// nearest area centroid. <see cref="Area"/> is a federated entity that other
/// subgraphs reference by <see cref="Name"/>.
/// </summary>
/// <remarks>
/// Area membership is computed from each clinic's WGS84 coordinates using a
/// haversine nearest-centroid lookup against the hard-coded centroids in
/// <see cref="Services.GeoUtils"/>. The underlying dataset is data.gov.sg's
/// "MOH Licensed Healthcare Institutions" feed.
/// </remarks>
/// <param name="Name">
/// The planning-area name that uniquely identifies the area within Singapore,
/// matching one of the centroids defined in <see cref="Services.GeoUtils"/>.
/// </param>
public sealed record Area(string Name)
{
    /// <summary>
    /// Returns the clinics whose nearest planning-area centroid is this area.
    /// </summary>
    /// <param name="store">
    /// The <see cref="Services.HealthcareDataStore"/> that owns the precomputed
    /// area-to-clinic index built from the data.gov.sg dataset.
    /// </param>
    /// <returns>
    /// A read-only list of every <see cref="Clinic"/> assigned to this area, in
    /// the order they were ingested from the upstream dataset. The list is
    /// empty when no clinics fall under this area.
    /// </returns>
    public IReadOnlyList<Clinic> GetClinics(Services.HealthcareDataStore store)
        => store.GetClinicsForArea(Name);

    /// <summary>
    /// Returns the number of clinics located in this area.
    /// </summary>
    /// <param name="store">
    /// The <see cref="Services.HealthcareDataStore"/> that owns the precomputed
    /// area-to-clinic index used to count matching clinics.
    /// </param>
    /// <returns>
    /// The count of clinics whose nearest centroid is this area. Returns
    /// <c>0</c> when no clinics fall under this area.
    /// </returns>
    public int GetClinicCount(Services.HealthcareDataStore store)
        => store.GetClinicsForArea(Name).Count;
}
