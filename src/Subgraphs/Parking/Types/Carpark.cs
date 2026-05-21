namespace Parking.Types;

/// <summary>
/// A single HDB / public carpark in Singapore, joined from two HDB datasets:
/// the static carpark directory (number, street address, geometry, lot type)
/// and the near-real-time availability feed (total / available lots refreshed
/// roughly every minute).
/// </summary>
/// <param name="CarparkNumber">
/// HDB-assigned carpark identifier such as <c>"AM2"</c> or <c>"TM45"</c>.
/// Unique across the country and stable over time.
/// </param>
/// <param name="Address">
/// Federated <see cref="Address"/> reference for the carpark's location.
/// The Parking subgraph supplies only the entity id; richer fields
/// (street, block, postal sector, geographic point) come from the
/// Addresses subgraph.
/// </param>
/// <param name="Latitude">
/// WGS84 latitude of the carpark, converted from SVY21 northing in the
/// source CSV. Kept on <see cref="Carpark"/> for clients that need the
/// coordinate directly without traversing the address relationship.
/// </param>
/// <param name="Longitude">
/// WGS84 longitude of the carpark, converted from SVY21 easting in the
/// source CSV.
/// </param>
/// <param name="TotalLots">
/// Total physical lots in the carpark. Includes the lot type recorded in
/// <see cref="LotType"/>; carparks with separate lot pools (e.g. C + H)
/// appear as multiple <see cref="Carpark"/> records.
/// </param>
/// <param name="AvailableLots">
/// Lots currently free, as reported by the most recent availability poll.
/// </param>
/// <param name="LotType">
/// Lot category code from HDB: <c>"C"</c> = car, <c>"Y"</c> = motorcycle,
/// <c>"H"</c> = heavy vehicle.
/// </param>
/// <param name="CarparkType">
/// Physical type — for example <c>"SURFACE CAR PARK"</c>,
/// <c>"MULTI-STOREY CAR PARK"</c>, or <c>"BASEMENT CAR PARK"</c>.
/// </param>
public sealed record Carpark(
    string CarparkNumber,
    Address Address,
    double Latitude,
    double Longitude,
    int TotalLots,
    int AvailableLots,
    string LotType,
    string CarparkType);
