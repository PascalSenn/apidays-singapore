using System.Buffers.Text;
using System.Text;
using System.Text.Json.Nodes;

namespace Addresses.Services;

/// <summary>
/// Helpers for encoding the raw fragments a source subgraph knows about an
/// address into a single self-describing identifier, and decoding it back.
/// </summary>
/// <remarks>
/// <para>
/// The on-the-wire format is URL-safe Base64 (RFC 4648 §5, no padding) of a
/// small JSON document with abbreviated keys. The keys are intentionally short
/// to keep IDs compact — a typical encoded address is well under 100 bytes.
/// </para>
/// <para>
/// JSON shape (all fields optional):
/// <code>
/// {
///   "s":  street name,
///   "b":  block identifier,
///   "bn": building name,
///   "p":  6-digit postal code,
///   "lat": latitude (WGS84),
///   "lng": longitude (WGS84)
/// }
/// </code>
/// </para>
/// <para>
/// Source subgraphs are expected to pass through whichever fragments they have.
/// The Addresses subgraph fills in the rest from postal-sector heuristics.
/// </para>
/// </remarks>
public static class AddressKey
{
    /// <summary>
    /// Produces a stable, opaque <see cref="Types.Address"/> id from the raw
    /// fragments a source subgraph has on hand. Whitespace-only and <c>null</c>
    /// inputs are dropped before encoding so that callers do not have to do
    /// their own normalisation.
    /// </summary>
    /// <param name="streetName">Street component, e.g. <c>"Ang Mo Kio Avenue 6"</c>.</param>
    /// <param name="block">HDB / building block, e.g. <c>"123"</c>, <c>"4A"</c>.</param>
    /// <param name="buildingName">Optional named building, e.g. <c>"Tampines Mall"</c>.</param>
    /// <param name="postalCode">Singapore 6-digit postal code.</param>
    /// <param name="latitude">Optional explicit latitude (decimal degrees).</param>
    /// <param name="longitude">Optional explicit longitude (decimal degrees).</param>
    /// <returns>The URL-safe Base64 identifier.</returns>
    public static string Encode(
        string? streetName = null,
        string? block = null,
        string? buildingName = null,
        string? postalCode = null,
        double? latitude = null,
        double? longitude = null)
    {
        var json = new JsonObject();

        if (!string.IsNullOrWhiteSpace(streetName))
        {
            json["s"] = streetName.Trim();
        }
        if (!string.IsNullOrWhiteSpace(block))
        {
            json["b"] = block.Trim();
        }
        if (!string.IsNullOrWhiteSpace(buildingName))
        {
            json["bn"] = buildingName.Trim();
        }
        if (!string.IsNullOrWhiteSpace(postalCode))
        {
            json["p"] = postalCode.Trim();
        }
        if (latitude is { } lat)
        {
            json["lat"] = lat;
        }
        if (longitude is { } lng)
        {
            json["lng"] = lng;
        }

        var bytes = Encoding.UTF8.GetBytes(json.ToJsonString());
        return ToBase64Url(bytes);
    }

    /// <summary>
    /// Decodes an id produced by <see cref="Encode"/>. Returns an empty
    /// <see cref="AddressParts"/> when the id is malformed; the resolver treats
    /// that as an unknown-address fallback rather than throwing.
    /// </summary>
    public static AddressParts Decode(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return AddressParts.Empty;
        }

        byte[] bytes;
        try
        {
            bytes = FromBase64Url(id);
        }
        catch
        {
            return AddressParts.Empty;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(bytes);
        }
        catch
        {
            return AddressParts.Empty;
        }

        if (node is not JsonObject obj)
        {
            return AddressParts.Empty;
        }

        return new AddressParts(
            StreetName: obj["s"]?.GetValue<string>(),
            Block: obj["b"]?.GetValue<string>(),
            BuildingName: obj["bn"]?.GetValue<string>(),
            PostalCode: obj["p"]?.GetValue<string>(),
            Latitude: TryReadDouble(obj["lat"]),
            Longitude: TryReadDouble(obj["lng"]));
    }

    private static double? TryReadDouble(JsonNode? node)
    {
        if (node is null)
        {
            return null;
        }

        try
        {
            return node.GetValue<double>();
        }
        catch
        {
            return null;
        }
    }

    private static string ToBase64Url(byte[] bytes)
    {
        var standard = Convert.ToBase64String(bytes);
        return standard
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static byte[] FromBase64Url(string urlSafe)
    {
        var normalised = urlSafe.Replace('-', '+').Replace('_', '/');
        var padding = normalised.Length % 4;
        if (padding > 0)
        {
            normalised = normalised.PadRight(normalised.Length + (4 - padding), '=');
        }
        return Convert.FromBase64String(normalised);
    }
}

/// <summary>
/// Plain bag of address fragments decoded from an <see cref="Types.Address"/> id.
/// </summary>
/// <param name="StreetName">Street component, if encoded.</param>
/// <param name="Block">Block identifier, if encoded.</param>
/// <param name="BuildingName">Named building, if encoded.</param>
/// <param name="PostalCode">Postal code, if encoded.</param>
/// <param name="Latitude">Explicit latitude, if encoded.</param>
/// <param name="Longitude">Explicit longitude, if encoded.</param>
public sealed record AddressParts(
    string? StreetName,
    string? Block,
    string? BuildingName,
    string? PostalCode,
    double? Latitude,
    double? Longitude)
{
    /// <summary>An <see cref="AddressParts"/> with every field unset — used as the
    /// fallback when an id cannot be decoded.</summary>
    public static AddressParts Empty { get; } = new(null, null, null, null, null, null);
}
