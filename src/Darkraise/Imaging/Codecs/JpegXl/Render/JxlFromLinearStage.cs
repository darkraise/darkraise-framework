// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_from_linear.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// FromLinearStage: linear samples to the output encoding's transfer function (GetFromLinearStage), with
// transfer_functions-inl.h's vector forms (JXL_HIGH_PRECISION for sRGB): OpLinear, OpRgb, OpPq at the original
// intensity target, OpHlg (the inverse OOTF to scene light at the desired target, then TF_HLG), Op709 and OpGamma for a
// gamma or DCI transfer; 8, 4 or 1 samples at a time (JxlSimd.Width). A branch is a select between both sides, each a
// pure function of the sample, so every lane gets the side its scalar form takes.
internal static class JxlFromLinearStage
{
    private const int Chunk = 0x10000;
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

        float toPq = output.IntensityTarget * (1.0f / 10000.0f);
        Encode(output.Color.Transfer, toPq, output.InverseGamma, planes, count, cancellationToken);
    }

    public static void ApplySrgb(float[][] planes, int count, CancellationToken cancellationToken) =>
        Encode(JxlTransfer.Srgb, 0, 0, planes, count, cancellationToken);

    // TF_SRGB::EncodedFromDisplay of one sample.
    public static float SrgbEncodedFromDisplay(float x) => Srgb(new JxlScalarLane(x)).Value;

    // Samples start to end of the plane through a transfer other than linear and HLG.
    public static void Encode(float[] plane, int start, int end, JxlTransfer transfer, float toPq, float inverseGamma)
    {
        SimdWidth simd = JxlSimd.Width;
        int i = start;
        if (simd == SimdWidth.V256)
        {
            i = Run<JxlLane256>(plane, i, end, transfer, toPq, inverseGamma);
        }

        if (simd != SimdWidth.Scalar)
        {
            i = Run<JxlLane128>(plane, i, end, transfer, toPq, inverseGamma);
        }

        Run<JxlScalarLane>(plane, i, end, transfer, toPq, inverseGamma);
    }

    // Samples start to end of the three planes through OpHlg; the OOTF scales them only when applyOotf is set.
    public static void EncodeHlg(
        float[] r,
        float[] g,
        float[] b,
        int start,
        int end,
        bool applyOotf,
        float exponent,
        ReadOnlySpan<float> luminances
    )
    {
        SimdWidth simd = JxlSimd.Width;
        int i = start;
        if (simd == SimdWidth.V256)
        {
            i = RunHlg<JxlLane256>(r, g, b, i, end, applyOotf, exponent, luminances);
        }

        if (simd != SimdWidth.Scalar)
        {
            i = RunHlg<JxlLane128>(r, g, b, i, end, applyOotf, exponent, luminances);
        }

        RunHlg<JxlScalarLane>(r, g, b, i, end, applyOotf, exponent, luminances);
    }

    private static void Encode(
        JxlTransfer transfer,
        float toPq,
        float inverseGamma,
        float[][] planes,
        int count,
        CancellationToken cancellationToken
    )
    {
        foreach (float[] plane in planes)
        {
            for (int start = 0; start < count; start += Chunk)
            {
                JxlCheckpoints.Check(JxlCheckpoint.FromLinear, start, cancellationToken);
                Encode(plane, start, Math.Min(count, start + Chunk), transfer, toPq, inverseGamma);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int Run<T>(float[] plane, int i, int end, JxlTransfer transfer, float toPq, float inverseGamma)
        where T : unmanaged, IJxlLane<T>
    {
        T pq = T.Splat(toPq);
        T gamma = T.Splat(inverseGamma);
        for (; i + T.Count <= end; i += T.Count)
        {
            T x = T.Load(plane.AsSpan(i));
            T encoded = transfer switch
            {
                JxlTransfer.Srgb => Srgb(x),
                JxlTransfer.Pq => Pq(x, pq),
                JxlTransfer.Bt709 => Bt709(x),
                _ => T.IfLessOrEqual(x, T.Splat(1e-5f), T.Splat(0), JxlFastMath.FastPowf(x, gamma)),
            };
            T.Store(encoded, plane.AsSpan(i));
        }

        return i;
    }

    // TF_SRGB::EncodedFromDisplay: a rational polynomial of the square root above the linear segment; the sign is kept.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static T Srgb<T>(T x)
        where T : unmanaged, IJxlLane<T>
    {
        T abs = T.Abs(x);
        T magnitude = T.IfLess(
            T.Splat(ThreshLinearToSrgb),
            abs,
            JxlFastMath.EvalRationalPolynomial(T.Sqrt(abs), P, Q),
            abs * T.Splat(LowDiv)
        );
        return T.CopySign(magnitude, x);
    }

    // TF_PQ::EncodedFromDisplay: rational polynomials of the fourth root, one below 1e-4 and one above; the sign is
    // kept.
    private static T Pq<T>(T x, T toPq)
        where T : unmanaged, IJxlLane<T>
    {
        T abs = T.Abs(x);
        T xto025 = T.Sqrt(T.Sqrt(abs * toPq));
        T magnitude = T.IfLess(
            abs,
            T.Splat(1e-4f),
            JxlFastMath.EvalRationalPolynomial(xto025, PqPLow, PqQLow),
            JxlFastMath.EvalRationalPolynomial(xto025, PqP, PqQ)
        );
        return T.CopySign(magnitude, x);
    }

    // TF_709::EncodedFromDisplay, unmirrored as libjxl's is.
    private static T Bt709<T>(T x)
        where T : unmanaged, IJxlLane<T> =>
        T.IfLessOrEqual(
            x,
            T.Splat((float)0.018),
            T.Splat((float)4.5) * x,
            T.MulAdd(T.Splat((float)1.099), JxlFastMath.FastPowf(x, T.Splat((float)0.45)), T.Splat((float)-0.099))
        );

    // TF_HLG::EncodedFromDisplay; the sign is kept.
    private static T Hlg<T>(T x)
        where T : unmanaged, IJxlLane<T>
    {
        T abs = T.Abs(x);
        T magnitude = T.IfLessOrEqual(
            abs,
            T.Splat((float)HlgDiv12),
            T.Sqrt(T.Splat(3.0f) * abs),
            T.MulAdd(
                T.Splat((float)(HlgA * 0.693147181f)),
                JxlFastMath.FastLog2f(T.MulAdd(T.Splat(12), abs, T.Splat((float)-HlgB))),
                T.Splat((float)HlgC)
            )
        );
        return T.CopySign(magnitude, x);
    }

    // OpHlg: HlgOOTF::ToSceneLight at the desired intensity target over the primaries' luminances, then TF_HLG per
    // channel.
    private static void ApplyHlg(JxlOutputEncoding output, float[][] planes, int count, CancellationToken cancellationToken)
    {
        float gamma = (1 / 1.2f) * MathF.Pow(1.111f, -MathF.Log2(output.IntensityTarget / 1000.0f));
        float exponent = gamma - 1;
        bool applyOotf = exponent < -0.01f || 0.01f < exponent;
        for (int start = 0; start < count; start += Chunk)
        {
            JxlCheckpoints.Check(JxlCheckpoint.FromLinear, start, cancellationToken);
            EncodeHlg(
                planes[0],
                planes[1],
                planes[2],
                start,
                Math.Min(count, start + Chunk),
                applyOotf,
                exponent,
                output.Luminances
            );
        }
    }

    private static int RunHlg<T>(
        float[] r,
        float[] g,
        float[] b,
        int i,
        int end,
        bool applyOotf,
        float exponent,
        ReadOnlySpan<float> luminances
    )
        where T : unmanaged, IJxlLane<T>
    {
        T redY = T.Splat(luminances[0]);
        T greenY = T.Splat(luminances[1]);
        T blueY = T.Splat(luminances[2]);
        T power = T.Splat(exponent);
        T most = T.Splat(1e9f);
        for (; i + T.Count <= end; i += T.Count)
        {
            T red = T.Load(r.AsSpan(i));
            T green = T.Load(g.AsSpan(i));
            T blue = T.Load(b.AsSpan(i));
            if (applyOotf)
            {
                T luminance = T.MulAdd(redY, red, T.MulAdd(greenY, green, blueY * blue));
                // Highway's Min is x86's minps, which gives the second operand for a NaN.
                T scaled = JxlFastMath.FastPowf(luminance, power);
                T ratio = T.IfLess(scaled, most, scaled, most);
                red *= ratio;
                green *= ratio;
                blue *= ratio;
            }

            T.Store(Hlg(red), r.AsSpan(i));
            T.Store(Hlg(green), g.AsSpan(i));
            T.Store(Hlg(blue), b.AsSpan(i));
        }

        return i;
    }
}
