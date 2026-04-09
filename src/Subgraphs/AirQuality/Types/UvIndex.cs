namespace AirQuality.Types;

public sealed record UvIndex(int Value, DateTime Timestamp)
{
    public string Descriptor => Value switch
    {
        <= 2 => "Low",
        <= 5 => "Moderate",
        <= 7 => "High",
        <= 10 => "Very High",
        _ => "Extreme"
    };
}
