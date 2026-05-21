namespace Weather.Types;

/// <summary>
/// A live snapshot of an NEA weather observation station in Singapore, combining
/// its identity and location with the latest readings from the real-time
/// data.gov.sg environment endpoints.
/// </summary>
/// <remarks>
/// Each station's metadata is sourced from the NEA station catalogue (the
/// <c>metadata.stations</c> entries returned by endpoints such as
/// <c>/v1/environment/air-temperature</c>). The numeric readings come from the
/// most recent <c>items</c> entry of the corresponding endpoint:
/// <list type="bullet">
///   <item><description>Air temperature - <c>/v1/environment/air-temperature</c> (°C).</description></item>
///   <item><description>Relative humidity - <c>/v1/environment/relative-humidity</c> (%).</description></item>
///   <item><description>Rainfall - <c>/v1/environment/rainfall</c> (mm).</description></item>
///   <item><description>Wind direction - <c>/v1/environment/wind-direction</c> (degrees clockwise from true north, 0-359).</description></item>
///   <item><description>Wind speed - <c>/v1/environment/wind-speed</c> (knots).</description></item>
/// </list>
/// Any reading may be <c>null</c> if the station does not report that metric or
/// if the upstream NEA payload contained no recent value.
/// </remarks>
/// <param name="Id">
/// The NEA station identifier (e.g. "S109", "S24"). Stable across requests and
/// safe to use as a cache or join key.
/// </param>
/// <param name="Name">
/// The station's human-readable name as published by NEA (typically the location
/// it is sited at, e.g. "Ang Mo Kio Avenue 5"). Falls back to the station id when
/// NEA does not provide a name.
/// </param>
/// <param name="Latitude">The station's WGS84 latitude in decimal degrees.</param>
/// <param name="Longitude">The station's WGS84 longitude in decimal degrees.</param>
/// <param name="Temperature">
/// The latest air temperature reading in degrees Celsius (°C), or <c>null</c> if
/// the station does not report air temperature.
/// </param>
/// <param name="Humidity">
/// The latest relative humidity reading expressed as a percentage (%), or
/// <c>null</c> if the station does not report humidity.
/// </param>
/// <param name="Rainfall">
/// The latest rainfall reading in millimetres (mm) for the most recent NEA
/// reporting interval, or <c>null</c> if the station does not report rainfall.
/// </param>
/// <param name="WindDirection">
/// The latest wind direction in degrees clockwise from true north (0-359,
/// where 0 means wind blowing from the north), or <c>null</c> if the station does
/// not report wind direction.
/// </param>
/// <param name="WindSpeed">
/// The latest wind speed in knots (kn), or <c>null</c> if the station does not
/// report wind speed.
/// </param>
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
