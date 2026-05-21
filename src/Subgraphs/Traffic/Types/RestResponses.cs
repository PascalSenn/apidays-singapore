using System.Text.Json.Serialization;

namespace Traffic.Types;

/// <summary>
/// Top-level shape of the data.gov.sg <c>v1/transport/traffic-images</c>
/// JSON response. Used both for deserialising live calls and for replaying
/// cached fixtures bundled under <c>Data/cache/traffic-images.json</c>.
/// </summary>
public sealed class TrafficImagesResponse
{
    /// <summary>
    /// Per-timestamp poll envelopes returned by the upstream API. Each
    /// item carries the camera snapshots for one snapshot moment; the
    /// dataset normally returns a single item.
    /// </summary>
    [JsonPropertyName("items")]
    public List<TrafficImagesItem>? Items { get; set; }
}

/// <summary>
/// One entry inside <see cref="TrafficImagesResponse.Items"/>. Models the
/// <c>items[i]</c> object from the data.gov.sg payload.
/// </summary>
public sealed class TrafficImagesItem
{
    /// <summary>
    /// Camera snapshots captured for this item's timestamp.
    /// </summary>
    [JsonPropertyName("cameras")]
    public List<CameraDto>? Cameras { get; set; }
}

/// <summary>
/// Raw camera record from the data.gov.sg <c>traffic-images</c> dataset.
/// Mapped onto the GraphQL-facing <see cref="TrafficCamera"/> in
/// <see cref="Services.TrafficApiClient"/>.
/// </summary>
public sealed class CameraDto
{
    /// <summary>
    /// LTA camera identifier as published in the <c>camera_id</c> field.
    /// </summary>
    [JsonPropertyName("camera_id")]
    public string? CameraId { get; set; }

    /// <summary>
    /// Camera coordinates payload (<c>location</c> object).
    /// </summary>
    [JsonPropertyName("location")]
    public CameraLocationDto? Location { get; set; }

    /// <summary>
    /// Absolute URL of the latest JPEG snapshot served by the LTA CDN.
    /// </summary>
    [JsonPropertyName("image")]
    public string? Image { get; set; }

    /// <summary>
    /// Capture time reported by the upstream <c>timestamp</c> field. Parsed
    /// into a <see cref="DateTime"/> with the timezone supplied by the API
    /// (Singapore time, <c>+08:00</c>).
    /// </summary>
    [JsonPropertyName("timestamp")]
    public DateTime Timestamp { get; set; }
}

/// <summary>
/// Latitude/longitude payload nested under <see cref="CameraDto.Location"/>.
/// </summary>
public sealed class CameraLocationDto
{
    /// <summary>
    /// WGS84 decimal degrees north as published in the <c>latitude</c>
    /// field.
    /// </summary>
    [JsonPropertyName("latitude")]
    public double Latitude { get; set; }

    /// <summary>
    /// WGS84 decimal degrees east as published in the <c>longitude</c>
    /// field.
    /// </summary>
    [JsonPropertyName("longitude")]
    public double Longitude { get; set; }
}

/// <summary>
/// Top-level shape of the data.gov.sg
/// <c>v1/transport/taxi-availability</c> GeoJSON response. The upstream API
/// returns a single feature whose geometry packs every available taxi's
/// coordinate into a multi-point coordinate array.
/// </summary>
public sealed class TaxiAvailabilityResponse
{
    /// <summary>
    /// GeoJSON <c>features</c> array. The taxi feed publishes one feature
    /// per poll.
    /// </summary>
    [JsonPropertyName("features")]
    public List<TaxiFeature>? Features { get; set; }
}

/// <summary>
/// A single GeoJSON feature inside
/// <see cref="TaxiAvailabilityResponse.Features"/>.
/// </summary>
public sealed class TaxiFeature
{
    /// <summary>
    /// GeoJSON <c>geometry</c> payload carrying the packed coordinate
    /// array of every available taxi.
    /// </summary>
    [JsonPropertyName("geometry")]
    public TaxiGeometry? Geometry { get; set; }
}

/// <summary>
/// Geometry payload for <see cref="TaxiFeature"/>. The upstream type is
/// <c>MultiPoint</c>, encoded as an array of two-element
/// <c>[longitude, latitude]</c> pairs.
/// </summary>
public sealed class TaxiGeometry
{
    /// <summary>
    /// Packed list of taxi coordinates. Each inner list has exactly two
    /// entries in GeoJSON order: <c>[longitude, latitude]</c> — note the
    /// reversal compared to the camera dataset.
    /// </summary>
    [JsonPropertyName("coordinates")]
    public List<List<double>>? Coordinates { get; set; }
}
