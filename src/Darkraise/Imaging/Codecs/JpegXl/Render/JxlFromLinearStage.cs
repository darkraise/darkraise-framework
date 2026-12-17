// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_from_linear.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// FromLinearStage: linear samples to the output encoding's transfer function (GetFromLinearStage), with
// transfer_functions-inl.h's vector forms (JXL_HIGH_PRECISION for sRGB): OpLinear, OpRgb, OpPq at the original
// intensity target, OpHlg (the inverse OOTF to scene light at the desired target, then TF_HLG), Op709 and OpGamma for a
// gamma or DCI transfer.
internal static class JxlFromLinearStage
{
    private const float ThreshLinearToSrgb = 0.0031308f;
    private const float LowDiv = 12.92f;

    // TF_HLG_Base.
    private const double HlgA = 0.17883277;
    private const double HlgB = 1 - (4 * HlgA);
    private const double HlgC = 0.5599107295;
    private const double HlgDiv12 = 1.0 / 12;

    private static ReadOnlySpan<float> P =>
        [-5.135152395e-04f, 5.287254571e-03f, 3.903842876e-01f, 1.474205315e+00f, 7.352629620e-01f];

    private static ReadOnlySpan<float> Q =>
        [1.004519624e-02f, 3.036675394e-01f, 1.340816930e+00f, 9.258482155e-01f, 2.424867759e-02f];

    private static ReadOnlySpan<float> PqP => [1.351392e-02f, -1.095778e+00f, 5.522776e+01f, 1.492516e+02f, 4.838434e+01f];

    private static ReadOnlySpan<float> PqQ => [1.012416e+00f, 2.016708e+01f, 9.263710e+01f, 1.120607e+02f, 2.590418e+01f];

    private static ReadOnlySpan<float> PqPLow => [9.863406e-06f, 3.881234e-01f, 1.352821e+02f, 6.889862e+04f, -2.864824e+05f];

    private static ReadOnlySpan<float> PqQLow => [3.371868e+01f, 1.477719e+03f, 1.608477e+04f, -4.389884e+04f, -2.072546e+05f];

    public static void Apply(JxlOutputEncoding output, float[][] planes, int count, CancellationToken cancellationToken)
    {
        switch (output.Color.Transfer)
        {
            case JxlTransfer.Linear:
                return;
            case JxlTransfer.Hlg:
                ApplyHlg(output, planes, count, cancellationToken);
                return;
            default:
                break;
        }

        var transfer = output.Color.Transfer;
        float toPq = output.IntensityTarget * (1.0f / 10000.0f);
        float inverseGamma = output.InverseGamma;
        foreach (float[] plane in planes)
        {
            for (int i = 0; i < count; i++)
            {
                if ((i & 0xFFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                float x = plane[i];
                plane[i] = transfer switch
                {
                    JxlTransfer.Srgb => SrgbEncodedFromDisplay(x),
                    JxlTransfer.Pq => PqEncodedFromDisplay(x, toPq),
                    JxlTransfer.Bt709 => Bt709EncodedFromDisplay(x),
                    _ => x <= 1e-5f ? 0 : JxlFastMath.FastPowf(x, inverseGamma),
                };
            }
        }
    }

    public static void ApplySrgb(float[][] planes, int count, CancellationToken cancellationToken)
    {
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

    // TF_PQ::EncodedFromDisplay: rational polynomials of the fourth root, one below 1e-4 and one above; the sign is
    // kept.
    private static float PqEncodedFromDisplay(float x, float toPq)
    {
        float abs = MathF.Abs(x);
        float xto025 = MathF.Sqrt(MathF.Sqrt(abs * toPq));
        float magnitude =
            abs < 1e-4f
                ? JxlFastMath.EvalRationalPolynomial(xto025, PqPLow, PqQLow)
                : JxlFastMath.EvalRationalPolynomial(xto025, PqP, PqQ);
        return MathF.CopySign(magnitude, x);
    }

    // TF_709::EncodedFromDisplay, unmirrored as libjxl's is.
    private static float Bt709EncodedFromDisplay(float x) =>
        x <= (float)0.018
            ? (float)4.5 * x
            : MathF.FusedMultiplyAdd((float)1.099, JxlFastMath.FastPowf(x, (float)0.45), (float)-0.099);

    // TF_HLG::EncodedFromDisplay; the sign is kept.
    private static float HlgEncodedFromDisplay(float x)
    {
        float abs = MathF.Abs(x);
        float magnitude =
            abs <= (float)HlgDiv12
                ? MathF.Sqrt(3.0f * abs)
                : MathF.FusedMultiplyAdd(
                    (float)(HlgA * 0.693147181f),
                    JxlFastMath.FastLog2f(MathF.FusedMultiplyAdd(12, abs, (float)-HlgB)),
                    (float)HlgC
                );
        return MathF.CopySign(magnitude, x);
    }

    // OpHlg: HlgOOTF::ToSceneLight at the desired intensity target over the primaries' luminances, then TF_HLG per
    // channel.
    private static void ApplyHlg(JxlOutputEncoding output, float[][] planes, int count, CancellationToken cancellationToken)
    {
        float gamma = (1 / 1.2f) * MathF.Pow(1.111f, -MathF.Log2(output.IntensityTarget / 1000.0f));
        float exponent = gamma - 1;
        bool applyOotf = exponent < -0.01f || 0.01f < exponent;
        float redY = output.Luminances[0];
        float greenY = output.Luminances[1];
        float blueY = output.Luminances[2];
        float[] r = planes[0];
        float[] g = planes[1];
        float[] b = planes[2];
        for (int i = 0; i < count; i++)
        {
            if ((i & 0xFFFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            float red = r[i];
            float green = g[i];
            float blue = b[i];
            if (applyOotf)
            {
                float luminance = MathF.FusedMultiplyAdd(redY, red, MathF.FusedMultiplyAdd(greenY, green, blueY * blue));
                // Highway's Min is x86's minps, which gives the second operand for a NaN.
                float power = JxlFastMath.FastPowf(luminance, exponent);
                float ratio = power < 1e9f ? power : 1e9f;
                red *= ratio;
                green *= ratio;
                blue *= ratio;
            }

            r[i] = HlgEncodedFromDisplay(red);
            g[i] = HlgEncodedFromDisplay(green);
            b[i] = HlgEncodedFromDisplay(blue);
        }
    }
}
