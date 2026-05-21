namespace Parking.Types;

/// <summary>
/// Aggregated carpark statistics for a Singapore planning <see cref="Area"/>,
/// computed from the data.gov.sg HDB carpark availability feed.
/// </summary>
/// <param name="TotalCarparks">
/// Number of distinct <see cref="Carpark"/> records contributing to the
/// summary. Each HDB <c>carpark_number</c> / <c>lot_type</c> combination
/// counts as one carpark, matching the granularity of the source feed.
/// </param>
/// <param name="TotalLots">
/// Sum of <see cref="Carpark.TotalLots"/> across every contributing carpark,
/// i.e. the total physical capacity within the area.
/// </param>
/// <param name="TotalAvailable">
/// Sum of <see cref="Carpark.AvailableLots"/> across every contributing
/// carpark, reflecting the most recent availability poll.
/// </param>
public sealed record CarparkSummary(int TotalCarparks, int TotalLots, int TotalAvailable)
{
    /// <summary>
    /// Occupancy ratio expressed as a percentage in the range 0–100. Computed
    /// as <c>(TotalLots - TotalAvailable) / TotalLots * 100</c>; returns
    /// <c>0</c> when <see cref="TotalLots"/> is zero so callers do not need
    /// to guard against division by zero.
    /// </summary>
    public float OccupancyPercent => TotalLots > 0
        ? (float)(TotalLots - TotalAvailable) / TotalLots * 100
        : 0;
}
