using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.JpegXl;

/// <summary>The colour space a JPEG XL colour encoding names.</summary>
public enum JpegXlColorSpace
{
    /// <summary>Three colour channels.</summary>
    Rgb = 0,

    /// <summary>One gray channel.</summary>
    Gray = 1,

    /// <summary>The XYB space itself.</summary>
    Xyb = 2,

    /// <summary>A space only the ICC profile describes.</summary>
    Unknown = 3,
}

/// <summary>The white point of a JPEG XL colour encoding.</summary>
public enum JpegXlWhitePoint
{
    /// <summary>CIE Standard Illuminant D65.</summary>
    D65 = 1,

    /// <summary>The chromaticity in <see cref="JpegXlColorEncoding.WhitePointXy"/>.</summary>
    Custom = 2,

    /// <summary>CIE Standard Illuminant E (equal energy).</summary>
    E = 10,

    /// <summary>The DCI-P3 white point.</summary>
    Dci = 11,
}

/// <summary>The primaries of a JPEG XL colour encoding.</summary>
public enum JpegXlPrimaries
{
    /// <summary>The sRGB (ITU-R BT.709) primaries.</summary>
    Srgb = 1,

    /// <summary>The chromaticities in <see cref="JpegXlColorEncoding.Red"/>, <see cref="JpegXlColorEncoding.Green"/> and <see cref="JpegXlColorEncoding.Blue"/>.</summary>
    Custom = 2,

    /// <summary>The ITU-R BT.2100 (BT.2020) primaries.</summary>
    Bt2100 = 9,

    /// <summary>The DCI-P3 primaries.</summary>
    P3 = 11,
}

/// <summary>The transfer function of a JPEG XL colour encoding.</summary>
public enum JpegXlTransferFunction
{
    /// <summary>ITU-R BT.709.</summary>
    Bt709 = 1,

    /// <summary>Not known; only an ICC profile describes it.</summary>
    Unknown = 2,

    /// <summary>Linear light.</summary>
    Linear = 8,

    /// <summary>The sRGB curve.</summary>
    Srgb = 13,

    /// <summary>SMPTE ST 2084 perceptual quantizer.</summary>
    Pq = 16,

    /// <summary>DCI, gamma 2.6.</summary>
    Dci = 17,

    /// <summary>Hybrid log-gamma.</summary>
    Hlg = 18,

    /// <summary>A pure gamma curve with exponent <see cref="JpegXlColorEncoding.Gamma"/>.</summary>
    Gamma = 65535,
}

/// <summary>The rendering intent of a JPEG XL colour encoding.</summary>
public enum JpegXlRenderingIntent
{
    /// <summary>Perceptual.</summary>
    Perceptual = 0,

    /// <summary>Media-relative colorimetric.</summary>
    Relative = 1,

    /// <summary>Saturation.</summary>
    Saturation = 2,

    /// <summary>ICC-absolute colorimetric.</summary>
    Absolute = 3,
}

/// <summary>
/// The colour encoding a JPEG XL file states. When <see cref="HasIccProfile"/> is true the embedded ICC profile is the
/// description and only <see cref="ColorSpace"/> is meaningful; otherwise the encoding is enumerated and the codec
/// synthesises its profile as libjxl does.
/// </summary>
public sealed record JpegXlColorEncoding
{
    /// <summary>Creates an empty description, filled in with an object initializer.</summary>
    public JpegXlColorEncoding() { }

    /// <summary>Whether the file embeds an ICC profile in place of an enumerated encoding.</summary>
    public required bool HasIccProfile { get; init; }

    /// <summary>The colour space.</summary>
    public required JpegXlColorSpace ColorSpace { get; init; }

    /// <summary>The white point.</summary>
    public required JpegXlWhitePoint WhitePoint { get; init; }

    /// <summary>The white point's CIE xy chromaticity.</summary>
    public required PointD WhitePointXy { get; init; }

    /// <summary>The primaries; <see cref="JpegXlPrimaries.Srgb"/> for gray and XYB, which have none.</summary>
    public required JpegXlPrimaries Primaries { get; init; }

    /// <summary>The red primary's CIE xy chromaticity.</summary>
    public required PointD Red { get; init; }

    /// <summary>The green primary's CIE xy chromaticity.</summary>
    public required PointD Green { get; init; }

    /// <summary>The blue primary's CIE xy chromaticity.</summary>
    public required PointD Blue { get; init; }

    /// <summary>The transfer function.</summary>
    public required JpegXlTransferFunction TransferFunction { get; init; }

    /// <summary>The encoding exponent (for example 1/2.2) when <see cref="TransferFunction"/> is <see cref="JpegXlTransferFunction.Gamma"/>, else 0.</summary>
    public required double Gamma { get; init; }

    /// <summary>The rendering intent.</summary>
    public required JpegXlRenderingIntent RenderingIntent { get; init; }
}
