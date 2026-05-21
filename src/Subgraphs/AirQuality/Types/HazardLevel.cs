namespace AirQuality.Types;

/// <summary>
/// Categorical hazard buckets derived from the 24-hour Pollutant Standards
/// Index (PSI) published by the Singapore National Environment Agency (NEA).
/// </summary>
/// <remarks>
/// PSI is a dimensionless composite index. The thresholds used to map a raw
/// PSI value onto a <see cref="HazardLevel"/> follow the public NEA bands
/// documented on data.gov.sg: 0-50 GOOD, 51-100 MODERATE, 101-200 UNHEALTHY,
/// 201-300 VERY_UNHEALTHY, &gt;300 HAZARDOUS. See
/// <see cref="AirQualityReading.HazardLevel"/> for the computation.
/// </remarks>
public enum HazardLevel
{
    /// <summary>
    /// PSI is 50 or lower. Air quality is considered safe for everyone,
    /// including sensitive groups.
    /// </summary>
    GOOD,

    /// <summary>
    /// PSI is between 51 and 100 inclusive. Air quality is acceptable, though
    /// unusually sensitive individuals may experience minor effects.
    /// </summary>
    MODERATE,

    /// <summary>
    /// PSI is between 101 and 200 inclusive. Members of sensitive groups
    /// (children, the elderly, those with respiratory conditions) may
    /// experience health effects.
    /// </summary>
    UNHEALTHY,

    /// <summary>
    /// PSI is between 201 and 300 inclusive. Health warnings of emergency
    /// conditions; the entire population is more likely to be affected.
    /// </summary>
    VERY_UNHEALTHY,

    /// <summary>
    /// PSI is greater than 300. Health alert: everyone may experience more
    /// serious health effects and outdoor exertion should be avoided.
    /// </summary>
    HAZARDOUS
}
