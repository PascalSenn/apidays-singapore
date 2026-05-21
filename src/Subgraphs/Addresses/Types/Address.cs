using Addresses.Services;

namespace Addresses.Types;

/// <summary>
/// A structured Singapore address. The entity is owned by the Addresses subgraph
/// and federated into other subgraphs via the <c>Id</c> key — any subgraph that
/// returns an <see cref="Address"/> only has to populate <c>Id</c>; the gateway
/// will fetch the remaining fields from this subgraph through the
/// <see cref="AddressQueries.GetAddressById"/> lookup.
/// </summary>
/// <remarks>
/// The <c>Id</c> is a URL-safe Base64 encoding of a tiny JSON payload that captures
/// whatever raw fragments the source subgraph knew about the address (street,
/// block, postal code and — when available — explicit lat/lng). This makes the ID
/// self-describing so the Addresses subgraph can decode it and enrich it without
/// needing a shared database or out-of-band registration.
/// </remarks>
/// <param name="Id">
/// Opaque, deterministic identifier for the address. Two addresses with identical
/// normalised components produce the same <c>Id</c>.
/// </param>
public sealed record Address(string Id)
{
    /// <summary>
    /// The first line of the postal address — typically the block number followed
    /// by the street (e.g. <c>"Block 123 Ang Mo Kio Avenue 6"</c>). Falls back to
    /// the street alone when no block is known.
    /// </summary>
    public string GetLine1(AddressResolver resolver)
        => resolver.Resolve(Id).Line1;

    /// <summary>
    /// Optional secondary line — currently reserved for unit / floor information
    /// (e.g. <c>"#04-12"</c>). Returns <c>null</c> when not applicable.
    /// </summary>
    public string? GetLine2(AddressResolver resolver)
        => resolver.Resolve(Id).Line2;

    /// <summary>
    /// HDB / building block identifier when the address is part of a public
    /// housing estate or numbered development (e.g. <c>"123"</c>, <c>"4A"</c>).
    /// </summary>
    public string? GetBlock(AddressResolver resolver)
        => resolver.Resolve(Id).Block;

    /// <summary>
    /// Optional building or development name (e.g. <c>"The Shoppes at Marina Bay Sands"</c>,
    /// <c>"Tampines Mall"</c>). Returns <c>null</c> for residential or unnamed addresses.
    /// </summary>
    public string? GetBuildingName(AddressResolver resolver)
        => resolver.Resolve(Id).BuildingName;

    /// <summary>
    /// The street name component (e.g. <c>"Ang Mo Kio Avenue 6"</c>).
    /// </summary>
    public string GetStreetName(AddressResolver resolver)
        => resolver.Resolve(Id).StreetName;

    /// <summary>
    /// Singapore 6-digit postal code (e.g. <c>"560123"</c>). May be an empty
    /// string when the source data did not supply one.
    /// </summary>
    public string GetPostalCode(AddressResolver resolver)
        => resolver.Resolve(Id).PostalCode;

    /// <summary>
    /// Singapore planning district / town derived from the postal sector
    /// (first two digits of the postal code) or, when missing, from the
    /// coordinates' nearest area centroid (e.g. <c>"Ang Mo Kio"</c>).
    /// </summary>
    public string GetDistrict(AddressResolver resolver)
        => resolver.Resolve(Id).District;

    /// <summary>
    /// Country, always <c>"Singapore"</c> for this subgraph — provided so clients
    /// can render fully-qualified international-style addresses without special casing.
    /// </summary>
    public string GetCountry(AddressResolver resolver)
        => resolver.Resolve(Id).Country;

    /// <summary>
    /// Full single-line postal representation suitable for display, e.g.
    /// <c>"Block 123 Ang Mo Kio Avenue 6, Singapore 560123"</c>.
    /// </summary>
    public string GetFormatted(AddressResolver resolver)
        => resolver.Resolve(Id).Formatted;

    /// <summary>
    /// Geographic point for the address in WGS84. Coordinates are either the
    /// caller-supplied lat/lng (when the source subgraph had them) or derived
    /// from the postal sector centroid with a deterministic per-id jitter so
    /// distinct addresses inside the same sector spread realistically.
    /// </summary>
    public Location GetLocation(AddressResolver resolver)
        => resolver.Resolve(Id).Location;
}
