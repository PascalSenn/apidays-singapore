namespace AirQuality.Types;

/// <summary>
/// A point-in-time UV-index reading for Singapore as published by the National
/// Environment Agency (NEA) via the data.gov.sg
/// <c>/v1/environment/uv-index</c> endpoint.
/// </summary>
/// <remarks>
/// The UV index is dimensionless and typically ranges from 0 (no UV) up to
/// 11+ (extreme). Singapore frequently records values in the High to Extreme
/// bands during midday hours. The NEA dataset publishes readings at sub-hour
/// granularity in the <c>items[].index[]</c> array; this record captures the
/// most recent sample.
/// </remarks>
/// <param name="Value">
/// The UV index value as an integer (dimensionless, 0-11+). Sourced from the
/// <c>value</c> field of the latest <c>index</c> entry in the NEA UV-index
/// dataset.
/// </param>
/// <param name="Timestamp">
/// The UTC timestamp at which NEA recorded the reading. Sourced from the
/// <c>timestamp</c> field of the same UV-index entry.
/// </param>
public sealed record UvIndex(int Value, DateTime Timestamp)
{
    /// <summary>
    /// A human-readable descriptor of UV intensity derived from
    /// <see cref="Value"/>: <c>Low</c> (0-2), <c>Moderate</c> (3-5),
    /// <c>High</c> (6-7), <c>Very High</c> (8-10), <c>Extreme</c> (11+).
    /// </summary>
    public string Descriptor => Value switch
    {
        <= 2 => "Low",
        <= 5 => "Moderate",
        <= 7 => "High",
        <= 10 => "Very High",
        _ => "Extreme"
    };
}
