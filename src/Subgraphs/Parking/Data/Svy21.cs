namespace Parking.Data;

/// <summary>
/// Converts coordinates from SVY21 (Singapore's national projected
/// coordinate system) to WGS84 geographic coordinates. The HDB carpark
/// directory CSV from data.gov.sg ships its <c>x_coord</c> / <c>y_coord</c>
/// fields in SVY21 metres, which must be reprojected before they can be
/// exposed as latitude / longitude.
/// </summary>
/// <remarks>
/// Implements the standard Transverse Mercator inverse projection using the
/// WGS84 ellipsoid and SVY21's published origin, false offsets, and unit
/// scale factor (see SLA's <i>SVY21 Projection Parameters</i>). The series
/// expansion is good to sub-millimetre accuracy across Singapore — far
/// better than the precision of the source coordinates.
/// </remarks>
public static class Svy21
{
    // WGS84 ellipsoid parameters
    private const double SemiMajorAxis = 6378137.0;
    private const double Flattening = 1.0 / 298.257223563;

    // SVY21 projection parameters
    private const double OriginLatDeg = 1.366666667;
    private const double OriginLonDeg = 103.8333333;
    private const double FalseNorthing = 38744.572;
    private const double FalseEasting = 28001.642;
    private const double ScaleFactor = 1.0;

    // Derived constants
    private static readonly double _semiMinorAxis = SemiMajorAxis * (1 - Flattening);
    private static readonly double _e2 = 2 * Flattening - Flattening * Flattening;
    private static readonly double _e4 = _e2 * _e2;
    private static readonly double _e6 = _e4 * _e2;
    private static readonly double _a0 = 1 - _e2 / 4 - 3 * _e4 / 64 - 5 * _e6 / 256;
    private static readonly double _a2 = 3.0 / 8 * (_e2 + _e4 / 4 + 15 * _e6 / 128);
    private static readonly double _a4 = 15.0 / 256 * (_e4 + 3 * _e6 / 4);
    private static readonly double _a6 = 35 * _e6 / 3072;
    private static readonly double _originLatRad = OriginLatDeg * Math.PI / 180;
    private static readonly double _originLonRad = OriginLonDeg * Math.PI / 180;
    private static readonly double _m0 = CalcM(_originLatRad);

    /// <summary>
    /// Inverse-projects an SVY21 (northing, easting) pair into WGS84
    /// (latitude, longitude). Use this on the <c>y_coord</c> / <c>x_coord</c>
    /// columns of the HDB carpark directory CSV to obtain coordinates
    /// suitable for <see cref="Types.Carpark.Latitude"/> /
    /// <see cref="Types.Carpark.Longitude"/>.
    /// </summary>
    /// <param name="northing">
    /// SVY21 northing in metres (the dataset's <c>y_coord</c> column).
    /// </param>
    /// <param name="easting">
    /// SVY21 easting in metres (the dataset's <c>x_coord</c> column).
    /// </param>
    /// <returns>
    /// A tuple of <c>Lat</c> and <c>Lng</c> in WGS84 decimal degrees.
    /// </returns>
    public static (double Lat, double Lng) ToWgs84(double northing, double easting)
    {
        var y = northing - FalseNorthing;
        var x = easting - FalseEasting;

        var mPrime = _m0 + y / ScaleFactor;
        var n = (SemiMajorAxis - _semiMinorAxis) / (SemiMajorAxis + _semiMinorAxis);
        var n2 = n * n;
        var n3 = n2 * n;
        var n4 = n2 * n2;

        var sigma = mPrime / (SemiMajorAxis * (1 + n2 / 4 + n4 / 64));

        var latPrime = sigma
            + (3 * n / 2 - 27 * n3 / 32) * Math.Sin(2 * sigma)
            + (21 * n2 / 16 - 55 * n4 / 32) * Math.Sin(4 * sigma)
            + (151 * n3 / 96) * Math.Sin(6 * sigma)
            + (1097 * n4 / 512) * Math.Sin(8 * sigma);

        var sinLatPrime = Math.Sin(latPrime);
        var sin2 = sinLatPrime * sinLatPrime;

        var rho = SemiMajorAxis * (1 - _e2) / Math.Pow(1 - _e2 * sin2, 1.5);
        var nu = SemiMajorAxis / Math.Sqrt(1 - _e2 * sin2);

        var tanLatPrime = Math.Tan(latPrime);
        var t = tanLatPrime * tanLatPrime;

        var ePrime2 = _e2 / (1 - _e2);
        var cosLatPrime = Math.Cos(latPrime);
        var c = ePrime2 * cosLatPrime * cosLatPrime;

        var d = x / (nu * ScaleFactor);
        var d2 = d * d;
        var d3 = d2 * d;
        var d4 = d2 * d2;
        var d5 = d4 * d;
        var d6 = d3 * d3;

        var lat = latPrime
            - nu * tanLatPrime / rho * (
                d2 / 2
                - (5 + 3 * t + 10 * c - 4 * c * c - 9 * ePrime2) * d4 / 24
                + (61 + 90 * t + 298 * c + 45 * t * t - 252 * ePrime2 - 3 * c * c) * d6 / 720);

        var lng = _originLonRad + (
            d
            - (1 + 2 * t + c) * d3 / 6
            + (5 - 2 * c + 28 * t - 3 * c * c + 8 * ePrime2 + 24 * t * t) * d5 / 120)
            / cosLatPrime;

        return (lat * 180 / Math.PI, lng * 180 / Math.PI);
    }

    private static double CalcM(double lat)
    {
        return SemiMajorAxis * (
            _a0 * lat
            - _a2 * Math.Sin(2 * lat)
            + _a4 * Math.Sin(4 * lat)
            - _a6 * Math.Sin(6 * lat));
    }
}
