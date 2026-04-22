using System.Text.Json.Serialization;

namespace Parking.Types;

public sealed class CarparkAvailabilityResponse
{
    [JsonPropertyName("items")]
    public List<CarparkAvailabilityItem>? Items { get; set; }
}

public sealed class CarparkAvailabilityItem
{
    [JsonPropertyName("carpark_data")]
    public List<CarparkDataDto>? CarparkData { get; set; }
}

public sealed class CarparkDataDto
{
    [JsonPropertyName("carpark_number")]
    public string? CarparkNumber { get; set; }

    [JsonPropertyName("carpark_info")]
    public List<CarparkInfoDto>? CarparkInfo { get; set; }
}

public sealed class CarparkInfoDto
{
    [JsonPropertyName("total_lots")]
    public string? TotalLots { get; set; }

    [JsonPropertyName("lots_available")]
    public string? LotsAvailable { get; set; }

    [JsonPropertyName("lot_type")]
    public string? LotType { get; set; }
}
