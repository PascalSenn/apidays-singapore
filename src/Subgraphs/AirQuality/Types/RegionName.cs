namespace AirQuality.Types;

/// <summary>
/// Enumerates the cardinal regions used by the Singapore National Environment
/// Agency (NEA) to bucket environmental readings such as PM2.5 and PSI.
/// </summary>
/// <remarks>
/// The values mirror the region keys returned by the data.gov.sg environment
/// APIs (<c>/v1/environment/pm25</c> and <c>/v1/environment/psi</c>), which
/// expose readings keyed by <c>north</c>, <c>south</c>, <c>east</c>,
/// <c>west</c> and <c>central</c>. The names follow the GraphQL convention of
/// SCREAMING_SNAKE_CASE so they map directly to the federated GraphQL enum
/// surface.
/// </remarks>
public enum RegionName
{
    /// <summary>
    /// The northern NEA reporting region of Singapore. Corresponds to the
    /// <c>north</c> key in the data.gov.sg environment payloads.
    /// </summary>
    NORTH,

    /// <summary>
    /// The southern NEA reporting region of Singapore. Corresponds to the
    /// <c>south</c> key in the data.gov.sg environment payloads.
    /// </summary>
    SOUTH,

    /// <summary>
    /// The eastern NEA reporting region of Singapore. Corresponds to the
    /// <c>east</c> key in the data.gov.sg environment payloads.
    /// </summary>
    EAST,

    /// <summary>
    /// The western NEA reporting region of Singapore. Corresponds to the
    /// <c>west</c> key in the data.gov.sg environment payloads.
    /// </summary>
    WEST,

    /// <summary>
    /// The central NEA reporting region of Singapore. Corresponds to the
    /// <c>central</c> key in the data.gov.sg environment payloads and is used
    /// as the default fallback when a region cannot be resolved.
    /// </summary>
    CENTRAL
}
