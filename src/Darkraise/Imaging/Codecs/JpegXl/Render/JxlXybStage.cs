// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_xyb.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// XYBStage: XYB samples to linear samples of the output encoding (dec_xyb-inl.h's XybToRgb), with the opsin parameters
// OutputEncodingInfo builds (JxlOutputEncoding); 8, 4 or 1 samples at a time (JxlSimd.Width).
internal sealed class JxlXybStage
{
    private const int Chunk = 0x10000;

    private readonly float[] _matrix;
    private readonly float[] _biases;
    private readonly float[] _biasesCbrt;

    public JxlXybStage(JxlCustomTransform transform, JxlOutputEncoding output)
    {
        _biases = [.. transform.OpsinBiases];
        _biasesCbrt = [.. _biases.Select(MathF.Cbrt)];
        _matrix = output.InverseMatrix;
    }

    // The three planes, X, Y and B, to linear R, G and B in place.
    public void Apply(float[][] planes, int count, CancellationToken cancellationToken)
    {
        for (int start = 0; start < count; start += Chunk)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Xyb, start, cancellationToken);
            Convert(planes[0], planes[1], planes[2], start, Math.Min(count, start + Chunk), _matrix, _biases, _biasesCbrt);
        }
    }

    // Samples start to end of the planes; matrix is the 3x3 inverse opsin matrix by rows.
    public static void Convert(
        float[] p0,
        float[] p1,
        float[] p2,
        int start,
        int end,
        float[] matrix,
        float[] biases,
        float[] biasesCbrt
    )
    {
        SimdWidth simd = JxlSimd.Width;
        int i = start;
        if (simd == SimdWidth.V256)
        {
            i = Run<JxlLane256>(p0, p1, p2, i, end, matrix, biases, biasesCbrt);
        }

        if (simd != SimdWidth.Scalar)
        {
            i = Run<JxlLane128>(p0, p1, p2, i, end, matrix, biases, biasesCbrt);
        }

        Run<JxlScalarLane>(p0, p1, p2, i, end, matrix, biases, biasesCbrt);
    }

    private static int Run<T>(float[] p0, float[] p1, float[] p2, int i, int end, float[] m, float[] biases, float[] biasesCbrt)
        where T : unmanaged, IJxlLane<T>
    {
        T cbrt0 = T.Splat(biasesCbrt[0]);
        T cbrt1 = T.Splat(biasesCbrt[1]);
        T cbrt2 = T.Splat(biasesCbrt[2]);
        T bias0 = T.Splat(biases[0]);
        T bias1 = T.Splat(biases[1]);
        T bias2 = T.Splat(biases[2]);
        T m0 = T.Splat(m[0]);
        T m1 = T.Splat(m[1]);
        T m2 = T.Splat(m[2]);
        T m3 = T.Splat(m[3]);
        T m4 = T.Splat(m[4]);
        T m5 = T.Splat(m[5]);
        T m6 = T.Splat(m[6]);
        T m7 = T.Splat(m[7]);
        T m8 = T.Splat(m[8]);
        for (; i + T.Count <= end; i += T.Count)
        {
            T x = T.Load(p0.AsSpan(i));
            T y = T.Load(p1.AsSpan(i));
            T b = T.Load(p2.AsSpan(i));
            T gammaR = y + x - cbrt0;
            T gammaG = y - x - cbrt1;
            T gammaB = b - cbrt2;
            T mixedR = T.MulAdd(gammaR * gammaR, gammaR, bias0);
            T mixedG = T.MulAdd(gammaG * gammaG, gammaG, bias1);
            T mixedB = T.MulAdd(gammaB * gammaB, gammaB, bias2);
            T r = m0 * mixedR;
            T g = m3 * mixedR;
            T bl = m6 * mixedR;
            r = T.MulAdd(m1, mixedG, r);
            g = T.MulAdd(m4, mixedG, g);
            bl = T.MulAdd(m7, mixedG, bl);
            T.Store(T.MulAdd(m2, mixedB, r), p0.AsSpan(i));
            T.Store(T.MulAdd(m5, mixedB, g), p1.AsSpan(i));
            T.Store(T.MulAdd(m8, mixedB, bl), p2.AsSpan(i));
        }

        return i;
    }
}
