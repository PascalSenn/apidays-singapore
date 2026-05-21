namespace Education.Types;

/// <summary>
/// Federated reference to a Singapore address. The Education subgraph only
/// carries the opaque <see cref="Id"/> — every other field on this type is
/// resolved by the Addresses subgraph through the shared Fusion entity.
/// </summary>
/// <param name="Id">
/// Opaque, deterministic identifier produced by encoding the school's raw
/// street address and 6-digit postal code. The Addresses subgraph decodes
/// the id to recover those fragments and derive postal sector, district,
/// and a realistic location.
/// </param>
public sealed record Address(string Id);
