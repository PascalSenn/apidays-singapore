namespace Education.Types;

/// <summary>
/// Education level offered by a Singapore MOE school. Derived from the
/// <c>mainlevel_code</c> column of the data.gov.sg
/// <em>General Information of Schools</em> dataset.
/// </summary>
/// <remarks>
/// The mapping from raw MOE values to enum members is performed in
/// <see cref="Services.EducationDataStore"/>. Values that don't match any
/// known level fall back to <see cref="PRIMARY"/>.
/// </remarks>
public enum SchoolLevel
{
    /// <summary>
    /// Primary school (typically grades 1-6). Source value: <c>PRIMARY</c>.
    /// </summary>
    PRIMARY,

    /// <summary>
    /// Secondary school (typically grades 7-10/11). Source value:
    /// <c>SECONDARY</c>.
    /// </summary>
    SECONDARY,

    /// <summary>
    /// Junior college offering the pre-university A-Level curriculum.
    /// Source value: <c>JUNIOR COLLEGE</c>.
    /// </summary>
    JUNIOR_COLLEGE,

    /// <summary>
    /// Mixed-level institution offering multiple stages (for example a
    /// through-train school covering secondary and junior college).
    /// Source value: <c>MIXED LEVELS</c>.
    /// </summary>
    MIXED_LEVELS
}
