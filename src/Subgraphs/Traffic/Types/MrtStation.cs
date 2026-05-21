namespace Traffic.Types;

/// <summary>
/// A Mass Rapid Transit (MRT) or Light Rail Transit (LRT) station served by
/// SMRT or SBS Transit. The Traffic subgraph carries a curated subset of
/// stations grouped by planning area so each <see cref="Area"/> can list its
/// nearby rail access points.
/// </summary>
/// <param name="Name">
/// Short station name as commonly displayed, e.g. <c>"Raffles Place"</c> or
/// <c>"Changi Airport"</c>. Not prefixed with the line code.
/// </param>
/// <param name="Latitude">
/// WGS84 decimal degrees north for the station's primary entrance.
/// </param>
/// <param name="Longitude">
/// WGS84 decimal degrees east for the station's primary entrance.
/// </param>
/// <param name="ExitCount">
/// Number of street-level exits at the station, used as a rough proxy for
/// station size in the GraphQL surface.
/// </param>
public sealed record MrtStation(
    string Name,
    double Latitude,
    double Longitude,
    int ExitCount);
