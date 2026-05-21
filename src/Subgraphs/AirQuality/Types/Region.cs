namespace AirQuality.Types;

/// <summary>
/// A federated GraphQL entity representing one of the five cardinal NEA
/// reporting regions of Singapore (NORTH, SOUTH, EAST, WEST, CENTRAL).
/// </summary>
/// <remarks>
/// The region is keyed by its <see cref="Name"/> for Hot Chocolate Fusion
/// federation: other subgraphs can reference a region purely by
/// <see cref="RegionName"/> and this subgraph contributes the environmental
/// fields exposed below. Data is sourced from the data.gov.sg NEA environment
/// APIs.
/// </remarks>
/// <param name="Name">
/// The cardinal region identifier. See <see cref="RegionName"/>.
/// </param>
public sealed record Region(RegionName Name)
{
    /// <summary>
    /// Resolves the latest composite air-quality reading (PM2.5, 24-hour PSI
    /// and per-pollutant sub-indices, plus the island-wide UV value) for this
    /// region.
    /// </summary>
    /// <param name="client">
    /// The <see cref="AirQuality.Services.AirQualityApiClient"/> used to read
    /// from the NEA environment endpoints (or the local on-disk fixture when
    /// running offline).
    /// </param>
    /// <returns>
    /// The latest <see cref="AirQualityReading"/> for this region, or
    /// <see langword="null"/> if no data is currently available.
    /// </returns>
    public AirQualityReading? GetAirQuality(AirQuality.Services.AirQualityApiClient client)
        => client.GetAirQuality(Name);

    /// <summary>
    /// Resolves the most recent UV-index reading. NEA reports UV island-wide
    /// rather than per region, so the same value is exposed on every
    /// <see cref="Region"/>.
    /// </summary>
    /// <param name="client">
    /// The <see cref="AirQuality.Services.AirQualityApiClient"/> used to read
    /// from the NEA environment endpoints (or the local on-disk fixture when
    /// running offline).
    /// </param>
    /// <returns>
    /// The latest <see cref="UvIndex"/>, or <see langword="null"/> if no
    /// reading is available.
    /// </returns>
    public UvIndex? GetUvIndex(AirQuality.Services.AirQualityApiClient client)
        => client.GetUvIndex();
}
