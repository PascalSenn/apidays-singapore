using System.Text;
using System.Text.Json.Nodes;

namespace Education.Data;

/// <summary>
/// Encodes the raw fragments of a Singapore address into the opaque,
/// self-describing identifier expected by the Addresses subgraph.
/// </summary>
/// <remarks>
/// The encoding is a URL-safe Base64 (no padding) of a small JSON document
/// using short keys: <c>s</c> = street name, <c>b</c> = block,
/// <c>p</c> = postal code, <c>lat</c> / <c>lng</c> = explicit coordinates.
/// The Addresses subgraph implements the matching decoder, so any subgraph
/// that emits an <see cref="Types.Address"/> only needs <see cref="Encode"/>.
/// </remarks>
internal static class AddressId
{
    /// <summary>
    /// Produces a stable id for an address given whichever fragments the
    /// source data supplied. Whitespace-only inputs are dropped before
    /// encoding so callers can pass raw fields without pre-trimming.
    /// </summary>
    public static string Encode(
        string? streetName = null,
        string? block = null,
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
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
