// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_ycbcr.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// kYCbCrStage: full-range BT.601 as JFIF defines it (Clause 7), from the planes Cb, Y and Cr to R, G and B in place, Y
// offset by 128/255; 8, 4 or 1 samples at a time (JxlSimd.Width).
internal static class JxlYCbCrStage
{
    private const int Chunk = 0x10000;
    private const float C128 = 128.0f / 255;
    private const float CrCr = 1.402f;
    private const float CgCb = -0.114f * 1.772f / 0.587f;
    private const float CgCr = -0.299f * 1.402f / 0.587f;
    private const float CbCb = 1.772f;

    public static void Apply(float[][] planes, int count, CancellationToken cancellationToken)
    {
        for (int start = 0; start < count; start += Chunk)
        {
            JxlCheckpoints.Check(JxlCheckpoint.YCbCr, start, cancellationToken);
            Convert(planes[0], planes[1], planes[2], start, Math.Min(count, start + Chunk));
        }
    }

    // Samples start to end of the planes.
    public static void Convert(float[] p0, float[] p1, float[] p2, int start, int end)
    {
        SimdWidth simd = JxlSimd.Width;
        int i = start;
        if (simd == SimdWidth.V256)
        {
            i = Run<JxlLane256>(p0, p1, p2, i, end);
        }

        if (simd != SimdWidth.Scalar)
        {
            i = Run<JxlLane128>(p0, p1, p2, i, end);
        }

        Run<JxlScalarLane>(p0, p1, p2, i, end);
    }

    private static int Run<T>(float[] p0, float[] p1, float[] p2, int i, int end)
        where T : unmanaged, IJxlLane<T>
    {
        T c128 = T.Splat(C128);
        T crCr = T.Splat(CrCr);
        T cgCb = T.Splat(CgCb);
        T cgCr = T.Splat(CgCr);
        T cbCb = T.Splat(CbCb);
        for (; i + T.Count <= end; i += T.Count)
        {
            T y = T.Load(p1.AsSpan(i)) + c128;
            T cb = T.Load(p0.AsSpan(i));
            T cr = T.Load(p2.AsSpan(i));
            T.Store(T.MulAdd(crCr, cr, y), p0.AsSpan(i));
            T.Store(T.MulAdd(cgCr, cr, T.MulAdd(cgCb, cb, y)), p1.AsSpan(i));
            T.Store(T.MulAdd(cbCb, cb, y), p2.AsSpan(i));
        }

        return i;
    }
}
