// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/cms/color_encoding_cms.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Color;

internal enum JxlColorSpace : uint
{
    Rgb = 0,
    Gray = 1,
    Xyb = 2,
    Unknown = 3,
}

internal enum JxlWhitePoint : uint
{
    D65 = 1,
    Custom = 2,
    E = 10,
    Dci = 11,
}

internal enum JxlPrimaries : uint
{
    Srgb = 1,
    Custom = 2,
    Bt2100 = 9,
    P3 = 11,
}

// The enumerated transfer functions; Gamma stands for a have_gamma encoding, as libjxl's external enum does.
internal enum JxlTransfer : uint
{
    Bt709 = 1,
    Unknown = 2,
    Linear = 8,
    Srgb = 13,
    Pq = 16,
    Dci = 17,
    Hlg = 18,
    Gamma = 65535,
}

internal enum JxlRenderingIntent : uint
{
    Perceptual = 0,
    Relative = 1,
    Saturation = 2,
    Absolute = 3,
}

// A chromaticity as the bitstream stores it: x and y times 1e6.
internal readonly record struct JxlCustomXy(int X, int Y)
{
    private const double Mul = 1e6;

    public (double X, double Y) Value => (X * (1.0 / Mul), Y * (1.0 / Mul));
}

// A ColorEncoding bundle's fields. Gamma is the OETF exponent times 1e7 when Transfer is Gamma. An encoding with
// WantIcc describes nothing beyond its colour space: the ICC profile does.
internal sealed record JxlColorEncoding(
    bool WantIcc,
    JxlColorSpace ColorSpace,
    JxlWhitePoint WhitePoint,
    JxlCustomXy White,
    JxlPrimaries Primaries,
    JxlCustomXy Red,
    JxlCustomXy Green,
    JxlCustomXy Blue,
    JxlTransfer Transfer,
    uint Gamma,
    JxlRenderingIntent RenderingIntent
)
{
    public const uint GammaMul = 10_000_000;

    // sRGB, the all_default encoding.
    public static JxlColorEncoding Srgb { get; } =
        new(
            false,
            JxlColorSpace.Rgb,
            JxlWhitePoint.D65,
            default,
            JxlPrimaries.Srgb,
            default,
            default,
            default,
            JxlTransfer.Srgb,
            0,
            JxlRenderingIntent.Relative
        );

    // ColorEncoding::LinearSRGB.
    public static JxlColorEncoding LinearSrgb(bool gray) =>
        Srgb with
        {
            ColorSpace = gray ? JxlColorSpace.Gray : JxlColorSpace.Rgb,
            Transfer = JxlTransfer.Linear,
        };

    public bool HasPrimaries => ColorSpace is not (JxlColorSpace.Gray or JxlColorSpace.Xyb);

    public double GammaValue => Gamma * (1.0 / GammaMul);

    public (double X, double Y) WhitePointXy =>
        WhitePoint switch
        {
            JxlWhitePoint.Custom => White.Value,
            JxlWhitePoint.D65 => (0.3127, 0.3290),
            JxlWhitePoint.Dci => (0.314, 0.351),
            _ => (1.0 / 3, 1.0 / 3),
        };

    public ((double X, double Y) R, (double X, double Y) G, (double X, double Y) B) PrimariesXy =>
        Primaries switch
        {
            JxlPrimaries.Custom => (Red.Value, Green.Value, Blue.Value),
            JxlPrimaries.Srgb => ((0.639998686, 0.330010138), (0.300003784, 0.600003357), (0.150002046, 0.059997204)),
            JxlPrimaries.Bt2100 => ((0.708, 0.292), (0.170, 0.797), (0.131, 0.046)),
            _ => ((0.680, 0.320), (0.265, 0.690), (0.150, 0.060)),
        };
}
