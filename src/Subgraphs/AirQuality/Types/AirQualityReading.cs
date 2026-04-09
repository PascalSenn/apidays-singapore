namespace AirQuality.Types;

public sealed class AirQualityReading
{
    public int Pm25 { get; init; }
    public int PsiTwentyFourHourly { get; init; }
    public int O3SubIndex { get; init; }
    public int Pm10SubIndex { get; init; }
    public int CoSubIndex { get; init; }
    public int So2SubIndex { get; init; }
    public int No2SubIndex { get; init; }
    public int Pm25SubIndex { get; init; }
    public int UvValue { get; init; }

    public HazardLevel HazardLevel => PsiTwentyFourHourly switch
    {
        <= 50 => HazardLevel.GOOD,
        <= 100 => HazardLevel.MODERATE,
        <= 200 => HazardLevel.UNHEALTHY,
        <= 300 => HazardLevel.VERY_UNHEALTHY,
        _ => HazardLevel.HAZARDOUS
    };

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

    public bool OutdoorActivitySafe => PsiTwentyFourHourly < 100 && UvValue < 8;
}
