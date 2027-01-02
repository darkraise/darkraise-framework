// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dsp/enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;

namespace Darkraise.Imaging.Codecs.WebP;

internal readonly record struct Vp8Histogram(int MaxValue, int LastNonZero);

// The C versions of the encoder's dsp/enc.c functions, plus TransformWHT_C of dsp/dec.c (the inverse WHT the encoder
// reconstructs with) and the work-buffer layout of enc/vp8i_enc.h. Every block is addressed with libwebp's BPS stride.
internal static partial class Vp8EncDsp
{
    public const int Bps = 32;
    public const int YuvSize = Bps * 16;
    public const int PredSize = 32 * Bps + 16 * Bps + 8 * Bps;
    public const int YOff = 0;
    public const int UOff = 16;
    public const int VOff = 16 + 8;

    public const int I16DC16 = 0 * 16 * Bps;
    public const int I16TM16 = I16DC16 + 16;
    public const int I16VE16 = 1 * 16 * Bps;
    public const int I16HE16 = I16VE16 + 16;
    public const int C8DC8 = 2 * 16 * Bps;
    public const int C8TM8 = C8DC8 + 1 * 16;
    public const int C8VE8 = 2 * 16 * Bps + 8 * Bps;
    public const int C8HE8 = C8VE8 + 1 * 16;
    public const int I4DC4 = 3 * 16 * Bps + 0;
    public const int I4TM4 = I4DC4 + 4;
    public const int I4VE4 = I4DC4 + 8;
    public const int I4HE4 = I4DC4 + 12;
    public const int I4RD4 = I4DC4 + 16;
    public const int I4VR4 = I4DC4 + 20;
    public const int I4LD4 = I4DC4 + 24;
    public const int I4VL4 = I4DC4 + 28;
    public const int I4HD4 = 3 * 16 * Bps + 4 * Bps;
    public const int I4HU4 = I4HD4 + 4;
    public const int I4TMP = I4HD4 + 8;

    public const int MaxCoeffThresh = 31;
    public const int MaxLevel = 2047;
    public const int QFix = 17;

    // csharpier-ignore
    private static ReadOnlySpan<int> DspScan =>
    [
        0 + 0 * Bps, 4 + 0 * Bps, 8 + 0 * Bps, 12 + 0 * Bps,
        0 + 4 * Bps, 4 + 4 * Bps, 8 + 4 * Bps, 12 + 4 * Bps,
        0 + 8 * Bps, 4 + 8 * Bps, 8 + 8 * Bps, 12 + 8 * Bps,
        0 + 12 * Bps, 4 + 12 * Bps, 8 + 12 * Bps, 12 + 12 * Bps,
        0 + 0 * Bps, 4 + 0 * Bps, 0 + 4 * Bps, 4 + 4 * Bps,
        8 + 0 * Bps, 12 + 0 * Bps, 8 + 4 * Bps, 12 + 4 * Bps,
    ];

    // clip1[255 + i] clips i in [-255, 510] to [0, 255].
    private static readonly byte[] Clip1 = BuildClip1();

    private static byte[] BuildClip1()
    {
        byte[] table = new byte[255 + 510 + 1];
        for (int i = -255; i <= 255 + 255; ++i)
        {
            table[255 + i] = Clip8b(i);
        }
        return table;
    }

    public static byte Clip8b(int v) =>
        (v & ~0xff) == 0 ? (byte)v
        : v < 0 ? (byte)0
        : (byte)255;

    public static int QuantDiv(uint n, uint iQ, uint b) => (int)((n * iQ + b) >> QFix);

    public static Vp8Histogram SetHistogramData(ReadOnlySpan<int> distribution)
    {
        int maxValue = 0,
            lastNonZero = 1;
        for (int k = 0; k <= MaxCoeffThresh; ++k)
        {
            int value = distribution[k];
            if (value > 0)
            {
                if (value > maxValue)
                {
                    maxValue = value;
                }
                lastNonZero = k;
            }
        }
        return new Vp8Histogram(maxValue, lastNonZero);
    }

