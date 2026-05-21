namespace Demographics.Types;

/// <summary>
/// Resident population breakdown for a single Singapore planning area,
/// projected onto the resident-by-ethnicity and resident-by-sex categories
/// published by the Singapore Department of Statistics (SingStat) via the
/// data.gov.sg <c>Resident Population</c> dataset.
/// </summary>
/// <remarks>
/// All counts are <i>resident</i> headcounts (Singapore citizens and
/// permanent residents combined) and exclude foreign workforce. Figures are
/// aggregated to the planning-area level: for the synthetic <c>City</c> area
/// the values are summed across the constituent core planning areas
/// (Downtown Core, Outram, Rochor, Museum, Singapore River, Straits View).
/// The ethnicity and sex sub-totals are independent partitions of
/// <see cref="Total"/> and should each individually sum back to it (subject
/// to SingStat rounding).
/// </remarks>
/// <param name="Total">
/// Total resident headcount for the planning area. The sum of
/// <see cref="Chinese"/>, <see cref="Malay"/>, <see cref="Indian"/> and
/// <see cref="Others"/>, and equivalently of <see cref="Male"/> and
/// <see cref="Female"/>, subject to SingStat rounding.
/// </param>
/// <param name="Chinese">
/// Number of residents recorded under the Chinese ethnic group in the
/// SingStat resident-by-ethnicity classification.
/// </param>
/// <param name="Malay">
/// Number of residents recorded under the Malay ethnic group in the
/// SingStat resident-by-ethnicity classification.
/// </param>
/// <param name="Indian">
/// Number of residents recorded under the Indian ethnic group in the
/// SingStat resident-by-ethnicity classification.
/// </param>
/// <param name="Others">
/// Number of residents recorded under the "Others" ethnic group, which
/// covers all residents not classified as Chinese, Malay or Indian.
/// </param>
/// <param name="Male">
/// Number of male residents in the planning area.
/// </param>
/// <param name="Female">
/// Number of female residents in the planning area.
/// </param>
public sealed record Population(int Total, int Chinese, int Malay, int Indian, int Others, int Male, int Female)
{
    /// <summary>
    /// Human-readable density bucket derived from the resident
    /// <see cref="Total"/>. Returns <c>"High density"</c> for 200 000 or more
    /// residents, <c>"Medium density"</c> for 100 000-199 999 residents and
    /// <c>"Low density"</c> otherwise.
    /// </summary>
    /// <remarks>
    /// The thresholds are illustrative buckets chosen for this demo platform
    /// and are not an official SingStat or URA classification. They use
    /// absolute headcount rather than persons-per-square-kilometre because
    /// planning-area land area is not exposed by this subgraph.
    /// </remarks>
    public string DensityDescription => Total switch
    {
        >= 200000 => "High density",
        >= 100000 => "Medium density",
        _ => "Low density"
    };
}
