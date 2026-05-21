namespace AirQuality.Types;

/// <summary>
/// Hot Chocolate query-type extensions contributed by the AirQuality subgraph.
/// </summary>
/// <remarks>
/// This partial class is decorated with <c>[QueryType]</c> so the
/// HotChocolate.Types.Analyzers source generator wires its public static
/// methods into the federated <c>Query</c> root. The subgraph exposes two
/// entry points: a Fusion <c>@lookup</c> for <see cref="Region"/> resolution
/// and a top-level UV-index query.
/// </remarks>
/// <example>
/// Example GraphQL query against this subgraph:
/// <code>
/// query {
///   uvIndex { value descriptor timestamp }
/// }
/// </code>
/// </example>
[QueryType]
public static partial class RegionQueries
{
    /// <summary>
    /// Federation lookup that materialises a <see cref="Region"/> from its
    /// <see cref="RegionName"/> key. Marked <c>[Internal]</c> so it is
    /// available to the Fusion gateway for entity resolution but is not
    /// exposed on the public schema.
    /// </summary>
    /// <param name="name">
    /// The cardinal NEA region identifier (see <see cref="RegionName"/>).
    /// </param>
    /// <returns>
    /// A non-null <see cref="Region"/> with the supplied <paramref name="name"/>.
    /// The signature is nullable to match the federation lookup contract,
    /// but in practice this overload never returns <see langword="null"/>.
    /// </returns>
    [Lookup, Internal]
    public static Region? GetRegionByName(RegionName name) => new(name);

    /// <summary>
    /// Returns the latest island-wide UV-index reading published by NEA via
    /// data.gov.sg.
    /// </summary>
    /// <param name="client">
    /// The injected <see cref="AirQuality.Services.AirQualityApiClient"/> used
    /// to read from the NEA UV-index endpoint (or the local on-disk fixture
    /// when running offline).
    /// </param>
    /// <returns>
    /// The most recent <see cref="UvIndex"/>, or <see langword="null"/> when
    /// no reading is currently available. The UV value is dimensionless and
    /// typically ranges from 0 to 11+.
    /// </returns>
    public static UvIndex? GetUvIndex(AirQuality.Services.AirQualityApiClient client)
        => client.GetUvIndex();
}
