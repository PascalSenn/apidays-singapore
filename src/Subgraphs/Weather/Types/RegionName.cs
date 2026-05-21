namespace Weather.Types;

/// <summary>
/// Identifies one of the five compass-style regions used by Singapore's National
/// Environment Agency (NEA) to publish 24-hour weather forecasts on data.gov.sg.
/// </summary>
/// <remarks>
/// The region keys map directly onto the <c>regions</c> dictionary returned by the
/// NEA <c>/v1/environment/24-hour-weather-forecast</c> endpoint (north, south, east,
/// west, central).
/// </remarks>
public enum RegionName
{
    /// <summary>
    /// The northern region of Singapore (e.g. Woodlands, Sembawang, Yishun, Mandai).
    /// </summary>
    NORTH,

    /// <summary>
    /// The southern region of Singapore (e.g. Bukit Merah, Sentosa, Marine Parade, City).
    /// </summary>
    SOUTH,

    /// <summary>
    /// The eastern region of Singapore (e.g. Changi, Tampines, Bedok, Pasir Ris).
    /// </summary>
    EAST,

    /// <summary>
    /// The western region of Singapore (e.g. Jurong East, Jurong West, Tuas, Clementi).
    /// </summary>
    WEST,

    /// <summary>
    /// The central region of Singapore (e.g. Toa Payoh, Bishan, Novena, Ang Mo Kio).
    /// </summary>
    CENTRAL
}
