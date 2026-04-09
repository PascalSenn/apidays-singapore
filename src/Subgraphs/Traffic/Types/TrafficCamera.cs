namespace Traffic.Types;

public sealed record TrafficCamera(
    string CameraId,
    double Latitude,
    double Longitude,
    string ImageUrl,
    DateTime Timestamp);
