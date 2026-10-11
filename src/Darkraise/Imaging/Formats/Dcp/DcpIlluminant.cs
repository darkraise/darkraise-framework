namespace Darkraise.Imaging.Formats.Dcp;

/// <summary>
/// Maps a DNG CalibrationIlluminant code (the EXIF LightSource enumeration DNG reuses for
/// <c>Illuminant1</c>/<c>Illuminant2</c>) to a correlated colour temperature in kelvin, the way Adobe's
/// DNG SDK does in <c>dng_temperature.cpp</c>'s <c>IlluminantToTemperature</c>.
/// </summary>
/// <remarks>
/// The DNG SDK itself is not present in this repository. The named illuminants below (codes 1, 3, 4, 9,
/// 17-24) are unambiguous by definition -- Standard A and Tungsten are both 2850 K, D50/D55/D65/D75 are
/// their own numbers -- and the code-to-name mapping was cross-checked against the EXIF LightSource
/// enumeration in <c>C:\Repositories\Community\LibRaw\libraw\libraw_const.h</c>'s
/// <c>LibRaw_whitebalance_code</c> (<c>LIBRAW_WBI_*</c>).
///
/// <para>The five numbered fluorescent sub-types (12-16) carry an explicit kelvin range in that same
/// header's comment block (reproduced on each case below); this table uses each range's midpoint.
/// Generic code 2 ("Fluorescent") is the one entry that is NOT a sourced range midpoint: EXIF scopes a
/// range to each of codes 12-16 but leaves plain code 2 unscoped, so there is no range to take a
/// midpoint of. It is approximated at 4200 K -- the Cool White Fluorescent (code 14) midpoint -- as the
/// closest labelled stand-in, since that is the fluorescent type most often meant by an unqualified
/// "fluorescent" reading. Adobe's own profiles calibrate only against codes 17 and 21 (see
/// <c>DcpReaderTests.AProfileCarriesItsIdentityAndIlluminants</c>), so this branch guards against
/// third-party profiles rather than serving any path a shipped Adobe profile exercises.</para>
/// </remarks>
public static class DcpIlluminant
{
    /// <summary>
    /// Returns the correlated colour temperature for <paramref name="exifCode"/>, or null when the
    /// code names no single temperature: 0 (Unknown), 255 (Other), and every code this table does not
    /// list.
    /// </summary>
    public static double? TemperatureFor(int exifCode) =>
        exifCode switch
        {
            17 or 3 => 2850.0, // Standard A; Tungsten
            24 => 3200.0, // ISO studio tungsten
            23 => 5000.0, // D50
            20 or 1 or 9 or 4 or 18 => 5500.0, // D55; Daylight; Fine weather; Flash; Standard B
            21 or 19 or 10 => 6500.0, // D65; Standard C; Cloudy
            22 or 11 => 7500.0, // D75; Shade
            12 => 6400.0, // FL-D, daylight fluorescent: EXIF range 5700-7100 K, midpoint
            13 => 5000.0, // FL-N, day white fluorescent: EXIF range 4600-5400 K, midpoint
            14 => 4200.0, // FL-W, cool white fluorescent: EXIF range 3900-4500 K, midpoint
            15 => 3450.0, // FL-WW, white fluorescent: EXIF range 3200-3700 K, midpoint
            16 => 2925.0, // FL-L, soft/warm white fluorescent: EXIF range 2600-3250 K, midpoint
            2 => 4200.0, // Fluorescent (generic, unscoped): approximated at the FL-W midpoint above
            _ => null,
        };
}
