namespace Housing.Types;

/// <summary>
/// Aggregate statistics computed over all <see cref="ResaleTransaction"/>
/// records the Housing subgraph holds for a single HDB town/area, derived from
/// the data.gov.sg HDB Resale Flat Prices dataset.
/// </summary>
/// <remarks>
/// Summaries are precomputed once the dataset is loaded and cached in memory.
/// They are recomputed when the on-disk cache is refreshed; intra-process
/// changes do not affect the values until the next process start.
/// </remarks>
/// <param name="MedianPrice">
/// Median of every <c>resale_price</c> value in the area, in Singapore dollars.
/// Robust against outliers and preferred for headline comparisons.
/// </param>
/// <param name="AveragePrice">
/// Arithmetic mean of every <c>resale_price</c> value in the area, in Singapore
/// dollars.
/// </param>
/// <param name="TransactionCount">
/// Number of transactions that contributed to the summary. Equal to the
/// number of <c>resale_price</c> rows kept after the
/// <see cref="Services.HousingDataStore"/> month filter is applied.
/// </param>
/// <param name="AveragePricePerSqm">
/// Mean of the per-transaction <c>resale_price</c> / <c>floor_area_sqm</c>
/// ratios, expressed in Singapore dollars per square metre. Note this is the
/// average of ratios, not the ratio of averages.
/// </param>
/// <param name="MostCommonFlatType">
/// Modal value of <c>flat_type</c> (e.g. <c>"4 ROOM"</c>) across the area.
/// Ties are broken by the first value encountered.
/// </param>
/// <param name="PriceRange">
/// Minimum and maximum <c>resale_price</c> observed in the area. See
/// <see cref="Types.PriceRange"/>.
/// </param>
public sealed record ResaleSummary(
    float MedianPrice,
    float AveragePrice,
    int TransactionCount,
    float AveragePricePerSqm,
    string MostCommonFlatType,
    PriceRange PriceRange);