    public static Vp8Histogram CollectHistogram(
        ReadOnlySpan<byte> reference,
        ReadOnlySpan<byte> pred,
        int startBlock,
        int endBlock
    )
    {
        Span<int> distribution = stackalloc int[MaxCoeffThresh + 1];
        Span<short> output = stackalloc short[32];
        for (int j = startBlock; j < endBlock; j += 2)
        {
            FTransform2(reference[DspScan[j]..], pred[DspScan[j]..], output);
            if (Vp8Dsp.Vectors)
                ClippedLevelsV128(output);
            else
                ClippedLevelsScalar(output);
            foreach (short level in output)
                ++distribution[level];
        }

        return SetHistogramData(distribution);
    }

    // The magnitude of each coefficient in eighths, MaxCoeffThresh at most.
    internal static void ClippedLevelsScalar(Span<short> levels)
    {
        for (int k = 0; k < levels.Length; ++k)
            levels[k] = (short)Math.Min(Math.Abs((int)levels[k]) >> 3, MaxCoeffThresh);
    }

    private static int Mul1(int a) => ((a * 20091) >> 16) + a;

    private static int Mul2(int a) => (a * 35468) >> 16;

    private static void ITransformOne(ReadOnlySpan<byte> reference, ReadOnlySpan<short> input, Span<byte> dst)
    {
        if (Vp8Dsp.Vectors)
            ITransformOneV128(reference, input, dst);
        else
            ITransformOneScalar(reference, input, dst);
    }

    internal static void ITransformOneScalar(ReadOnlySpan<byte> reference, ReadOnlySpan<short> input, Span<byte> dst)
    {
        Span<int> c = stackalloc int[16];
        for (int i = 0; i < 4; ++i)
        {
            int a = input[i] + input[8 + i];
            int b = input[i] - input[8 + i];
            int cc = Mul2(input[4 + i]) - Mul1(input[12 + i]);
            int d = Mul1(input[4 + i]) + Mul2(input[12 + i]);
            c[4 * i + 0] = a + d;
            c[4 * i + 1] = b + cc;
            c[4 * i + 2] = b - cc;
            c[4 * i + 3] = a - d;
        }
        for (int i = 0; i < 4; ++i)
        {
            int dc = c[i] + 4;
            int a = dc + c[8 + i];
            int b = dc - c[8 + i];
            int cc = Mul2(c[4 + i]) - Mul1(c[12 + i]);
            int d = Mul1(c[4 + i]) + Mul2(c[12 + i]);
            int row = i * Bps;
            dst[0 + row] = Clip8b(reference[0 + row] + ((a + d) >> 3));
            dst[1 + row] = Clip8b(reference[1 + row] + ((b + cc) >> 3));
            dst[2 + row] = Clip8b(reference[2 + row] + ((b - cc) >> 3));
            dst[3 + row] = Clip8b(reference[3 + row] + ((a - d) >> 3));
        }
    }

    public static void ITransform(ReadOnlySpan<byte> reference, ReadOnlySpan<short> input, Span<byte> dst, bool doTwo)
    {
        if (doTwo && Vp8Dsp.Vectors)
        {
            ITransform2V128(reference, input, dst);
            return;
        }

        ITransformOne(reference, input, dst);
        if (doTwo)
        {
            ITransformOne(reference[4..], input[16..], dst[4..]);
        }
    }

    public static void FTransform(ReadOnlySpan<byte> src, ReadOnlySpan<byte> reference, Span<short> output)
    {
        if (Vp8Dsp.Vectors)
            FTransformV128(src, reference, output);
        else
            FTransformScalar(src, reference, output);
    }

