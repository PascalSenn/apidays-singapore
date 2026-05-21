using HotChocolate.Types;

namespace Weather.Types;

/// <summary>
/// Hot Chocolate object-type extension that adds derived fields to the
/// <see cref="Area"/> GraphQL type, namely a resolver for the parent
/// <see cref="Region"/> and a live nearest-weather-station lookup.
/// </summary>
/// <remarks>
/// The class is declared <c>partial</c> so the Hot Chocolate
/// <c>HotChocolate.Types.Analyzers</c> source generator can emit the GraphQL type
/// registration code at compile time. All resolver methods are static and pure
/// from a GraphQL standpoint - they only use the supplied <c>[Parent]</c> and
/// service arguments.
/// </remarks>
[ObjectType<Area>]
public static partial class AreaNode
{
    /// <summary>
    /// Resolves the <see cref="Region"/> that the given <see cref="Area"/> belongs to.
    /// </summary>
    /// <remarks>
    /// Hot Chocolate's <c>[BindMember]</c> makes this resolver replace the auto-mapped
    /// <see cref="Area.RegionName"/> scalar field with a richer <see cref="Region"/>
    /// object that can itself traverse to its forecast and member areas.
    /// </remarks>
    /// <param name="area">The parent <see cref="Area"/> supplied by Hot Chocolate.</param>
    /// <returns>
    /// A freshly constructed <see cref="Region"/> wrapping the area's
    /// <see cref="Area.RegionName"/>.
    /// </returns>
    [BindMember(nameof(Area.RegionName))]
    public static Region GetRegion([Parent] Area area) => new(area.RegionName);

    /// <summary>
    /// Returns the NEA weather station nearest to the given <see cref="Area"/>'s
    /// coordinate, hydrated with the most recent live readings.
    /// </summary>
    /// <remarks>
    /// Nearest-station distance is computed with the great-circle haversine formula
    /// over all stations that report rainfall (falling back to air-temperature
    /// stations). The returned <see cref="WeatherStation"/> exposes the latest
    /// rainfall (mm), air temperature (°C), relative humidity (%), wind direction
    /// (degrees from north) and wind speed (knots) for that station.
    /// </remarks>
    /// <param name="area">The parent <see cref="Area"/> supplied by Hot Chocolate.</param>
    /// <param name="client">
    /// The <see cref="Services.WeatherApiClient"/> used to load station metadata and
    /// readings from the NEA environment endpoints on data.gov.sg.
    /// </param>
    /// <returns>
    /// The closest <see cref="WeatherStation"/> with its latest readings, or
    /// <c>null</c> if no station data is currently available from NEA.
    /// </returns>
    public static WeatherStation? GetNearestStation(
        [Parent] Area area,
        Weather.Services.WeatherApiClient client)
        => client.GetNearestStation(area.Latitude, area.Longitude);
}
