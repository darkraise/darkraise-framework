// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_from_linear.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// FromLinearStage: linear samples to the output encoding's transfer function, per channel. Linear (OpLinear) and sRGB
// (OpRgb, JXL_HIGH_PRECISION: transfer_functions-inl.h's TF_SRGB::EncodedFromDisplay) are ported; the other transfer
// functions come with the colour output phase.
internal static class JxlFromLinearStage
{
    private const float ThreshLinearToSrgb = 0.0031308f;
    private const float LowDiv = 12.92f;

    private static ReadOnlySpan<float> P =>
        [-5.135152395e-04f, 5.287254571e-03f, 3.903842876e-01f, 1.474205315e+00f, 7.352629620e-01f];

    private static ReadOnlySpan<float> Q =>
        [1.004519624e-02f, 3.036675394e-01f, 1.340816930e+00f, 9.258482155e-01f, 2.424867759e-02f];

    public static bool IsPorted(JxlTransfer transfer) => transfer is JxlTransfer.Linear or JxlTransfer.Srgb;

    public static void Apply(JxlTransfer transfer, float[][] planes, int count, CancellationToken cancellationToken)
    {
        if (transfer == JxlTransfer.Linear)
        {
            return;
        }

        foreach (float[] plane in planes)
        {
            for (int i = 0; i < count; i++)
            {
                if ((i & 0xFFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                plane[i] = SrgbEncodedFromDisplay(plane[i]);
            }
        }
    }

    // TF_SRGB::EncodedFromDisplay: a rational polynomial of the square root above the linear segment; the sign is kept.
    public static float SrgbEncodedFromDisplay(float x)
    {
        float abs = MathF.Abs(x);
        float magnitude = abs > ThreshLinearToSrgb ? JxlFastMath.EvalRationalPolynomial(MathF.Sqrt(abs), P, Q) : abs * LowDiv;
        return MathF.CopySign(magnitude, x);
    }
}
