namespace Weather.Types;

/// <summary>
/// Hot Chocolate query-type extension exposing root GraphQL fields for browsing
/// Singapore NEA <see cref="Area"/> sub-zones (e.g. "Ang Mo Kio", "Tampines",
/// "Pulau Ubin").
/// </summary>
/// <remarks>
/// The class is declared <c>partial</c> so the Hot Chocolate type analyzer can
/// emit query-type registration code. Areas are sourced from a static catalogue
/// that mirrors the NEA <c>area_metadata</c> list returned by the
/// <c>/v1/environment/2-hour-weather-forecast</c> endpoint on data.gov.sg.
/// </remarks>
[QueryType]
public static partial class AreaQueries
{
    /// <summary>
    /// Looks up a single <see cref="Area"/> by its canonical NEA name. Marked with
    /// <c>[Lookup]</c> so Fusion can resolve <see cref="Area"/> entities by name
    /// across federated subgraphs.
    /// </summary>
    /// <param name="name">
    /// The canonical NEA area name to look up (case-insensitive, e.g. "Tampines",
    /// "ang mo kio").
    /// </param>
    /// <param name="client">
    /// The <see cref="Services.WeatherApiClient"/> used to materialise the area and
    /// attach its current 2-hour forecast.
    /// </param>
    /// <returns>
    /// The matching <see cref="Area"/>, or <c>null</c> if no area with that name
    /// exists in the NEA catalogue.
    /// </returns>
    [Lookup]
    public static Area? GetAreaByName(string name, Weather.Services.WeatherApiClient client)
        => client.GetArea(name);

    /// <summary>
    /// Returns every <see cref="Area"/> defined by NEA, each hydrated with its
    /// current 2-hour forecast text where available.
    /// </summary>
    /// <param name="client">
    /// The <see cref="Services.WeatherApiClient"/> used to enumerate areas and
    /// fetch the latest 2-hour forecasts from data.gov.sg.
    /// </param>
    /// <returns>
    /// A read-only list of all NEA areas (currently around 47 sub-zones spanning
    /// the five Singapore regions). Never <c>null</c>; may have missing forecast
    /// text for individual areas if the upstream NEA payload omits them.
    /// </returns>
    public static IReadOnlyList<Area> GetAreas(Weather.Services.WeatherApiClient client)
        => client.GetAllAreas();
}
