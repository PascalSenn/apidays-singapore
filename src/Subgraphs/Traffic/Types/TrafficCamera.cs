namespace Traffic.Types;

/// <summary>
/// A single road traffic camera operated by the Land Transport Authority and
/// published through the data.gov.sg <c>traffic-images</c> dataset. Each
/// camera contributes one still image refreshed roughly every minute.
/// </summary>
/// <param name="CameraId">
/// LTA-assigned camera identifier matching the <c>camera_id</c> field on
/// data.gov.sg. Stable across polls and unique island-wide.
/// </param>
/// <param name="Latitude">
/// WGS84 decimal degrees north for the camera's installation point, taken
/// from the <c>location.latitude</c> field of the source payload.
/// </param>
/// <param name="Longitude">
/// WGS84 decimal degrees east for the camera, taken from the
/// <c>location.longitude</c> field of the source payload.
/// </param>
/// <param name="ImageUrl">
/// Absolute URL to the latest JPEG snapshot the camera produced. The URL is
/// stable for one snapshot only — the next poll returns a new URL.
/// </param>
/// <param name="Timestamp">
/// Capture time of the snapshot, in the time zone supplied by data.gov.sg
/// (Singapore time, <c>+08:00</c>). Used by callers to decide whether the
/// image is fresh enough to display.
/// </param>
public sealed record TrafficCamera(
    string CameraId,
    double Latitude,
    double Longitude,
    string ImageUrl,
    DateTime Timestamp);
