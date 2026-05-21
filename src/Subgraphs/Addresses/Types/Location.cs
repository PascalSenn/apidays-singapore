namespace Addresses.Types;

/// <summary>
/// A geographic point in the WGS84 coordinate reference system, optionally
/// rendered as a human-readable decimal-degree string.
/// </summary>
/// <param name="Latitude">
/// WGS84 latitude in decimal degrees. Positive values are north of the equator.
/// All addresses served by this subgraph are in Singapore, so values lie
/// approximately in the range <c>1.16</c> to <c>1.47</c>.
/// </param>
/// <param name="Longitude">
/// WGS84 longitude in decimal degrees. Positive values are east of the prime
/// meridian. For Singapore the range is approximately <c>103.6</c> to <c>104.05</c>.
/// </param>
/// <param name="Formatted">
/// The coordinates as a single human-readable string in the form
/// <c>"1.350000, 103.849000"</c> (six decimal places, comma-separated).
/// </param>
public sealed record Location(double Latitude, double Longitude, string Formatted);
