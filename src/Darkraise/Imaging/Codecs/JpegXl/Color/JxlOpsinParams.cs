// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/cms/opsin_params.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Color;

// The constants that define the XYB colour space, and the defaults of the CustomTransformData bundle's opsin inverse
// matrix (image_metadata.cc's OpsinInverseMatrix::VisitFields).
internal static class JxlOpsinParams
{
    public const float M02 = 0.078f;
    public const float M00 = 0.30f;
    public const float M01 = 1.0f - M02 - M00;

    public const float M12 = 0.078f;
    public const float M10 = 0.23f;
    public const float M11 = 1.0f - M12 - M10;

    public const float M20 = 0.24342268924547819f;
    public const float M21 = 0.20476744424496821f;
    public const float M22 = 1.0f - M20 - M21;

    public const float BScale = 1.0f;
    public const float YToBRatio = 1.0f;
    public const float BToYRatio = 1.0f / YToBRatio;

    public const float OpsinAbsorbanceBias0 = 0.0037930732552754493f;
    public const float OpsinAbsorbanceBias1 = OpsinAbsorbanceBias0;
    public const float OpsinAbsorbanceBias2 = OpsinAbsorbanceBias0;

    public const float ScaledXybOffset0 = 0.015386134f;
    public const float ScaledXybOffset1 = 0.0f;
    public const float ScaledXybOffset2 = 0.27770459f;

    public const float ScaledXybScale0 = 22.995788804f;
    public const float ScaledXybScale1 = 1.183000077f;
    public const float ScaledXybScale2 = 1.502141333f;

    public const float XybOffset0 = ScaledXybOffset0 + ScaledXybOffset1;
    public const float XybOffset1 = ScaledXybOffset1 - ScaledXybOffset0 + (1.0f / ScaledXybScale0);
    public const float XybOffset2 = ScaledXybOffset1 + ScaledXybOffset2;

    public const float XybScale0 = ScaledXybScale0 * ScaledXybScale1 / (ScaledXybScale0 + ScaledXybScale1);
    public const float XybScale1 = ScaledXybScale0 * ScaledXybScale1 / (ScaledXybScale0 + ScaledXybScale1);
    public const float XybScale2 = ScaledXybScale1 * ScaledXybScale2 / (ScaledXybScale1 + ScaledXybScale2);

    // Row-major, frozen.
    public static ReadOnlySpan<float> OpsinAbsorbanceMatrix => [M00, M01, M02, M10, M11, M12, M20, M21, M22];

    // The inverse of OpsinAbsorbanceMatrix as the specification gives it, row-major.
    public static ReadOnlySpan<float> DefaultInverseOpsinMatrix =>
        [
            11.031566901960783f,
            -9.866943921568629f,
            -0.16462299647058826f,
            -3.254147380392157f,
            4.418770392156863f,
            -0.16462299647058826f,
            -3.6588512862745097f,
            2.7129230470588235f,
            1.9459282392156863f,
        ];

    public static ReadOnlySpan<float> OpsinAbsorbanceBias => [OpsinAbsorbanceBias0, OpsinAbsorbanceBias1, OpsinAbsorbanceBias2];

    // kNegOpsinAbsorbanceBiasRGB, whose fourth entry is 1.
    public static ReadOnlySpan<float> NegOpsinAbsorbanceBiasRgb =>
        [-OpsinAbsorbanceBias0, -OpsinAbsorbanceBias1, -OpsinAbsorbanceBias2, 1.0f];

    // The default opsin_biases: the first three entries of kNegOpsinAbsorbanceBiasRGB.
    public static ReadOnlySpan<float> DefaultOpsinBiases => [-OpsinAbsorbanceBias0, -OpsinAbsorbanceBias1, -OpsinAbsorbanceBias2];

    // The default quant_biases: quantizer.h's kDefaultQuantBias.
    public static ReadOnlySpan<float> DefaultQuantBiases =>
        [1.0f - 0.05465007330715401f, 1.0f - 0.07005449891748593f, 1.0f - 0.049935103337343655f, 0.145f];

    public static ReadOnlySpan<float> ScaledXybOffset => [ScaledXybOffset0, ScaledXybOffset1, ScaledXybOffset2];

    public static ReadOnlySpan<float> ScaledXybScale => [ScaledXybScale0, ScaledXybScale1, ScaledXybScale2];

    public static ReadOnlySpan<float> XybOffset => [XybOffset0, XybOffset1, XybOffset2];

    public static ReadOnlySpan<float> XybScale => [XybScale0, XybScale1, XybScale2];
}
