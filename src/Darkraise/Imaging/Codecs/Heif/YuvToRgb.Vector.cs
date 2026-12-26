// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/reformat.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heif;

// The factors of R = Y + RCr Cr, B = Y + BCb Cb and G = Y - 2 (KrR Cr + KbB Cb) / Kg, each computed once as libavif
// computes it per pixel.
internal readonly record struct MatrixCoefficients(float RCr, float BCb, float KrR, float KbB, float Kg);

// The YUV-coefficient step of avifImageYUV*ToRGB*Color: matrix, clamp to [0, 1], quantise as (int)(0.5 + c * max).
// Each lane runs the scalar body's IEEE single-precision operations in the same order (no fused multiply-add), so
// every width gives the scalar bits.
internal static partial class YuvToRgb
{
    internal static void MatrixRow(
        ReadOnlySpan<float> y,
        ReadOnlySpan<float> cb,
        ReadOnlySpan<float> cr,
        MatrixCoefficients k,
        float max,
        Span<ushort> r,
        Span<ushort> g,
        Span<ushort> b
    )
    {
        switch (SimdSupport.Detected)
        {
            case SimdWidth.V256:
                MatrixRowV256(y, cb, cr, k, max, r, g, b);
                break;
            case SimdWidth.V128:
                MatrixRowV128(y, cb, cr, k, max, r, g, b);
                break;
            default:
                MatrixRowScalar(y, cb, cr, k, max, r, g, b, 0);
                break;
        }
    }

    internal static void MatrixRowScalar(
        ReadOnlySpan<float> y,
        ReadOnlySpan<float> cb,
        ReadOnlySpan<float> cr,
        MatrixCoefficients k,
        float max,
        Span<ushort> r,
        Span<ushort> g,
        Span<ushort> b,
        int start
    )
    {
        for (int i = start; i < y.Length; i++)
        {
            float yi = y[i];
            float rv = yi + (k.RCr * cr[i]);
            float bv = yi + (k.BCb * cb[i]);
            float gv = yi - ((2 * ((k.KrR * cr[i]) + (k.KbB * cb[i]))) / k.Kg);
            r[i] = (ushort)(0.5f + (Clamp01(rv) * max));
            g[i] = (ushort)(0.5f + (Clamp01(gv) * max));
            b[i] = (ushort)(0.5f + (Clamp01(bv) * max));
        }
    }

    internal static void MatrixRowV128(
        ReadOnlySpan<float> y,
        ReadOnlySpan<float> cb,
        ReadOnlySpan<float> cr,
        MatrixCoefficients k,
        float max,
        Span<ushort> r,
        Span<ushort> g,
        Span<ushort> b
    )
    {
        int n = y.Length;
        int i = 0;
        ReadOnlySpan<float> yy = y[..n];
        ReadOnlySpan<float> uu = cb[..n];
        ReadOnlySpan<float> vv = cr[..n];
        Span<ushort> rr = r[..n];
        Span<ushort> gg = g[..n];
        Span<ushort> bb = b[..n];
        for (; i + 8 <= n; i += 8)
        {
            (Vector128<int> r0, Vector128<int> g0, Vector128<int> b0) = PixelsV128(yy, uu, vv, i, k, max);
            (Vector128<int> r1, Vector128<int> g1, Vector128<int> b1) = PixelsV128(yy, uu, vv, i + 4, k, max);
            Vector128.Narrow(r0.AsUInt32(), r1.AsUInt32()).CopyTo(rr[i..]);
            Vector128.Narrow(g0.AsUInt32(), g1.AsUInt32()).CopyTo(gg[i..]);
            Vector128.Narrow(b0.AsUInt32(), b1.AsUInt32()).CopyTo(bb[i..]);
        }

        MatrixRowScalar(y, cb, cr, k, max, r, g, b, i);
    }

