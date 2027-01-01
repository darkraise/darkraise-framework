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

// How a plane's samples become libavif's unorm floats: brought to the luma depth by a left shift (Shift below 0) or a
// rounded right one, held at Max, then (sample - Bias) / Range.
internal readonly record struct SampleScale(int Shift, int Max, float Bias, float Range)
{
    public float Of(int sample)
    {
        int value =
            Shift == 0 ? sample
            : Shift < 0 ? sample << -Shift
            : (sample + (1 << (Shift - 1))) >> Shift;
        return ((float)Math.Min(value, Max) - Bias) / Range;
    }
}

// The YUV-coefficient step of avifImageYUV*ToRGB*Color: matrix, clamp to [0, 1], quantise as (int)(0.5 + c * max).
// Each lane runs the scalar body's IEEE single-precision operations in the same order (no fused multiply-add), so
// every width gives the scalar bits.
internal static partial class YuvToRgb
{
    internal static void LoadSamples(SimdWidth width, ReadOnlySpan<ushort> samples, Span<float> output, SampleScale scale)
    {
        samples = samples[..output.Length];
        int i = width switch
        {
            SimdWidth.V256 => LoadSamplesV256(samples, output, scale),
            SimdWidth.V128 => LoadSamplesV128(samples, output, scale),
            _ => 0,
        };
        for (; i < output.Length; i++)
            output[i] = scale.Of(samples[i]);
    }

    private static int LoadSamplesV128(ReadOnlySpan<ushort> samples, Span<float> output, SampleScale scale)
    {
        int i = 0;
        for (; i + 8 <= output.Length; i += 8)
        {
            (Vector128<uint> low, Vector128<uint> high) = Vector128.Widen(Vector128.Create(samples.Slice(i, 8)));
            Unorm(low.AsInt32(), scale).CopyTo(output.Slice(i, 4));
            Unorm(high.AsInt32(), scale).CopyTo(output.Slice(i + 4, 4));
        }

        return i;
    }

    private static int LoadSamplesV256(ReadOnlySpan<ushort> samples, Span<float> output, SampleScale scale)
    {
        int i = 0;
        for (; i + 16 <= output.Length; i += 16)
        {
            (Vector256<uint> low, Vector256<uint> high) = Vector256.Widen(Vector256.Create(samples.Slice(i, 16)));
            Unorm(low.AsInt32(), scale).CopyTo(output.Slice(i, 8));
            Unorm(high.AsInt32(), scale).CopyTo(output.Slice(i + 8, 8));
        }

        return i;
    }

    private static Vector128<float> Unorm(Vector128<int> value, SampleScale scale)
    {
        if (scale.Shift < 0)
            value <<= -scale.Shift;
        else if (scale.Shift > 0)
            value = (value + Vector128.Create(1 << (scale.Shift - 1))) >> scale.Shift;
        Vector128<float> held = Vector128.ConvertToSingle(Vector128.Min(value, Vector128.Create(scale.Max)));
        return (held - Vector128.Create(scale.Bias)) / Vector128.Create(scale.Range);
    }

    private static Vector256<float> Unorm(Vector256<int> value, SampleScale scale)
    {
        if (scale.Shift < 0)
            value <<= -scale.Shift;
        else if (scale.Shift > 0)
            value = (value + Vector256.Create(1 << (scale.Shift - 1))) >> scale.Shift;
        Vector256<float> held = Vector256.ConvertToSingle(Vector256.Min(value, Vector256.Create(scale.Max)));
        return (held - Vector256.Create(scale.Bias)) / Vector256.Create(scale.Range);
    }

    // Chroma of half the image's width over columns x0 on, with the bilinear weights 9, 3, 3 and 1 sixteenths of the
    // nearest sample, its neighbours across and down, and the diagonal one; at an edge with no neighbour the nearest
    // sample stands in for it. near is the nearest chroma row and next the one down (or up), both from column x0 / 2 - 1
    // on, or from column 0 where that is none.
    internal static void UpsampleRow(
        SimdWidth width,
        ReadOnlySpan<float> near,
        ReadOnlySpan<float> next,
        int x0,
        int imageWidth,
        Span<float> output
    )
    {
        int first = Math.Max((x0 >> 1) - 1, 0);
        int k = 0;
        // The vectors take pairs of an odd column and the even one after it, which lie between the same two samples.
        for (; k < output.Length && (x0 + k == 0 || ((x0 + k) & 1) == 0); k++)
            output[k] = Upsampled(near, next, first, x0 + k, imageWidth);
        int at = ((x0 + k) >> 1) - first;
        k = width switch
        {
            SimdWidth.V256 => UpsampleRowV256(near, next, at, output, k),
            SimdWidth.V128 => UpsampleRowV128(near, next, at, output, k),
            _ => k,
        };
        for (; k < output.Length; k++)
            output[k] = Upsampled(near, next, first, x0 + k, imageWidth);
    }

    private static float Upsampled(ReadOnlySpan<float> near, ReadOnlySpan<float> next, int first, int i, int imageWidth)
    {
        int at = (i >> 1) - first;
        int across =
            i == 0 || (i == imageWidth - 1 && (i & 1) != 0) ? at
            : (i & 1) != 0 ? at + 1
            : at - 1;
        return (near[at] * (9.0f / 16.0f))
            + (near[across] * (3.0f / 16.0f))
            + (next[at] * (3.0f / 16.0f))
            + (next[across] * (1.0f / 16.0f));
    }