    internal static void FTransformScalar(ReadOnlySpan<byte> src, ReadOnlySpan<byte> reference, Span<short> output)
    {
        Span<int> tmp = stackalloc int[16];
        for (int i = 0; i < 4; ++i)
        {
            int s = i * Bps;
            int d0 = src[s + 0] - reference[s + 0];
            int d1 = src[s + 1] - reference[s + 1];
            int d2 = src[s + 2] - reference[s + 2];
            int d3 = src[s + 3] - reference[s + 3];
            int a0 = d0 + d3;
            int a1 = d1 + d2;
            int a2 = d1 - d2;
            int a3 = d0 - d3;
            tmp[0 + i * 4] = (a0 + a1) * 8;
            tmp[1 + i * 4] = (a2 * 2217 + a3 * 5352 + 1812) >> 9;
            tmp[2 + i * 4] = (a0 - a1) * 8;
            tmp[3 + i * 4] = (a3 * 2217 - a2 * 5352 + 937) >> 9;
        }
        for (int i = 0; i < 4; ++i)
        {
            int a0 = tmp[0 + i] + tmp[12 + i];
            int a1 = tmp[4 + i] + tmp[8 + i];
            int a2 = tmp[4 + i] - tmp[8 + i];
            int a3 = tmp[0 + i] - tmp[12 + i];
            output[0 + i] = (short)((a0 + a1 + 7) >> 4);
            output[4 + i] = (short)(((a2 * 2217 + a3 * 5352 + 12000) >> 16) + (a3 != 0 ? 1 : 0));
            output[8 + i] = (short)((a0 - a1 + 7) >> 4);
            output[12 + i] = (short)((a3 * 2217 - a2 * 5352 + 51000) >> 16);
        }
    }

    public static void FTransform2(ReadOnlySpan<byte> src, ReadOnlySpan<byte> reference, Span<short> output)
    {
        if (Vp8Dsp.Vectors)
        {
            FTransform2V128(src, reference, output);
            return;
        }

        FTransform(src, reference, output);
        FTransform(src[4..], reference[4..], output[16..]);
    }

    // in is the 16 blocks of 16 coefficients; only each block's DC is read.
    public static void FTransformWHT(ReadOnlySpan<short> input, Span<short> output)
    {
        Span<int> tmp = stackalloc int[16];
        for (int i = 0; i < 4; ++i)
        {
            int s = i * 64;
            int a0 = input[s + 0 * 16] + input[s + 2 * 16];
            int a1 = input[s + 1 * 16] + input[s + 3 * 16];
            int a2 = input[s + 1 * 16] - input[s + 3 * 16];
            int a3 = input[s + 0 * 16] - input[s + 2 * 16];
            tmp[0 + i * 4] = a0 + a1;
            tmp[1 + i * 4] = a3 + a2;
            tmp[2 + i * 4] = a3 - a2;
            tmp[3 + i * 4] = a0 - a1;
        }
        for (int i = 0; i < 4; ++i)
        {
            int a0 = tmp[0 + i] + tmp[8 + i];
            int a1 = tmp[4 + i] + tmp[12 + i];
            int a2 = tmp[4 + i] - tmp[12 + i];
            int a3 = tmp[0 + i] - tmp[8 + i];
            int b0 = a0 + a1;
            int b1 = a3 + a2;
            int b2 = a3 - a2;
            int b3 = a0 - a1;
            output[0 + i] = (short)(b0 >> 1);
            output[4 + i] = (short)(b1 >> 1);
            output[8 + i] = (short)(b2 >> 1);
            output[12 + i] = (short)(b3 >> 1);
        }
    }

    // TransformWHT_C of dsp/dec.c: writes each block's DC into out (16 blocks of 16 coefficients).
    public static void TransformWHT(ReadOnlySpan<short> input, Span<short> output)
    {
        Span<int> tmp = stackalloc int[16];
        for (int i = 0; i < 4; ++i)
        {
            int a0 = input[0 + i] + input[12 + i];
            int a1 = input[4 + i] + input[8 + i];
            int a2 = input[4 + i] - input[8 + i];
            int a3 = input[0 + i] - input[12 + i];
            tmp[0 + i] = a0 + a1;
            tmp[8 + i] = a0 - a1;
            tmp[4 + i] = a3 + a2;
            tmp[12 + i] = a3 - a2;
        }
        int o = 0;
        for (int i = 0; i < 4; ++i)
        {
            int dc = tmp[0 + i * 4] + 3;
            int a0 = dc + tmp[3 + i * 4];
            int a1 = tmp[1 + i * 4] + tmp[2 + i * 4];
            int a2 = tmp[1 + i * 4] - tmp[2 + i * 4];
            int a3 = dc - tmp[3 + i * 4];
            output[o + 0] = (short)((a0 + a1) >> 3);
            output[o + 16] = (short)((a3 + a2) >> 3);
            output[o + 32] = (short)((a0 - a1) >> 3);
            output[o + 48] = (short)((a3 - a2) >> 3);
            o += 64;
        }
    }

