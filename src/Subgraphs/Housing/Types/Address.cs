namespace Housing.Types;

/// <summary>
/// Federated reference to a Singapore address. The Housing subgraph only
/// carries the opaque <see cref="Id"/> — every other field on this type is
/// resolved by the Addresses subgraph through the shared Fusion entity.
/// </summary>
/// <param name="Id">
/// Opaque, deterministic identifier produced by encoding the HDB resale
/// transaction's <c>block</c> + <c>street_name</c>. The Addresses subgraph
/// decodes the id to recover those fragments and derive the postal sector,
/// district, and a realistic location.
/// </param>
public sealed record Address(string Id);
