using System.Text.Json.Serialization;

namespace Parking.Types;

/// <summary>
/// Top-level wire shape returned by the data.gov.sg
/// <c>/v1/transport/carpark-availability</c> endpoint. The HDB feed wraps a
/// single timestamped snapshot in an <c>items</c> array; downstream code
/// only consumes the first item but the array shape is preserved for
/// fidelity with the upstream contract.
/// </summary>
public sealed class CarparkAvailabilityResponse
{
    /// <summary>
    /// Timestamped snapshots from the availability feed. In practice the
    /// array has a single element representing the most recent reading.
    /// </summary>
    [JsonPropertyName("items")]
    public List<CarparkAvailabilityItem>? Items { get; set; }
}

/// <summary>
/// One timestamped snapshot from the carpark availability feed. Each
/// snapshot covers every carpark in the HDB network.
/// </summary>
public sealed class CarparkAvailabilityItem
{
    /// <summary>
    /// Per-carpark availability rows for this snapshot. Each row keys on
    /// the HDB <c>carpark_number</c> and may include one or more
    /// <see cref="CarparkInfoDto"/> entries split by lot type.
    /// </summary>
    [JsonPropertyName("carpark_data")]
    public List<CarparkDataDto>? CarparkData { get; set; }
}

/// <summary>
/// Availability payload for a single carpark in the data.gov.sg feed.
/// A carpark with mixed lot types (e.g. car and motorcycle) emits one
/// <see cref="CarparkInfoDto"/> per type under <see cref="CarparkInfo"/>.
/// </summary>
public sealed class CarparkDataDto
{
    /// <summary>
    /// HDB carpark identifier (the <c>carpark_number</c> field in the
    /// upstream JSON), e.g. <c>"AM2"</c> or <c>"TM45"</c>.
    /// </summary>
    [JsonPropertyName("carpark_number")]
    public string? CarparkNumber { get; set; }

    /// <summary>
    /// Lot pools reported for this carpark — one entry per
    /// <c>lot_type</c> recorded by HDB.
    /// </summary>
    [JsonPropertyName("carpark_info")]
    public List<CarparkInfoDto>? CarparkInfo { get; set; }
}

/// <summary>
/// A single lot-pool entry inside <see cref="CarparkDataDto.CarparkInfo"/>.
/// HDB delivers the numeric fields as strings, so callers must parse
/// <see cref="TotalLots"/> and <see cref="LotsAvailable"/> with
/// <see cref="int.TryParse(string?, out int)"/>.
/// </summary>
public sealed class CarparkInfoDto
{
    /// <summary>
    /// Total physical lots of this lot type, serialised by HDB as a string
    /// (the upstream <c>total_lots</c> field).
    /// </summary>
    [JsonPropertyName("total_lots")]
    public string? TotalLots { get; set; }

    /// <summary>
    /// Currently free lots of this lot type, serialised by HDB as a string
    /// (the upstream <c>lots_available</c> field).
    /// </summary>
    [JsonPropertyName("lots_available")]
    public string? LotsAvailable { get; set; }

    /// <summary>
    /// HDB lot category code (the <c>lot_type</c> field): <c>"C"</c> for
    /// car, <c>"Y"</c> for motorcycle, <c>"H"</c> for heavy vehicle.
    /// </summary>
    [JsonPropertyName("lot_type")]
    public string? LotType { get; set; }
}
