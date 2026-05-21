namespace Dengue.Types;

/// <summary>
/// Coarse risk banding for an <see cref="Area"/> based on the largest active
/// dengue cluster in that area.
/// </summary>
/// <remarks>
/// The mapping from cluster size to risk level is intentionally simple and
/// implemented in <see cref="Area.GetDengueRiskLevel"/>. It is derived from
/// the maximum <c>CASE_SIZE</c> across all clusters geographically associated
/// with the area; it is not an official NEA designation.
/// </remarks>
public enum DengueRiskLevel
{
    /// <summary>
    /// No active dengue clusters are currently associated with the area.
    /// </summary>
    NONE,

    /// <summary>
    /// At least one active cluster, with the largest cluster reporting fewer
    /// than ten cases.
    /// </summary>
    LOW,

    /// <summary>
    /// The largest active cluster in the area reports between ten and
    /// forty-nine cases (inclusive).
    /// </summary>
    MODERATE,

    /// <summary>
    /// The largest active cluster in the area reports fifty or more cases.
    /// </summary>
    HIGH
}
