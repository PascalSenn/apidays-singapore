namespace Weather.Types;

public sealed record RegionForecast(
    string Forecast,
    int TemperatureLow,
    int TemperatureHigh,
    int HumidityLow,
    int HumidityHigh,
    string WindSpeed,
    string WindDirection);