    private static void Fill(Span<byte> dst, int value, int size)
    {
        for (int j = 0; j < size; ++j)
        {
            dst.Slice(j * Bps, size).Fill((byte)value);
        }
    }

    // A null array is the C's NULL top or left pointer.
    private static void VerticalPred(Span<byte> dst, byte[]? top, int topOff, int size)
    {
        if (top != null)
        {
            for (int j = 0; j < size; ++j)
            {
                top.AsSpan(topOff, size).CopyTo(dst[(j * Bps)..]);
            }
        }
        else
        {
            Fill(dst, 127, size);
        }
    }

    private static void HorizontalPred(Span<byte> dst, byte[]? left, int leftOff, int size)
    {
        if (left != null)
        {
            for (int j = 0; j < size; ++j)
            {
                dst.Slice(j * Bps, size).Fill(left[leftOff + j]);
            }
        }
        else
        {
            Fill(dst, 129, size);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void TrueMotion(Span<byte> dst, byte[]? left, int leftOff, byte[]? top, int topOff, int size)
    {
        if (left != null)
        {
            if (top != null)
            {
                if (Vp8Dsp.Vectors)
                {
                    TrueMotionV128(dst, left.AsSpan(leftOff - 1, size + 1), top.AsSpan(topOff, size));
                    return;
                }

                int clip = 255 - left[leftOff - 1];
                for (int y = 0; y < size; ++y)
                {
                    int clipTable = clip + left[leftOff + y];
                    for (int x = 0; x < size; ++x)
                    {
                        dst[y * Bps + x] = Clip1[clipTable + top[topOff + x]];
                    }
                }
            }
            else
            {
                HorizontalPred(dst, left, leftOff, size);
            }
        }
        else
        {
            if (top != null)
            {
                VerticalPred(dst, top, topOff, size);
            }
            else
            {
                Fill(dst, 129, size);
            }
        }
    }

    private static void DCMode(Span<byte> dst, byte[]? left, int leftOff, byte[]? top, int topOff, int size, int round, int shift)
    {
        int dc = 0;
        if (top != null)
        {
            for (int j = 0; j < size; ++j)
            {
                dc += top[topOff + j];
            }
            if (left != null)
            {
                for (int j = 0; j < size; ++j)
                {
                    dc += left[leftOff + j];
                }
            }
            else
            {
                dc += dc;
            }
            dc = (dc + round) >> shift;
        }
        else if (left != null)
        {
            for (int j = 0; j < size; ++j)
            {
                dc += left[leftOff + j];
            }
            dc += dc;
            dc = (dc + round) >> shift;
        }
        else
        {
            dc = 0x80;
        }
        Fill(dst, dc, size);
    }

    // VP8EncPredChroma8 (IntraChromaPreds_C); the V samples are 8 past top and 16 past left.
    public static void EncPredChroma8(Span<byte> dst, byte[]? left, int leftOff, byte[]? top, int topOff)
    {
        DCMode(dst[C8DC8..], left, leftOff, top, topOff, 8, 8, 4);
        VerticalPred(dst[C8VE8..], top, topOff, 8);
        HorizontalPred(dst[C8HE8..], left, leftOff, 8);
        TrueMotion(dst[C8TM8..], left, leftOff, top, topOff, 8);
        dst = dst[8..];
        if (top != null)
        {
            topOff += 8;
        }
        if (left != null)
        {
            leftOff += 16;
        }
        DCMode(dst[C8DC8..], left, leftOff, top, topOff, 8, 8, 4);
        VerticalPred(dst[C8VE8..], top, topOff, 8);
        HorizontalPred(dst[C8HE8..], left, leftOff, 8);
        TrueMotion(dst[C8TM8..], left, leftOff, top, topOff, 8);
    }

    // VP8EncPredLuma16 (Intra16Preds_C).
    public static void EncPredLuma16(Span<byte> dst, byte[]? left, int leftOff, byte[]? top, int topOff)
    {
        DCMode(dst[I16DC16..], left, leftOff, top, topOff, 16, 16, 5);
        VerticalPred(dst[I16VE16..], top, topOff, 16);
        HorizontalPred(dst[I16HE16..], left, leftOff, 16);
        TrueMotion(dst[I16TM16..], left, leftOff, top, topOff, 16);
    }

    private static byte Avg3(int a, int b, int c) => (byte)((a + 2 * b + c + 2) >> 2);

    private static byte Avg2(int a, int b) => (byte)((a + b + 1) >> 1);

    private static void VE4(Span<byte> dst, byte[] top, int t)
    {
        byte v0 = Avg3(top[t - 1], top[t + 0], top[t + 1]);
        byte v1 = Avg3(top[t + 0], top[t + 1], top[t + 2]);
        byte v2 = Avg3(top[t + 1], top[t + 2], top[t + 3]);
        byte v3 = Avg3(top[t + 2], top[t + 3], top[t + 4]);
        for (int i = 0; i < 4; ++i)
        {
            dst[i * Bps + 0] = v0;
            dst[i * Bps + 1] = v1;
            dst[i * Bps + 2] = v2;
            dst[i * Bps + 3] = v3;
        }
    }

    private static void HE4(Span<byte> dst, byte[] top, int t)
    {
        int x = top[t - 1];
        int i = top[t - 2];
        int j = top[t - 3];
        int k = top[t - 4];
        int l = top[t - 5];
        dst.Slice(0 * Bps, 4).Fill(Avg3(x, i, j));
        dst.Slice(1 * Bps, 4).Fill(Avg3(i, j, k));
        dst.Slice(2 * Bps, 4).Fill(Avg3(j, k, l));
        dst.Slice(3 * Bps, 4).Fill(Avg3(k, l, l));
    }

    private static void DC4(Span<byte> dst, byte[] top, int t)
    {
        uint dc = 4;
        for (int i = 0; i < 4; ++i)
        {
            dc += (uint)(top[t + i] + top[t - 5 + i]);
        }
        Fill(dst, (int)(dc >> 3), 4);
    }

    private static void RD4(Span<byte> dst, byte[] top, int t)
    {
        int x = top[t - 1];
        int i = top[t - 2];
        int j = top[t - 3];
        int k = top[t - 4];
        int l = top[t - 5];
        int a = top[t + 0];
        int b = top[t + 1];
        int c = top[t + 2];
        int d = top[t + 3];
        dst[0 + 3 * Bps] = Avg3(j, k, l);
        dst[0 + 2 * Bps] = dst[1 + 3 * Bps] = Avg3(i, j, k);
        dst[0 + 1 * Bps] = dst[1 + 2 * Bps] = dst[2 + 3 * Bps] = Avg3(x, i, j);
        dst[0 + 0 * Bps] = dst[1 + 1 * Bps] = dst[2 + 2 * Bps] = dst[3 + 3 * Bps] = Avg3(a, x, i);
        dst[1 + 0 * Bps] = dst[2 + 1 * Bps] = dst[3 + 2 * Bps] = Avg3(b, a, x);
        dst[2 + 0 * Bps] = dst[3 + 1 * Bps] = Avg3(c, b, a);
        dst[3 + 0 * Bps] = Avg3(d, c, b);
    }

    private static void LD4(Span<byte> dst, byte[] top, int t)
    {
        int a = top[t + 0];
        int b = top[t + 1];
        int c = top[t + 2];
        int d = top[t + 3];
        int e = top[t + 4];
        int f = top[t + 5];
        int g = top[t + 6];
        int h = top[t + 7];
        dst[0 + 0 * Bps] = Avg3(a, b, c);
        dst[1 + 0 * Bps] = dst[0 + 1 * Bps] = Avg3(b, c, d);
        dst[2 + 0 * Bps] = dst[1 + 1 * Bps] = dst[0 + 2 * Bps] = Avg3(c, d, e);
        dst[3 + 0 * Bps] = dst[2 + 1 * Bps] = dst[1 + 2 * Bps] = dst[0 + 3 * Bps] = Avg3(d, e, f);
        dst[3 + 1 * Bps] = dst[2 + 2 * Bps] = dst[1 + 3 * Bps] = Avg3(e, f, g);
        dst[3 + 2 * Bps] = dst[2 + 3 * Bps] = Avg3(f, g, h);
        dst[3 + 3 * Bps] = Avg3(g, h, h);
    }

    private static void VR4(Span<byte> dst, byte[] top, int t)
    {
        int x = top[t - 1];
        int i = top[t - 2];
        int j = top[t - 3];
        int k = top[t - 4];
        int a = top[t + 0];
        int b = top[t + 1];
        int c = top[t + 2];
        int d = top[t + 3];
        dst[0 + 0 * Bps] = dst[1 + 2 * Bps] = Avg2(x, a);
        dst[1 + 0 * Bps] = dst[2 + 2 * Bps] = Avg2(a, b);
        dst[2 + 0 * Bps] = dst[3 + 2 * Bps] = Avg2(b, c);
        dst[3 + 0 * Bps] = Avg2(c, d);

        dst[0 + 3 * Bps] = Avg3(k, j, i);
        dst[0 + 2 * Bps] = Avg3(j, i, x);
        dst[0 + 1 * Bps] = dst[1 + 3 * Bps] = Avg3(i, x, a);
        dst[1 + 1 * Bps] = dst[2 + 3 * Bps] = Avg3(x, a, b);
        dst[2 + 1 * Bps] = dst[3 + 3 * Bps] = Avg3(a, b, c);
        dst[3 + 1 * Bps] = Avg3(b, c, d);
    }

    private static void VL4(Span<byte> dst, byte[] top, int t)
    {
        int a = top[t + 0];
        int b = top[t + 1];
        int c = top[t + 2];
        int d = top[t + 3];
        int e = top[t + 4];
        int f = top[t + 5];
        int g = top[t + 6];
        int h = top[t + 7];
        dst[0 + 0 * Bps] = Avg2(a, b);
        dst[1 + 0 * Bps] = dst[0 + 2 * Bps] = Avg2(b, c);
        dst[2 + 0 * Bps] = dst[1 + 2 * Bps] = Avg2(c, d);
        dst[3 + 0 * Bps] = dst[2 + 2 * Bps] = Avg2(d, e);

        dst[0 + 1 * Bps] = Avg3(a, b, c);
        dst[1 + 1 * Bps] = dst[0 + 3 * Bps] = Avg3(b, c, d);
        dst[2 + 1 * Bps] = dst[1 + 3 * Bps] = Avg3(c, d, e);
        dst[3 + 1 * Bps] = dst[2 + 3 * Bps] = Avg3(d, e, f);
        dst[3 + 2 * Bps] = Avg3(e, f, g);
        dst[3 + 3 * Bps] = Avg3(f, g, h);
    }

    private static void HU4(Span<byte> dst, byte[] top, int t)
    {
        int i = top[t - 2];
        int j = top[t - 3];
        int k = top[t - 4];
        int l = top[t - 5];
        dst[0 + 0 * Bps] = Avg2(i, j);
        dst[2 + 0 * Bps] = dst[0 + 1 * Bps] = Avg2(j, k);
        dst[2 + 1 * Bps] = dst[0 + 2 * Bps] = Avg2(k, l);
        dst[1 + 0 * Bps] = Avg3(i, j, k);
        dst[3 + 0 * Bps] = dst[1 + 1 * Bps] = Avg3(j, k, l);
        dst[3 + 1 * Bps] = dst[1 + 2 * Bps] = Avg3(k, l, l);
        dst[3 + 2 * Bps] = dst[2 + 2 * Bps] = dst[0 + 3 * Bps] = dst[1 + 3 * Bps] = dst[2 + 3 * Bps] = dst[3 + 3 * Bps] = (byte)l;
    }

    private static void HD4(Span<byte> dst, byte[] top, int t)
    {
        int x = top[t - 1];
        int i = top[t - 2];
        int j = top[t - 3];
        int k = top[t - 4];
        int l = top[t - 5];
        int a = top[t + 0];
        int b = top[t + 1];
        int c = top[t + 2];

        dst[0 + 0 * Bps] = dst[2 + 1 * Bps] = Avg2(i, x);
        dst[0 + 1 * Bps] = dst[2 + 2 * Bps] = Avg2(j, i);
        dst[0 + 2 * Bps] = dst[2 + 3 * Bps] = Avg2(k, j);
        dst[0 + 3 * Bps] = Avg2(l, k);

        dst[3 + 0 * Bps] = Avg3(a, b, c);
        dst[2 + 0 * Bps] = Avg3(x, a, b);
        dst[1 + 0 * Bps] = dst[3 + 1 * Bps] = Avg3(i, x, a);
        dst[1 + 1 * Bps] = dst[3 + 2 * Bps] = Avg3(j, i, x);
        dst[1 + 2 * Bps] = dst[3 + 3 * Bps] = Avg3(k, j, i);
        dst[1 + 3 * Bps] = Avg3(l, k, j);
    }

    private static void TM4(Span<byte> dst, byte[] top, int t)
    {
        int clip = 255 - top[t - 1];
        for (int y = 0; y < 4; ++y)
        {
            int clipTable = clip + top[t - 2 - y];
            for (int x = 0; x < 4; ++x)
            {
                dst[y * Bps + x] = Clip1[clipTable + top[t + x]];
            }
        }
    }

    // VP8EncPredLuma4 (Intra4Preds_C): left samples are top[-5 .. -2], top-left top[-1], top top[0..3] and top-right
    // top[4..7].
    public static void EncPredLuma4(Span<byte> dst, byte[] top, int topOff)
    {
        DC4(dst[I4DC4..], top, topOff);
        TM4(dst[I4TM4..], top, topOff);
        VE4(dst[I4VE4..], top, topOff);
        HE4(dst[I4HE4..], top, topOff);
        RD4(dst[I4RD4..], top, topOff);
        VR4(dst[I4VR4..], top, topOff);
        LD4(dst[I4LD4..], top, topOff);
        VL4(dst[I4VL4..], top, topOff);
        HD4(dst[I4HD4..], top, topOff);
        HU4(dst[I4HU4..], top, topOff);
    }

    internal static int GetSSE(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, int w, int h) =>
        Vp8Dsp.Vectors ? GetSSEV128(a, b, w, h) : GetSSEScalar(a, b, w, h);

    internal static int GetSSEScalar(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, int w, int h)
    {
        int count = 0;
        for (int y = 0; y < h; ++y)
        {
            for (int x = 0; x < w; ++x)
            {
                int diff = a[y * Bps + x] - b[y * Bps + x];
                count += diff * diff;
            }
        }
        return count;
    }

    public static int SSE16x16(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) => GetSSE(a, b, 16, 16);

    public static int SSE16x8(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) => GetSSE(a, b, 16, 8);

    public static int SSE8x8(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) => GetSSE(a, b, 8, 8);

    public static int SSE4x4(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) => GetSSE(a, b, 4, 4);

    public static void Mean16x4(ReadOnlySpan<byte> reference, Span<uint> dc)
    {
        for (int k = 0; k < 4; ++k)
        {
            uint avg = 0;
            for (int y = 0; y < 4; ++y)
            {
                for (int x = 0; x < 4; ++x)
                {
                    avg += reference[k * 4 + x + y * Bps];
                }
            }
            dc[k] = avg;
        }
    }

    // w is a row-major 4x4 symmetric weight matrix.
    private static int TTransform(ReadOnlySpan<byte> input, ReadOnlySpan<ushort> w)
    {
        int sum = 0;
        Span<int> tmp = stackalloc int[16];
        for (int i = 0; i < 4; ++i)
        {
            int s = i * Bps;
            int a0 = input[s + 0] + input[s + 2];
            int a1 = input[s + 1] + input[s + 3];
            int a2 = input[s + 1] - input[s + 3];
            int a3 = input[s + 0] - input[s + 2];
            tmp[0 + i * 4] = a0 + a1;
            tmp[1 + i * 4] = a3 + a2;
            tmp[2 + i * 4] = a3 - a2;
            tmp[3 + i * 4] = a0 - a1;
        }
        for (int i = 0; i < 4; ++i)
        {
            int a0 = tmp[0 + i] + tmp[8 + i];
            int a1 = tmp[4 + i] + tmp[12 + i];
            int a2 = tmp[4 + i] - tmp[12 + i];
            int a3 = tmp[0 + i] - tmp[8 + i];
            int b0 = a0 + a1;
            int b1 = a3 + a2;
            int b2 = a3 - a2;
            int b3 = a0 - a1;

            sum += w[i + 0] * Math.Abs(b0);
            sum += w[i + 4] * Math.Abs(b1);
            sum += w[i + 8] * Math.Abs(b2);
            sum += w[i + 12] * Math.Abs(b3);
        }
        return sum;
    }

    public static int TDisto4x4(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<ushort> w) =>
        Vp8Dsp.Vectors ? TDisto4x4V128(a, b, w) : TDisto4x4Scalar(a, b, w);

    internal static int TDisto4x4Scalar(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<ushort> w)
    {
        int sum1 = TTransform(a, w);
        int sum2 = TTransform(b, w);
        return Math.Abs(sum2 - sum1) >> 5;
    }

    public static int TDisto16x16(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<ushort> w)
    {
        int d = 0;
        for (int y = 0; y < 16 * Bps; y += 4 * Bps)
        {
            for (int x = 0; x < 16; x += 4)
            {
                d += TDisto4x4(a[(x + y)..], b[(x + y)..], w);
            }
        }
        return d;
    }

    // VP8EncQuantizeBlock, also VP8EncQuantizeBlockWHT.
    public static int QuantizeBlock(Span<short> input, Span<short> output, Vp8Matrix mtx) =>
        Vp8Dsp.Vectors ? QuantizeBlockV128(input, output, mtx) : QuantizeBlockScalar(input, output, mtx);

    internal static int QuantizeBlockScalar(Span<short> input, Span<short> output, Vp8Matrix mtx)
    {
        ReadOnlySpan<byte> zigzag = Vp8Tables.Zigzag;
        int last = -1;
        for (int n = 0; n < 16; ++n)
        {
            int j = zigzag[n];
            bool sign = input[j] < 0;
            uint coeff = (uint)((sign ? -input[j] : input[j]) + mtx.Sharpen[j]);
            if (coeff > mtx.ZThresh[j])
            {
                uint q = mtx.Q[j];
                uint iQ = mtx.IQ[j];
                uint b = mtx.Bias[j];
                int level = QuantDiv(coeff, iQ, b);
                if (level > MaxLevel)
                {
                    level = MaxLevel;
                }
                if (sign)
                {
                    level = -level;
                }
                input[j] = (short)(level * (int)q);
                output[n] = (short)level;
                if (level != 0)
                {
                    last = n;
                }
            }
            else
            {
                output[n] = 0;
                input[j] = 0;
            }
        }
        return last >= 0 ? 1 : 0;
    }

    public static int Quantize2Blocks(Span<short> input, Span<short> output, Vp8Matrix mtx)
    {
        int nz = QuantizeBlock(input[..16], output[..16], mtx) << 0;
        nz |= QuantizeBlock(input.Slice(16, 16), output.Slice(16, 16), mtx) << 1;
        return nz;
    }

    private static void Copy(ReadOnlySpan<byte> src, Span<byte> dst, int w, int h)
    {
        for (int y = 0; y < h; ++y)
        {
            src.Slice(y * Bps, w).CopyTo(dst[(y * Bps)..]);
        }
    }

    public static void Copy4x4(ReadOnlySpan<byte> src, Span<byte> dst) => Copy(src, dst, 4, 4);

    public static void Copy16x8(ReadOnlySpan<byte> src, Span<byte> dst) => Copy(src, dst, 16, 8);
}
