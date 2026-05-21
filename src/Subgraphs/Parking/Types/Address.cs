namespace Parking.Types;

/// <summary>
/// Federated reference to a Singapore address. The Parking subgraph only
/// carries the opaque <see cref="Id"/> — every other field on this type is
/// resolved by the Addresses subgraph through the shared Fusion entity.
/// </summary>
/// <param name="Id">
/// Opaque, deterministic identifier produced by encoding the carpark's
/// raw address text together with its WGS84 coordinates. The Addresses
/// subgraph decodes the id to recover the original fragments and to derive
/// the postal sector, district, and a realistic location.
/// </param>
public sealed record Address(string Id);
