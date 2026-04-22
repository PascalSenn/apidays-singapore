using System.Text.Json.Serialization;

namespace Traffic.Types;

public sealed class TrafficImagesResponse
{
    [JsonPropertyName("items")]
    public List<TrafficImagesItem>? Items { get; set; }
}

public sealed class TrafficImagesItem
{
    [JsonPropertyName("cameras")]
    public List<CameraDto>? Cameras { get; set; }
}

public sealed class CameraDto
{
    [JsonPropertyName("camera_id")]
    public string? CameraId { get; set; }

    [JsonPropertyName("location")]
    public CameraLocationDto? Location { get; set; }

    [JsonPropertyName("image")]
    public string? Image { get; set; }

    [JsonPropertyName("timestamp")]
    public DateTime Timestamp { get; set; }
}

public sealed class CameraLocationDto
{
    [JsonPropertyName("latitude")]
    public double Latitude { get; set; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; set; }
}

public sealed class TaxiAvailabilityResponse
{
    [JsonPropertyName("features")]
    public List<TaxiFeature>? Features { get; set; }
}

public sealed class TaxiFeature
{
    [JsonPropertyName("geometry")]
    public TaxiGeometry? Geometry { get; set; }
}

public sealed class TaxiGeometry
{
    [JsonPropertyName("coordinates")]
    public List<List<double>>? Coordinates { get; set; }
}
