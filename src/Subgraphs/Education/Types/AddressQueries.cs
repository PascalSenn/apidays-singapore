namespace Education.Types;

/// <summary>
/// Federation entity resolver registration for <see cref="Address"/> in the
/// Education subgraph. The lookup is <c>Internal</c> — it does not appear in
/// the public schema; the Fusion gateway calls it when it needs to materialise
/// an Address reference produced by this subgraph.
/// </summary>
[QueryType]
public static partial class AddressQueries
{
    /// <summary>
    /// Fusion entity resolver for <see cref="Address"/>. Receives the opaque
    /// id and reconstructs the minimal entity record — every other Address
    /// field is owned by the Addresses subgraph.
    /// </summary>
    /// <param name="id">The opaque address id encoded by
    /// <see cref="Education.Data.AddressId.Encode"/>.</param>
    [Lookup, Internal]
    public static Address? GetAddressById(string id)
        => string.IsNullOrWhiteSpace(id) ? null : new Address(id);
}
