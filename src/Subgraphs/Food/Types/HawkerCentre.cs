namespace Food.Types;

/// <summary>
/// Represents a Singapore hawker centre sourced from the National Environment Agency (NEA)
/// hawker centres GeoJSON dataset published on data.gov.sg.
/// </summary>
/// <remarks>
/// Each instance maps a single feature from the upstream GeoJSON dataset. The fields are projected
/// from the GeoJSON <c>properties</c> bag and <c>geometry.coordinates</c> tuple:
/// <list type="bullet">
///   <item><description><see cref="Name"/> &lt;- <c>NAME</c></description></item>
///   <item><description><see cref="Status"/> &lt;- <c>STATUS</c></description></item>
///   <item><description><see cref="CookedFoodStalls"/> &lt;- <c>NUMBER_OF_COOKED_FOOD_STALLS</c></description></item>
///   <item><description><see cref="PhotoUrl"/> &lt;- <c>PHOTOURL</c></description></item>
///   <item><description><see cref="Longitude"/>, <see cref="Latitude"/> &lt;- <c>geometry.coordinates</c> (lng, lat)</description></item>
/// </list>
/// </remarks>
/// <param name="Name">
/// Human readable name of the hawker centre as published in the dataset's <c>NAME</c> field
/// (e.g. <c>"Maxwell Food Centre"</c>). May be the string <c>"Unknown"</c> when the upstream
/// dataset omits the value.
/// </param>
/// <param name="Latitude">
/// WGS84 latitude in decimal degrees (positive north of the equator). For Singapore this value is
/// typically between roughly <c>1.20</c> and <c>1.47</c>.
/// </param>
/// <param name="Longitude">
/// WGS84 longitude in decimal degrees (positive east of the prime meridian). For Singapore this
/// value is typically between roughly <c>103.6</c> and <c>104.1</c>.
/// </param>
/// <param name="Status">
/// Operational status of the hawker centre as published in the dataset's <c>STATUS</c> field
/// (e.g. <c>"Existing"</c>, <c>"Proposed"</c>, <c>"Under Construction"</c>). May be the string
/// <c>"Unknown"</c> when the upstream dataset omits the value.
/// </param>
/// <param name="CookedFoodStalls">
/// Number of cooked food stalls hosted at the centre as published in the dataset's
/// <c>NUMBER_OF_COOKED_FOOD_STALLS</c> field. Defaults to <c>0</c> when the upstream value is
/// missing or cannot be parsed.
/// </param>
/// <param name="PhotoUrl">
/// Optional absolute URL of a representative photo as published in the dataset's <c>PHOTOURL</c>
/// field. <see langword="null"/> when the upstream dataset does not provide a photo.
/// </param>
public sealed record HawkerCentre(
    string Name,
    double Latitude,
    double Longitude,
    string Status,
    int CookedFoodStalls,
    string? PhotoUrl);
