namespace Education.Types;

/// <summary>
/// A Singapore school as published in the MOE General Information of Schools
/// dataset. Covers MOE-funded primary, secondary, JC and mixed-level schools;
/// excludes international, private and ITE colleges.
/// </summary>
/// <param name="Name">
/// Official school name in title case (e.g. <c>"Ang Mo Kio Primary School"</c>).
/// </param>
/// <param name="Address">
/// Federated <see cref="Address"/> reference for the school's location. The
/// Education subgraph supplies only the entity id encoded from the dataset's
/// <c>address</c> + <c>postal_code</c> columns; richer fields come from the
/// Addresses subgraph.
/// </param>
/// <param name="Level">Education level offered — see <see cref="SchoolLevel"/>.</param>
/// <param name="Zone">
/// MOE administrative zone code (<c>"NORTH"</c>, <c>"SOUTH"</c>, <c>"EAST"</c>,
/// <c>"WEST"</c>). Used by MOE for cross-school programmes and not the same
/// thing as a planning area.
/// </param>
/// <param name="SpecialProgrammes">
/// Programme tags derived from the boolean indicator columns in the source
/// data: <c>"SAP"</c> (Special Assistance Plan), <c>"Autonomous"</c>,
/// <c>"Gifted"</c>, <c>"IP"</c> (Integrated Programme). Empty when the school
/// participates in none.
/// </param>
public sealed record School(
    string Name,
    Address Address,
    SchoolLevel Level,
    string Zone,
    IReadOnlyList<string> SpecialProgrammes);
