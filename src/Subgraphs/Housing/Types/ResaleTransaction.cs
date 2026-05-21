namespace Housing.Types;

/// <summary>
/// A single HDB resale flat transaction as published by HDB Resale Flat
/// Prices dataset. The dataset is keyed by month and includes one record per
/// completed resale conveyance.
/// </summary>
/// <param name="Month">
/// Transaction month in <c>YYYY-MM</c> form (e.g. <c>"2025-04"</c>). Reflects
/// the month the conveyance was completed, not when the listing was created.
/// </param>
/// <param name="FlatType">
/// HDB flat type code (e.g. <c>"3 ROOM"</c>, <c>"4 ROOM"</c>, <c>"EXECUTIVE"</c>).
/// Includes both flat and maisonette variants.
/// </param>
/// <param name="Address">
/// Federated <see cref="Address"/> reference for the transacted flat. The
/// Housing subgraph supplies only the entity id encoded from the dataset's
/// <c>block</c> + <c>street_name</c> columns; richer fields come from the
/// Addresses subgraph.
/// </param>
/// <param name="StoreyRange">
/// Three-storey window the flat sits in (e.g. <c>"04 TO 06"</c>). HDB
/// anonymises exact floors for privacy.
/// </param>
/// <param name="FloorAreaSqm">Interior floor area in square metres.</param>
/// <param name="ResalePrice">Recorded resale price in Singapore dollars.</param>
/// <param name="RemainingLease">
/// Remaining lease at the date of resale, expressed as a free-text duration
/// (e.g. <c>"61 years 02 months"</c>).
/// </param>
public sealed record ResaleTransaction(
    string Month,
    string FlatType,
    Address Address,
    string StoreyRange,
    float FloorAreaSqm,
    float ResalePrice,
    string RemainingLease);
