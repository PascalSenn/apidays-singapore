namespace Housing.Types;

/// <summary>
/// Inclusive minimum and maximum <c>resale_price</c> values observed for a
/// town/area in the data.gov.sg HDB Resale Flat Prices dataset. Both values
/// are quoted in Singapore dollars.
/// </summary>
/// <param name="Min">Lowest <c>resale_price</c> recorded in the area.</param>
/// <param name="Max">Highest <c>resale_price</c> recorded in the area.</param>
public sealed record PriceRange(float Min, float Max);
