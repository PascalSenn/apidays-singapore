namespace Weather.Types;

public sealed record DayForecast(
    DateOnly Date,
    string Forecast,
    int TemperatureLow,
    int TemperatureHigh,
    int HumidityLow,
    int HumidityHigh,
    string WindSpeed,
    string WindDirection);
