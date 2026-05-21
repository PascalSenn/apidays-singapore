namespace AirQuality.Types;

/// <summary>
/// A composite air-quality snapshot for a single NEA reporting region,
/// combining the latest PM2.5, PSI (24-hour) and UV-index figures published by
/// data.gov.sg.
/// </summary>
/// <remarks>
/// Values are merged from three distinct NEA datasets:
/// <list type="bullet">
///   <item><description><c>/v1/environment/pm25</c> for <see cref="Pm25"/>.</description></item>
///   <item><description><c>/v1/environment/psi</c> for the 24-hour PSI and the per-pollutant sub-indices.</description></item>
///   <item><description><c>/v1/environment/uv-index</c> for <see cref="UvValue"/>.</description></item>
/// </list>
/// Because NEA reports UV island-wide rather than per-region, the
/// <see cref="UvValue"/> here will be identical across every region in a
/// given snapshot.
/// </remarks>
public sealed class AirQualityReading
{
    /// <summary>
    /// One-hour mean PM2.5 concentration for the region, in micrograms per
    /// cubic metre (μg/m³). Sourced from <c>readings.pm25_one_hourly</c> in
    /// the data.gov.sg PM2.5 dataset.
    /// </summary>
    public int Pm25 { get; init; }

    /// <summary>
    /// The 24-hour Pollutant Standards Index (PSI) for the region. PSI is
    /// dimensionless; values are interpreted via <see cref="HazardLevel"/>.
    /// Sourced from <c>readings.psi_twenty_four_hourly</c> in the data.gov.sg
    /// PSI dataset.
    /// </summary>
    public int PsiTwentyFourHourly { get; init; }

    /// <summary>
    /// The ozone (O3) PSI sub-index for the region. Dimensionless. Sourced
    /// from <c>readings.o3_sub_index</c> in the data.gov.sg PSI dataset.
    /// </summary>
    public int O3SubIndex { get; init; }

    /// <summary>
    /// The PM10 PSI sub-index for the region. Dimensionless. Sourced from
    /// <c>readings.pm10_sub_index</c> in the data.gov.sg PSI dataset.
    /// </summary>
    public int Pm10SubIndex { get; init; }

    /// <summary>
    /// The carbon monoxide (CO) PSI sub-index for the region. Dimensionless.
    /// Sourced from <c>readings.co_sub_index</c> in the data.gov.sg PSI
    /// dataset.
    /// </summary>
    public int CoSubIndex { get; init; }

    /// <summary>
    /// The sulfur dioxide (SO2) PSI sub-index for the region. Dimensionless.
    /// Sourced from <c>readings.so2_sub_index</c> in the data.gov.sg PSI
    /// dataset.
    /// </summary>
    public int So2SubIndex { get; init; }

    /// <summary>
    /// The nitrogen dioxide (NO2) one-hour-max sub-index for the region.
    /// Dimensionless. Sourced from <c>readings.no2_one_hour_max</c> in the
    /// data.gov.sg PSI dataset.
    /// </summary>
    public int No2SubIndex { get; init; }

    /// <summary>
    /// The PM2.5 PSI sub-index for the region. Dimensionless. Sourced from
    /// <c>readings.pm25_sub_index</c> in the data.gov.sg PSI dataset.
    /// </summary>
    public int Pm25SubIndex { get; init; }

    /// <summary>
    /// The island-wide UV index at the time of the snapshot. Dimensionless,
    /// typically 0-11+. Sourced from the latest entry in <c>items[].index[]</c>
    /// of the data.gov.sg UV-index dataset.
    /// </summary>
    public int UvValue { get; init; }

    /// <summary>
    /// The categorical hazard bucket derived from
    /// <see cref="PsiTwentyFourHourly"/> using the NEA PSI bands. See
    /// <see cref="Types.HazardLevel"/> for thresholds.
    /// </summary>
    public HazardLevel HazardLevel => PsiTwentyFourHourly switch
    {
        <= 50 => HazardLevel.GOOD,
        <= 100 => HazardLevel.MODERATE,
        <= 200 => HazardLevel.UNHEALTHY,
        <= 300 => HazardLevel.VERY_UNHEALTHY,
        _ => HazardLevel.HAZARDOUS
    };

    /// <summary>
    /// The pollutant whose PSI sub-index is currently highest, and therefore
    /// the dominant driver of overall air quality for the region.
    /// </summary>
    /// <remarks>
    /// Compared sub-indices are O3, PM10, CO, SO2, NO2 and PM2.5. The label
    /// is returned in its canonical form (for example, <c>PM2.5</c> rather
    /// than <c>Pm25SubIndex</c>).
    /// </remarks>
    public string DominantPollutant
    {
        get
        {
            var indices = new (string Name, int Value)[]
            {
                ("O3", O3SubIndex),
                ("PM10", Pm10SubIndex),
                ("CO", CoSubIndex),
                ("SO2", So2SubIndex),
                ("NO2", No2SubIndex),
                ("PM2.5", Pm25SubIndex)
            };
            return indices.MaxBy(x => x.Value).Name;
        }
    }

    /// <summary>
    /// A convenience flag indicating whether outdoor activity is broadly
    /// considered safe given the current 24-hour PSI and UV reading. Returns
    /// <see langword="true"/> when PSI is below 100 (Good or Moderate) and
    /// the UV index is below 8 (below the Very High band).
    /// </summary>
    public bool OutdoorActivitySafe => PsiTwentyFourHourly < 100 && UvValue < 8;
}
