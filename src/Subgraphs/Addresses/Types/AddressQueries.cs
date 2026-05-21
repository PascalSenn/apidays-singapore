using Addresses.Services;

namespace Addresses.Types;

/// <summary>
/// Root Query fields exposed by the Addresses subgraph.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="GetAddressById"/> is the Fusion entity lookup: it is marked
/// <c>[Lookup, Internal]</c> so the gateway can resolve federated
/// <see cref="Address"/> references coming from other subgraphs without
/// exposing the lookup itself in the public schema.
/// </para>
/// <para>
/// <see cref="ResolveAddress"/> is the user-facing counterpart — useful for
/// clients that already hold an opaque address id (for example one returned
/// in a previous query) and want to fetch its enriched view.
/// </para>
/// </remarks>
[QueryType]
public static partial class AddressQueries
{
    /// <summary>
    /// Fusion entity lookup for <see cref="Address"/>. Constructs an Address
    /// from its id — the actual field data is resolved lazily by the
    /// <see cref="AddressResolver"/> when individual fields are requested.
    /// </summary>
    /// <param name="id">An opaque address id produced by
    /// <see cref="AddressKey.Encode"/>.</param>
    [Lookup, Internal]
    public static Address? GetAddressById(string id)
        => string.IsNullOrWhiteSpace(id) ? null : new Address(id);

    /// <summary>
    /// Returns the enriched view of an address given its opaque id. Always
    /// succeeds — unknown or malformed ids fall back to a sensible
    /// central-Singapore placeholder so clients never see <c>null</c> from
    /// this entry point.
    /// </summary>
    /// <param name="id">The address id to resolve.</param>
    public static Address ResolveAddress(string id) => new(id);

    /// <summary>
    /// Encodes an ad-hoc address into a stable id without persisting anything.
    /// Useful for clients that want to test how the subgraph will enrich a
    /// hypothetical address before pulling it through a real source subgraph.
    /// </summary>
    /// <param name="streetName">Street component, e.g. <c>"Orchard Road"</c>.</param>
    /// <param name="block">Optional block identifier.</param>
    /// <param name="buildingName">Optional named building.</param>
    /// <param name="postalCode">Optional 6-digit postal code.</param>
    public static Address EncodeAddress(
        string streetName,
        string? block = null,
        string? buildingName = null,
        string? postalCode = null)
    {
        var id = AddressKey.Encode(streetName, block, buildingName, postalCode);
        return new Address(id);
    }
}
