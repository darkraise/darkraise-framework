using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Serving;

internal static class ServingFormatLimits
{
    public static int? MaxSide(string formatId) =>
        formatId switch
        {
            "webp" => 16_383,
            "gif" => 65_535,
            "avif" => 65_536,
            "heic" => 1_048_576,
            "jpeg" => 65_535,
            "png" => int.MaxValue,
            _ => null,
        };

    // BMP writes 32 bits whenever the pixels carry alpha and PNM writes P7 for an alpha format, so only JPEG and a
    // format with no alpha channel (BMP 24-bit, PNM P5/P6) lose it.
    public static bool CarriesAlpha(string formatId, PixelFormat format) =>
        formatId != "jpeg" && format.AlphaMode != AlphaMode.None;
}
