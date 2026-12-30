using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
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
            "jpeg" or "tga" => 65_535,
            "ico" or "cur" => 256,
            "png" => int.MaxValue,
            _ => null,
        };

    // BMP writes 32 bits whenever the pixels carry alpha and PNM writes P7 for an alpha format, so only JPEG, a bare JPEG
    // 2000 codestream and a format with no alpha channel (BMP 24-bit, PNM P5/P6) lose it. options: the output's, or null.
    public static bool CarriesAlpha(string formatId, PixelFormat format, EncoderOptions? options) =>
        formatId != "jpeg" && !IsBareCodestream(options) && format.AlphaMode != AlphaMode.None;

    // Whether the options ask for a file of pixels alone, which its encoder refuses to give alpha, a profile or metadata.
    public static bool IsBareCodestream(EncoderOptions? options) =>
        options is Jpeg2000EncoderOptions { Container: Jpeg2000Container.Codestream };
}