    internal static void MatrixRowV256(
        ReadOnlySpan<float> y,
        ReadOnlySpan<float> cb,
        ReadOnlySpan<float> cr,
        MatrixCoefficients k,
        float max,
        Span<ushort> r,
        Span<ushort> g,
        Span<ushort> b
    )
    {
        int n = y.Length;
        int i = 0;
        ReadOnlySpan<float> yy = y[..n];
        ReadOnlySpan<float> uu = cb[..n];
        ReadOnlySpan<float> vv = cr[..n];
        Span<ushort> rr = r[..n];
        Span<ushort> gg = g[..n];
        Span<ushort> bb = b[..n];
        for (; i + 16 <= n; i += 16)
        {
            (Vector256<int> r0, Vector256<int> g0, Vector256<int> b0) = PixelsV256(yy, uu, vv, i, k, max);
            (Vector256<int> r1, Vector256<int> g1, Vector256<int> b1) = PixelsV256(yy, uu, vv, i + 8, k, max);
            Vector256.Narrow(r0.AsUInt32(), r1.AsUInt32()).CopyTo(rr[i..]);
            Vector256.Narrow(g0.AsUInt32(), g1.AsUInt32()).CopyTo(gg[i..]);
            Vector256.Narrow(b0.AsUInt32(), b1.AsUInt32()).CopyTo(bb[i..]);
        }

        MatrixRowScalar(y, cb, cr, k, max, r, g, b, i);
    }

    private static (Vector128<int> R, Vector128<int> G, Vector128<int> B) PixelsV128(
        ReadOnlySpan<float> y,
        ReadOnlySpan<float> cb,
        ReadOnlySpan<float> cr,
        int at,
        MatrixCoefficients k,
        float max
    )
    {
        Vector128<float> yv = Vector128.Create(y.Slice(at, 4));
        Vector128<float> cbv = Vector128.Create(cb.Slice(at, 4));
        Vector128<float> crv = Vector128.Create(cr.Slice(at, 4));
        Vector128<float> rv = yv + (Vector128.Create(k.RCr) * crv);
        Vector128<float> bv = yv + (Vector128.Create(k.BCb) * cbv);
        Vector128<float> gv =
            yv
            - (
                (Vector128.Create(2f) * ((Vector128.Create(k.KrR) * crv) + (Vector128.Create(k.KbB) * cbv)))
                / Vector128.Create(k.Kg)
            );
        return (QuantiseV128(rv, max), QuantiseV128(gv, max), QuantiseV128(bv, max));
    }

    private static (Vector256<int> R, Vector256<int> G, Vector256<int> B) PixelsV256(
        ReadOnlySpan<float> y,
        ReadOnlySpan<float> cb,
        ReadOnlySpan<float> cr,
        int at,
        MatrixCoefficients k,
        float max
    )
    {
        Vector256<float> yv = Vector256.Create(y.Slice(at, 8));
        Vector256<float> cbv = Vector256.Create(cb.Slice(at, 8));
        Vector256<float> crv = Vector256.Create(cr.Slice(at, 8));
        Vector256<float> rv = yv + (Vector256.Create(k.RCr) * crv);
        Vector256<float> bv = yv + (Vector256.Create(k.BCb) * cbv);
        Vector256<float> gv =
            yv
            - (
                (Vector256.Create(2f) * ((Vector256.Create(k.KrR) * crv) + (Vector256.Create(k.KbB) * cbv)))
                / Vector256.Create(k.Kg)
            );
        return (QuantiseV256(rv, max), QuantiseV256(gv, max), QuantiseV256(bv, max));
    }

    // Max and Min give AVIF_CLAMP's value for every input the matrix can produce (no NaN); -0 quantises as 0 either way.
    private static Vector128<int> QuantiseV128(Vector128<float> value, float max)
    {
        Vector128<float> clamped = Vector128.Min(Vector128.Max(value, Vector128<float>.Zero), Vector128<float>.One);
        return Vector128.ConvertToInt32(Vector128.Create(0.5f) + (clamped * Vector128.Create(max)));
    }

    private static Vector256<int> QuantiseV256(Vector256<float> value, float max)
    {
        Vector256<float> clamped = Vector256.Min(Vector256.Max(value, Vector256<float>.Zero), Vector256<float>.One);
        return Vector256.ConvertToInt32(Vector256.Create(0.5f) + (clamped * Vector256.Create(max)));
    }
}
