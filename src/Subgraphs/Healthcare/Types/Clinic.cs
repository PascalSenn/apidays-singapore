namespace Healthcare.Types;

/// <summary>
/// Represents a Ministry of Health (MOH) licensed healthcare institution in Singapore,
/// sourced from the data.gov.sg "MOH Licensed Healthcare Institutions" dataset.
/// </summary>
/// <remarks>
/// Each <see cref="Clinic"/> corresponds to a single feature in the upstream GeoJSON
/// dataset. The dataset's KML-style HTML description is parsed for the fields
/// <c>HCI_NAME</c>, <c>LICENCE_TYPE</c>, <c>HCI_TEL</c>, and
/// <c>CLINIC_PROGRAMME_CODE</c>, while the WGS84 coordinates come from the
/// GeoJSON geometry array (longitude, latitude — altitude is ignored).
/// </remarks>
/// <param name="Name">
/// The name of the healthcare institution, taken from the dataset's
/// <c>HCI_NAME</c> field. May be the string <c>"Unknown"</c> when the upstream
/// record does not carry a name.
/// </param>
/// <param name="Latitude">
/// The clinic's latitude in WGS84 decimal degrees (north-positive). Together with
/// <paramref name="Longitude"/> this places the clinic on the Singapore map and is
/// also used to bucket the clinic into the nearest planning <see cref="Area"/>.
/// </param>
/// <param name="Longitude">
/// The clinic's longitude in WGS84 decimal degrees (east-positive). Combined with
/// <paramref name="Latitude"/> to locate the clinic and resolve its nearest area.
/// </param>
/// <param name="Telephone">
/// The clinic's main contact number, taken from the dataset's <c>HCI_TEL</c> field.
/// <see langword="null"/> when the upstream record has no telephone or only a
/// blank value.
/// </param>
/// <param name="LicenceType">
/// The MOH licence category for this clinic (e.g. <c>"CLINIC"</c>,
/// <c>"MEDICAL CLINIC"</c>), taken from the dataset's <c>LICENCE_TYPE</c> field.
/// </param>
/// <param name="Programmes">
/// The list of clinic programme codes the clinic participates in, parsed from the
/// dataset's comma-separated <c>CLINIC_PROGRAMME_CODE</c> field. Empty when the
/// clinic is not enrolled in any programme.
/// </param>
public sealed record Clinic(
    string Name,
    double Latitude,
    double Longitude,
    string? Telephone,
    string LicenceType,
    IReadOnlyList<string> Programmes);
