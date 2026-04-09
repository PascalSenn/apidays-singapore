namespace Weather.Types;

public sealed record WeatherStation(
    string Id,
    string Name,
    double Latitude,
    double Longitude,
    double? Temperature,
    double? Humidity,
    double? Rainfall,
    int? WindDirection,
    double? WindSpeed);
