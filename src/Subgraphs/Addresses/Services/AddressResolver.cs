using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Hashing;
using System.Text;
using Location = Addresses.Types.Location;

namespace Addresses.Services;

using Addresses.Types;

/// <summary>
/// Turns an opaque <see cref="Address"/> id into a fully populated
/// <see cref="ResolvedAddress"/>. The resolver is the single place where
/// "what does this address look like" logic lives — every field on
/// <see cref="Address"/> ultimately reads through here.
/// </summary>
/// <remarks>
/// <para>
/// Resolution is a four-step process:
/// </para>
/// <list type="number">
///   <item><see cref="AddressKey.Decode"/> the id back into the raw fragments
///   that a source subgraph encoded.</item>
///   <item>Pick a <see cref="PostalSector"/> — by postal code when one is
///   present, otherwise by nearest centroid to a supplied lat/lng,
///   otherwise the central-Singapore fallback.</item>
///   <item>Compute a deterministic jitter from the id so that distinct
///   addresses inside the same sector spread out by roughly ±500&#160;m
///   instead of all landing on the centroid.</item>
///   <item>Synthesise display strings (Line1, Formatted, …) from whatever
///   fragments survived decoding.</item>
/// </list>
/// <para>
/// Results are memoised in a <see cref="ConcurrentDictionary{TKey, TValue}"/>:
/// resolution is cheap but called once per field on the entity, so caching
/// keeps the per-request cost flat at O(fields-queried).
/// </para>
/// </remarks>
public sealed class AddressResolver
{
    private const double JitterRangeDegrees = 0.0045; // ≈ 500 m at the equator
    private readonly ConcurrentDictionary<string, ResolvedAddress> _cache = new();

    /// <summary>
    /// Resolves the address described by <paramref name="id"/>, using
    /// cached results on subsequent calls with the same id.
    /// </summary>
    public ResolvedAddress Resolve(string id) => _cache.GetOrAdd(id, ResolveCore);

    private static ResolvedAddress ResolveCore(string id)
    {
        var parts = AddressKey.Decode(id);

        var sector = PickSector(parts);
        var location = BuildLocation(id, parts, sector);
        var streetName = parts.StreetName?.Trim() ?? sector.District;
        var block = string.IsNullOrWhiteSpace(parts.Block) ? null : parts.Block!.Trim();
        var buildingName = string.IsNullOrWhiteSpace(parts.BuildingName) ? null : parts.BuildingName!.Trim();
        var postalCode = parts.PostalCode?.Trim() ?? string.Empty;

        var line1 = block is null ? streetName : $"Block {block} {streetName}";
        var formatted = BuildFormatted(line1, buildingName, postalCode);

        return new ResolvedAddress(
            Line1: line1,
            Line2: null,
            Block: block,
            BuildingName: buildingName,
            StreetName: streetName,
            PostalCode: postalCode,
            District: sector.District,
            Country: "Singapore",
            Formatted: formatted,
            Location: location);
    }

    private static PostalSector PickSector(AddressParts parts)
    {
        if (!string.IsNullOrWhiteSpace(parts.PostalCode))
        {
            return PostalSectorAtlas.Lookup(parts.PostalCode);
        }
        if (parts.Latitude is { } lat && parts.Longitude is { } lng)
        {
            return PostalSectorAtlas.LookupByCoordinates(lat, lng);
        }
        return PostalSectorAtlas.Lookup(null);
    }

    private static Location BuildLocation(string id, AddressParts parts, PostalSector sector)
    {
        double lat, lng;
        if (parts.Latitude is { } explicitLat && parts.Longitude is { } explicitLng)
        {
            lat = explicitLat;
            lng = explicitLng;
        }
        else
        {
            var (jitterLat, jitterLng) = DeterministicJitter(id);
            lat = sector.Latitude + jitterLat;
            lng = sector.Longitude + jitterLng;
        }

        var formatted = string.Create(CultureInfo.InvariantCulture, $"{lat:F6}, {lng:F6}");
        return new Location(lat, lng, formatted);
    }

    /// <summary>
    /// Hashes the id to produce two reproducible offsets in
    /// <c>[-JitterRangeDegrees, +JitterRangeDegrees]</c>. Using XxHash64
    /// keeps this allocation-free and fast — we just need spread, not crypto.
    /// </summary>
    private static (double Lat, double Lng) DeterministicJitter(string id)
    {
        var hash = XxHash64.HashToUInt64(Encoding.UTF8.GetBytes(id));
        var hi = (uint)(hash >> 32);
        var lo = (uint)(hash & 0xFFFF_FFFF);

        var latUnit = (hi / (double)uint.MaxValue) * 2 - 1; // [-1, +1]
        var lngUnit = (lo / (double)uint.MaxValue) * 2 - 1;

        return (latUnit * JitterRangeDegrees, lngUnit * JitterRangeDegrees);
    }

    private static string BuildFormatted(string line1, string? buildingName, string postalCode)
    {
        var sb = new StringBuilder();
        if (buildingName is not null)
        {
            sb.Append(buildingName).Append(", ");
        }
        sb.Append(line1).Append(", Singapore");
        if (!string.IsNullOrEmpty(postalCode))
        {
            sb.Append(' ').Append(postalCode);
        }
        return sb.ToString();
    }
}

/// <summary>
/// Fully realised view of an <see cref="Address"/> — the value returned by
/// <see cref="AddressResolver.Resolve"/> and read by every field resolver on
/// the <see cref="Address"/> type.
/// </summary>
/// <param name="Line1">First address line, e.g. <c>"Block 123 Ang Mo Kio Avenue 6"</c>.</param>
/// <param name="Line2">Optional second line (unit / floor info).</param>
/// <param name="Block">Block identifier when present.</param>
/// <param name="BuildingName">Named building when present.</param>
/// <param name="StreetName">Street component.</param>
/// <param name="PostalCode">6-digit postal code (may be empty).</param>
/// <param name="District">Singapore district / town name.</param>
/// <param name="Country">Always <c>"Singapore"</c>.</param>
/// <param name="Formatted">Single-line postal representation.</param>
/// <param name="Location">WGS84 geographic point.</param>
public sealed record ResolvedAddress(
    string Line1,
    string? Line2,
    string? Block,
    string? BuildingName,
    string StreetName,
    string PostalCode,
    string District,
    string Country,
    string Formatted,
    Location Location);