    private static int UpsampleRowV128(ReadOnlySpan<float> near, ReadOnlySpan<float> next, int at, Span<float> output, int k)
    {
        Vector128<float> nine = Vector128.Create(9.0f / 16.0f);
        Vector128<float> three = Vector128.Create(3.0f / 16.0f);
        Vector128<float> one = Vector128.Create(1.0f / 16.0f);
        Vector128<int> even = Vector128.Create(0, -1, 0, -1);
        for (; k + 8 <= output.Length; k += 8, at += 4)
        {
            Vector128<float> a = Vector128.Create(near.Slice(at, 4));
            Vector128<float> b = Vector128.Create(near.Slice(at + 1, 4));
            Vector128<float> c = Vector128.Create(next.Slice(at, 4));
            Vector128<float> d = Vector128.Create(next.Slice(at + 1, 4));
            Vector128<float> left = (a * nine) + (b * three) + (c * three) + (d * one);
            Vector128<float> right = (b * nine) + (a * three) + (d * three) + (c * one);
            Vector128
                .ConditionalSelect(
                    even.AsSingle(),
                    Vector128.Shuffle(right, Vector128.Create(0, 0, 1, 1)),
                    Vector128.Shuffle(left, Vector128.Create(0, 0, 1, 1))
                )
                .CopyTo(output.Slice(k, 4));
            Vector128
                .ConditionalSelect(
                    even.AsSingle(),
                    Vector128.Shuffle(right, Vector128.Create(2, 2, 3, 3)),
                    Vector128.Shuffle(left, Vector128.Create(2, 2, 3, 3))
                )
                .CopyTo(output.Slice(k + 4, 4));
        }

        return k;
    }

    private static int UpsampleRowV256(ReadOnlySpan<float> near, ReadOnlySpan<float> next, int at, Span<float> output, int k)
    {
        Vector256<float> nine = Vector256.Create(9.0f / 16.0f);
        Vector256<float> three = Vector256.Create(3.0f / 16.0f);
        Vector256<float> one = Vector256.Create(1.0f / 16.0f);
        Vector256<int> even = Vector256.Create(0, -1, 0, -1, 0, -1, 0, -1);
        for (; k + 16 <= output.Length; k += 16, at += 8)
        {
            Vector256<float> a = Vector256.Create(near.Slice(at, 8));
            Vector256<float> b = Vector256.Create(near.Slice(at + 1, 8));
            Vector256<float> c = Vector256.Create(next.Slice(at, 8));
            Vector256<float> d = Vector256.Create(next.Slice(at + 1, 8));
            Vector256<float> left = (a * nine) + (b * three) + (c * three) + (d * one);
            Vector256<float> right = (b * nine) + (a * three) + (d * three) + (c * one);
            Vector256
                .ConditionalSelect(
                    even.AsSingle(),
                    Vector256.Shuffle(right, Vector256.Create(0, 0, 1, 1, 2, 2, 3, 3)),
                    Vector256.Shuffle(left, Vector256.Create(0, 0, 1, 1, 2, 2, 3, 3))
                )
                .CopyTo(output.Slice(k, 8));
            Vector256
                .ConditionalSelect(
                    even.AsSingle(),
                    Vector256.Shuffle(right, Vector256.Create(4, 4, 5, 5, 6, 6, 7, 7)),
                    Vector256.Shuffle(left, Vector256.Create(4, 4, 5, 5, 6, 6, 7, 7))
                )
                .CopyTo(output.Slice(k + 8, 8));
        }

        return k;
    }

    // Rows of 8-bit channels as pixels: R, G, B and, where a holds a row, A.
    internal static void StoreBytes(
        SimdWidth width,
        ReadOnlySpan<ushort> r,
        ReadOnlySpan<ushort> g,
        ReadOnlySpan<ushort> b,
        ReadOnlySpan<ushort> a,
        Span<byte> output
    )
    {
        int pixel = a.IsEmpty ? 3 : 4;
        int i = width == SimdWidth.Scalar ? 0 : StoreBytesV128(r, g, b, a, output);
        for (int o = i * pixel; i < r.Length; i++, o += pixel)
        {
            output[o] = (byte)r[i];
            output[o + 1] = (byte)g[i];
            output[o + 2] = (byte)b[i];
            if (pixel == 4)
                output[o + 3] = (byte)a[i];
        }
    }

    private static int StoreBytesV128(
        ReadOnlySpan<ushort> r,
        ReadOnlySpan<ushort> g,
        ReadOnlySpan<ushort> b,
        ReadOnlySpan<ushort> a,
        Span<byte> output
    )
    {
        int i = 0;
        Vector128<byte> three = Vector128.Create((byte)0, 1, 2, 4, 5, 6, 8, 9, 10, 12, 13, 14, 255, 255, 255, 255);
        // Of three bytes a pixel, each store covers the first four of the next one's.
        for (; i + 8 <= r.Length && (!a.IsEmpty || (i * 3) + 28 <= output.Length); i += 8)
        {
            Vector128<ushort> blue = Vector128.Create(b.Slice(i, 8));
            Vector128<ushort> rg = Vector128.Create(r.Slice(i, 8)) | (Vector128.Create(g.Slice(i, 8)) << 8);
            Vector128<ushort> ba = a.IsEmpty ? blue : blue | (Vector128.Create(a.Slice(i, 8)) << 8);
            Vector128<byte> low = (Vector128.WidenLower(rg) | (Vector128.WidenLower(ba) << 16)).AsByte();
            Vector128<byte> high = (Vector128.WidenUpper(rg) | (Vector128.WidenUpper(ba) << 16)).AsByte();
            if (a.IsEmpty)
            {
                Vector128.Shuffle(low, three).CopyTo(output.Slice(i * 3, 16));
                Vector128.Shuffle(high, three).CopyTo(output.Slice((i * 3) + 12, 16));
            }
            else
            {
                low.CopyTo(output.Slice(i * 4, 16));
                high.CopyTo(output.Slice((i * 4) + 16, 16));
            }
        }

        return i;
    }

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
