// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dsp/dec.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.WebP;

// libwebp's scalar decoding kernels (the _C functions of dsp/dec.c): inverse transforms, intra predictors and the
// in-loop filters. A block is addressed as libwebp's pointer is, by an offset into a buffer: predictors and transforms
// work in the BPS-stride scratch block, whose rows above and column to the left hold the neighbouring samples; filters
// work in the row caches with the caller's stride. The clip tables (dec_clip_tables.c) are clamps over the same ranges.
internal static partial class Vp8Dsp
{
    internal const int Bps = 32;

    // Each kernel with a 128-bit twin runs it wherever 128-bit vectors are accelerated; the twins equal the scalar
    // bodies bit for bit (Vp8Dsp.Vector.cs).
    internal static readonly bool Vectors = SimdSupport.Detected != SimdWidth.Scalar;

    private const int TransformC1 = 20091;
    private const int TransformC2 = 35468;

    private static int Mul1(int a) => ((a * TransformC1) >> 16) + a;

    private static int Mul2(int a) => (a * TransformC2) >> 16;

    private static byte Clip8(int v) =>
        (v & ~0xff) == 0 ? (byte)v
        : v < 0 ? (byte)0
        : (byte)255;

    // VP8kclip1, VP8ksclip1, VP8ksclip2 and VP8kabs0: indexes always within the tables' ranges.
    private static byte Clip1(int v) => (byte)Math.Clamp(v, 0, 255);

    private static int SClip1(int v) => Math.Clamp(v, -128, 127);

    private static int SClip2(int v) => Math.Clamp(v, -16, 15);

    private static void Store(Span<byte> dst, int at, int v) => dst[at] = Clip8(dst[at] + (v >> 3));

    // TransformOne_C (section 14.4): the inverse DCT of one 4x4 block added to the prediction at dst.
    internal static void Transform(ReadOnlySpan<short> input, Span<byte> buffer, int dst)
    {
        if (Vectors)
            TransformV128(input, buffer, dst);
        else
            TransformScalar(input, buffer, dst);
    }

    internal static void TransformScalar(ReadOnlySpan<short> input, Span<byte> buffer, int dst)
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
            int row = dst + i * Bps;
            Store(buffer, row + 0, a + d);
            Store(buffer, row + 1, b + cc);
            Store(buffer, row + 2, b - cc);
            Store(buffer, row + 3, a - d);
        }
    }

    // TransformTwo_C: one block, or two side by side.
    internal static void TransformTwo(ReadOnlySpan<short> input, Span<byte> buffer, int dst, bool doTwo)
    {
        Transform(input, buffer, dst);
        if (doTwo)
            Transform(input[16..], buffer, dst + 4);
    }

    // TransformAC3_C: only input[0], input[1] and input[4] are non-zero.
    internal static void TransformAc3(ReadOnlySpan<short> input, Span<byte> buffer, int dst)
    {
        int a = input[0] + 4;
        int c4 = Mul2(input[4]);
        int d4 = Mul1(input[4]);
        int c1 = Mul2(input[1]);
        int d1 = Mul1(input[1]);
        Store2(buffer, dst, 0, a + d4, d1, c1);
        Store2(buffer, dst, 1, a + c4, d1, c1);
        Store2(buffer, dst, 2, a - c4, d1, c1);
        Store2(buffer, dst, 3, a - d4, d1, c1);
    }

    private static void Store2(Span<byte> buffer, int dst, int y, int dc, int d, int c)
    {
        int row = dst + y * Bps;
        Store(buffer, row + 0, dc + d);
        Store(buffer, row + 1, dc + c);
        Store(buffer, row + 2, dc - c);
        Store(buffer, row + 3, dc - d);
    }

    // TransformDC_C: only the DC coefficient is non-zero.
    internal static void TransformDc(ReadOnlySpan<short> input, Span<byte> buffer, int dst)
    {
        int dc = input[0] + 4;
        for (int j = 0; j < 4; ++j)
        for (int i = 0; i < 4; ++i)
            Store(buffer, dst + i + j * Bps, dc);
    }

    // TransformUV_C: the four blocks of an 8x8 chroma block.
    internal static void TransformUv(ReadOnlySpan<short> input, Span<byte> buffer, int dst)
    {
        TransformTwo(input, buffer, dst, true);
        TransformTwo(input[(2 * 16)..], buffer, dst + 4 * Bps, true);
    }

    // TransformDCUV_C: the DC-only transform of each chroma block whose DC is non-zero.
    internal static void TransformDcUv(ReadOnlySpan<short> input, Span<byte> buffer, int dst)
    {
        if (input[0 * 16] != 0)
            TransformDc(input, buffer, dst);
        if (input[1 * 16] != 0)
            TransformDc(input[16..], buffer, dst + 4);
        if (input[2 * 16] != 0)
            TransformDc(input[32..], buffer, dst + 4 * Bps);
        if (input[3 * 16] != 0)
            TransformDc(input[48..], buffer, dst + 4 * Bps + 4);
    }

    // VP8PredLuma16 (modes 0-3, then 4-6 the DC variants without top, left or both).
    internal static void PredLuma16(int mode, Span<byte> buffer, int dst)
    {
        switch (mode)
        {
            case 0:
            {
                int dc = 16;
                for (int j = 0; j < 16; ++j)
                    dc += buffer[dst - 1 + j * Bps] + buffer[dst + j - Bps];
                Put(buffer, dst, 16, (byte)(dc >> 5));
                break;
            }
            case 1:
                TrueMotion(buffer, dst, 16);
                break;
            case 2:
                for (int j = 0; j < 16; ++j)
                    buffer.Slice(dst - Bps, 16).CopyTo(buffer[(dst + j * Bps)..]);
                break;
            case 3:
                for (int j = 0; j < 16; ++j)
                    buffer.Slice(dst + j * Bps, 16).Fill(buffer[dst + j * Bps - 1]);
                break;
            case 4:
            {
                int dc = 8;
                for (int j = 0; j < 16; ++j)
                    dc += buffer[dst - 1 + j * Bps];
                Put(buffer, dst, 16, (byte)(dc >> 4));
                break;
            }
            case 5:
            {
                int dc = 8;
                for (int i = 0; i < 16; ++i)
                    dc += buffer[dst + i - Bps];
                Put(buffer, dst, 16, (byte)(dc >> 4));
                break;
            }
            default:
                Put(buffer, dst, 16, 0x80);
                break;
        }
    }

    // VP8PredChroma8 (same mode numbering as PredLuma16).
    internal static void PredChroma8(int mode, Span<byte> buffer, int dst)
    {
        switch (mode)
        {
            case 0:
            {
                int dc = 8;
                for (int i = 0; i < 8; ++i)
                    dc += buffer[dst + i - Bps] + buffer[dst - 1 + i * Bps];
                Put(buffer, dst, 8, (byte)(dc >> 4));
                break;
            }
            case 1:
                TrueMotion(buffer, dst, 8);
                break;
            case 2:
                for (int j = 0; j < 8; ++j)
                    buffer.Slice(dst - Bps, 8).CopyTo(buffer[(dst + j * Bps)..]);
                break;
            case 3:
                for (int j = 0; j < 8; ++j)
                    buffer.Slice(dst + j * Bps, 8).Fill(buffer[dst + j * Bps - 1]);
                break;
            case 4:
            {
                int dc = 4;
                for (int i = 0; i < 8; ++i)
                    dc += buffer[dst - 1 + i * Bps];
                Put(buffer, dst, 8, (byte)(dc >> 3));
                break;
            }
            case 5:
            {
                int dc = 4;
                for (int i = 0; i < 8; ++i)
                    dc += buffer[dst + i - Bps];
                Put(buffer, dst, 8, (byte)(dc >> 3));
                break;
            }
            default:
                Put(buffer, dst, 8, 0x80);
                break;
        }
    }

    private static void Put(Span<byte> buffer, int dst, int size, byte value)
    {
        for (int j = 0; j < size; ++j)
            buffer.Slice(dst + j * Bps, size).Fill(value);
    }

    private static void TrueMotion(Span<byte> buffer, int dst, int size)
    {
        int top = dst - Bps;
        int topLeft = buffer[top - 1];
        for (int y = 0; y < size; ++y)
        {
            int left = buffer[dst + y * Bps - 1] - topLeft;
            for (int x = 0; x < size; ++x)
                buffer[dst + y * Bps + x] = Clip1(buffer[top + x] + left);
        }
    }

    private static byte Avg3(int a, int b, int c) => (byte)((a + 2 * b + c + 2) >> 2);

    private static byte Avg2(int a, int b) => (byte)((a + b + 1) >> 1);

    // VP8PredLuma4: B_DC_PRED, B_TM_PRED, B_VE_PRED, B_HE_PRED, B_RD_PRED, B_VR_PRED, B_LD_PRED, B_VL_PRED,
    // B_HD_PRED, B_HU_PRED (modes 0-9).
    internal static void PredLuma4(int mode, Span<byte> b, int dst)
    {
        int t = dst - Bps;
        switch (mode)
        {
            case 0:
            {
                int dc = 4;
                for (int i = 0; i < 4; ++i)
                    dc += b[t + i] + b[dst - 1 + i * Bps];
                dc >>= 3;
                for (int i = 0; i < 4; ++i)
                    b.Slice(dst + i * Bps, 4).Fill((byte)dc);
                break;
            }
            case 1:
                TrueMotion(b, dst, 4);
                break;
            case 2:
            {
                byte v0 = Avg3(b[t - 1], b[t], b[t + 1]);
                byte v1 = Avg3(b[t], b[t + 1], b[t + 2]);
                byte v2 = Avg3(b[t + 1], b[t + 2], b[t + 3]);
                byte v3 = Avg3(b[t + 2], b[t + 3], b[t + 4]);
                for (int i = 0; i < 4; ++i)
                {
                    int row = dst + i * Bps;
                    b[row] = v0;
                    b[row + 1] = v1;
                    b[row + 2] = v2;
                    b[row + 3] = v3;
                }
                break;
            }
            case 3:
            {
                int a = b[dst - 1 - Bps];
                int bb = b[dst - 1];
                int c = b[dst - 1 + Bps];
                int d = b[dst - 1 + 2 * Bps];
                int e = b[dst - 1 + 3 * Bps];
                b.Slice(dst + 0 * Bps, 4).Fill(Avg3(a, bb, c));
                b.Slice(dst + 1 * Bps, 4).Fill(Avg3(bb, c, d));
                b.Slice(dst + 2 * Bps, 4).Fill(Avg3(c, d, e));
                b.Slice(dst + 3 * Bps, 4).Fill(Avg3(d, e, e));
                break;
            }
            case 4:
                Rd4(b, dst);
                break;
            case 5:
                Vr4(b, dst);
                break;
            case 6:
                Ld4(b, dst);
                break;
            case 7:
                Vl4(b, dst);
                break;
            case 8:
                Hd4(b, dst);
                break;
            default:
                Hu4(b, dst);
                break;
        }
    }

    private static void Set(Span<byte> b, int dst, int x, int y, byte v) => b[dst + x + y * Bps] = v;

    private static void Rd4(Span<byte> b, int dst)
    {
        int i = b[dst - 1 + 0 * Bps];
        int j = b[dst - 1 + 1 * Bps];
        int k = b[dst - 1 + 2 * Bps];
        int l = b[dst - 1 + 3 * Bps];
        int x = b[dst - 1 - Bps];
        int a = b[dst - Bps];
        int bb = b[dst + 1 - Bps];
        int c = b[dst + 2 - Bps];
        int d = b[dst + 3 - Bps];
        Set(b, dst, 0, 3, Avg3(j, k, l));
        byte v = Avg3(i, j, k);
        Set(b, dst, 1, 3, v);
        Set(b, dst, 0, 2, v);
        v = Avg3(x, i, j);
        Set(b, dst, 2, 3, v);
        Set(b, dst, 1, 2, v);
        Set(b, dst, 0, 1, v);
        v = Avg3(a, x, i);
        Set(b, dst, 3, 3, v);
        Set(b, dst, 2, 2, v);
        Set(b, dst, 1, 1, v);
        Set(b, dst, 0, 0, v);
        v = Avg3(bb, a, x);
        Set(b, dst, 3, 2, v);
        Set(b, dst, 2, 1, v);
        Set(b, dst, 1, 0, v);
        v = Avg3(c, bb, a);
        Set(b, dst, 3, 1, v);
        Set(b, dst, 2, 0, v);
        Set(b, dst, 3, 0, Avg3(d, c, bb));
    }

    private static void Ld4(Span<byte> b, int dst)
    {
        int t = dst - Bps;
        int a = b[t];
        int bb = b[t + 1];
        int c = b[t + 2];
        int d = b[t + 3];
        int e = b[t + 4];
        int f = b[t + 5];
        int g = b[t + 6];
        int h = b[t + 7];
        Set(b, dst, 0, 0, Avg3(a, bb, c));
        byte v = Avg3(bb, c, d);
        Set(b, dst, 1, 0, v);
        Set(b, dst, 0, 1, v);
        v = Avg3(c, d, e);
        Set(b, dst, 2, 0, v);
        Set(b, dst, 1, 1, v);
        Set(b, dst, 0, 2, v);
        v = Avg3(d, e, f);
        Set(b, dst, 3, 0, v);
        Set(b, dst, 2, 1, v);
        Set(b, dst, 1, 2, v);
        Set(b, dst, 0, 3, v);
        v = Avg3(e, f, g);
        Set(b, dst, 3, 1, v);
        Set(b, dst, 2, 2, v);
        Set(b, dst, 1, 3, v);
        v = Avg3(f, g, h);
        Set(b, dst, 3, 2, v);
        Set(b, dst, 2, 3, v);
        Set(b, dst, 3, 3, Avg3(g, h, h));
    }

    private static void Vr4(Span<byte> b, int dst)
    {
        int i = b[dst - 1 + 0 * Bps];
        int j = b[dst - 1 + 1 * Bps];
        int k = b[dst - 1 + 2 * Bps];
        int x = b[dst - 1 - Bps];
        int a = b[dst - Bps];
        int bb = b[dst + 1 - Bps];
        int c = b[dst + 2 - Bps];
        int d = b[dst + 3 - Bps];
        byte v = Avg2(x, a);
        Set(b, dst, 0, 0, v);
        Set(b, dst, 1, 2, v);
        v = Avg2(a, bb);
        Set(b, dst, 1, 0, v);
        Set(b, dst, 2, 2, v);
        v = Avg2(bb, c);
        Set(b, dst, 2, 0, v);
        Set(b, dst, 3, 2, v);
        Set(b, dst, 3, 0, Avg2(c, d));

        Set(b, dst, 0, 3, Avg3(k, j, i));
        Set(b, dst, 0, 2, Avg3(j, i, x));
        v = Avg3(i, x, a);
        Set(b, dst, 0, 1, v);
        Set(b, dst, 1, 3, v);
        v = Avg3(x, a, bb);
        Set(b, dst, 1, 1, v);
        Set(b, dst, 2, 3, v);
        v = Avg3(a, bb, c);
        Set(b, dst, 2, 1, v);
        Set(b, dst, 3, 3, v);
        Set(b, dst, 3, 1, Avg3(bb, c, d));
    }

    private static void Vl4(Span<byte> b, int dst)
    {
        int t = dst - Bps;
        int a = b[t];
        int bb = b[t + 1];
        int c = b[t + 2];
        int d = b[t + 3];
        int e = b[t + 4];
        int f = b[t + 5];
        int g = b[t + 6];
        int h = b[t + 7];
        Set(b, dst, 0, 0, Avg2(a, bb));
        byte v = Avg2(bb, c);
        Set(b, dst, 1, 0, v);
        Set(b, dst, 0, 2, v);
        v = Avg2(c, d);
        Set(b, dst, 2, 0, v);
        Set(b, dst, 1, 2, v);
        v = Avg2(d, e);
        Set(b, dst, 3, 0, v);
        Set(b, dst, 2, 2, v);

        Set(b, dst, 0, 1, Avg3(a, bb, c));
        v = Avg3(bb, c, d);
        Set(b, dst, 1, 1, v);
        Set(b, dst, 0, 3, v);
        v = Avg3(c, d, e);
        Set(b, dst, 2, 1, v);
        Set(b, dst, 1, 3, v);
        v = Avg3(d, e, f);
        Set(b, dst, 3, 1, v);
        Set(b, dst, 2, 3, v);
        Set(b, dst, 3, 2, Avg3(e, f, g));
        Set(b, dst, 3, 3, Avg3(f, g, h));
    }

    private static void Hu4(Span<byte> b, int dst)
    {
        int i = b[dst - 1 + 0 * Bps];
        int j = b[dst - 1 + 1 * Bps];
        int k = b[dst - 1 + 2 * Bps];
        int l = b[dst - 1 + 3 * Bps];
        Set(b, dst, 0, 0, Avg2(i, j));
        byte v = Avg2(j, k);
        Set(b, dst, 2, 0, v);
        Set(b, dst, 0, 1, v);
        v = Avg2(k, l);
        Set(b, dst, 2, 1, v);
        Set(b, dst, 0, 2, v);
        Set(b, dst, 1, 0, Avg3(i, j, k));
        v = Avg3(j, k, l);
        Set(b, dst, 3, 0, v);
        Set(b, dst, 1, 1, v);
        v = Avg3(k, l, l);
        Set(b, dst, 3, 1, v);
        Set(b, dst, 1, 2, v);
        Set(b, dst, 3, 2, (byte)l);
        Set(b, dst, 2, 2, (byte)l);
        Set(b, dst, 0, 3, (byte)l);
        Set(b, dst, 1, 3, (byte)l);
        Set(b, dst, 2, 3, (byte)l);
        Set(b, dst, 3, 3, (byte)l);
    }

    private static void Hd4(Span<byte> b, int dst)
    {
        int i = b[dst - 1 + 0 * Bps];
        int j = b[dst - 1 + 1 * Bps];
        int k = b[dst - 1 + 2 * Bps];
        int l = b[dst - 1 + 3 * Bps];
        int x = b[dst - 1 - Bps];
        int a = b[dst - Bps];
        int bb = b[dst + 1 - Bps];
        int c = b[dst + 2 - Bps];

        byte v = Avg2(i, x);
        Set(b, dst, 0, 0, v);
        Set(b, dst, 2, 1, v);
        v = Avg2(j, i);
        Set(b, dst, 0, 1, v);
        Set(b, dst, 2, 2, v);
        v = Avg2(k, j);
        Set(b, dst, 0, 2, v);
        Set(b, dst, 2, 3, v);
        Set(b, dst, 0, 3, Avg2(l, k));

        Set(b, dst, 3, 0, Avg3(a, bb, c));
        Set(b, dst, 2, 0, Avg3(x, a, bb));
        v = Avg3(i, x, a);
        Set(b, dst, 1, 0, v);
        Set(b, dst, 3, 1, v);
        v = Avg3(j, i, x);
        Set(b, dst, 1, 1, v);
        Set(b, dst, 3, 2, v);
        v = Avg3(k, j, i);
        Set(b, dst, 1, 2, v);
        Set(b, dst, 3, 3, v);
        Set(b, dst, 1, 3, Avg3(l, k, j));
    }

    // DoFilter2_C: 4 pixels in, 2 pixels out.
    private static void DoFilter2(Span<byte> p, int at, int step)
    {
        int p1 = p[at - 2 * step];
        int p0 = p[at - step];
        int q0 = p[at];
        int q1 = p[at + step];
        int a = 3 * (q0 - p0) + SClip1(p1 - q1);
        int a1 = SClip2((a + 4) >> 3);
        int a2 = SClip2((a + 3) >> 3);
        p[at - step] = Clip1(p0 + a2);
        p[at] = Clip1(q0 - a1);
    }

    // DoFilter4_C: 4 pixels in, 4 pixels out.
    private static void DoFilter4(Span<byte> p, int at, int step)
    {
        int p1 = p[at - 2 * step];
        int p0 = p[at - step];
        int q0 = p[at];
        int q1 = p[at + step];
        int a = 3 * (q0 - p0);
        int a1 = SClip2((a + 4) >> 3);
        int a2 = SClip2((a + 3) >> 3);
        int a3 = (a1 + 1) >> 1;
        p[at - 2 * step] = Clip1(p1 + a3);
        p[at - step] = Clip1(p0 + a2);
        p[at] = Clip1(q0 - a1);
        p[at + step] = Clip1(q1 - a3);
    }

    // DoFilter6_C: 6 pixels in, 6 pixels out.
    private static void DoFilter6(Span<byte> p, int at, int step)
    {
        int p2 = p[at - 3 * step];
        int p1 = p[at - 2 * step];
        int p0 = p[at - step];
        int q0 = p[at];
        int q1 = p[at + step];
        int q2 = p[at + 2 * step];
        int a = SClip1(3 * (q0 - p0) + SClip1(p1 - q1));
        int a1 = (27 * a + 63) >> 7;
        int a2 = (18 * a + 63) >> 7;
        int a3 = (9 * a + 63) >> 7;
        p[at - 3 * step] = Clip1(p2 + a3);
        p[at - 2 * step] = Clip1(p1 + a2);
        p[at - step] = Clip1(p0 + a1);
        p[at] = Clip1(q0 - a1);
        p[at + step] = Clip1(q1 - a2);
        p[at + 2 * step] = Clip1(q2 - a3);
    }

    private static bool Hev(ReadOnlySpan<byte> p, int at, int step, int thresh)
    {
        int p1 = p[at - 2 * step];
        int p0 = p[at - step];
        int q0 = p[at];
        int q1 = p[at + step];
        return Math.Abs(p1 - p0) > thresh || Math.Abs(q1 - q0) > thresh;
    }

    private static bool NeedsFilter(ReadOnlySpan<byte> p, int at, int step, int t)
    {
        int p1 = p[at - 2 * step];
        int p0 = p[at - step];
        int q0 = p[at];
        int q1 = p[at + step];
        return 4 * Math.Abs(p0 - q0) + Math.Abs(p1 - q1) <= t;
    }

    private static bool NeedsFilter2(ReadOnlySpan<byte> p, int at, int step, int t, int it)
    {
        int p3 = p[at - 4 * step];
        int p2 = p[at - 3 * step];
        int p1 = p[at - 2 * step];
        int p0 = p[at - step];
        int q0 = p[at];
        int q1 = p[at + step];
        int q2 = p[at + 2 * step];
        int q3 = p[at + 3 * step];
        if (4 * Math.Abs(p0 - q0) + Math.Abs(p1 - q1) > t)
            return false;
        return Math.Abs(p3 - p2) <= it
            && Math.Abs(p2 - p1) <= it
            && Math.Abs(p1 - p0) <= it
            && Math.Abs(q3 - q2) <= it
            && Math.Abs(q2 - q1) <= it
            && Math.Abs(q1 - q0) <= it;
    }

    // Simple in-loop filter (section 15.2): the edge above (V) or left of (H) p, 16 pixels long; the i variants
    // filter the three inner edges.
    internal static void SimpleVFilter16(Span<byte> p, int at, int stride, int thresh)
    {
        if (Vectors)
            SimpleVFilter16V128(p, at, stride, thresh);
        else
            SimpleVFilter16Scalar(p, at, stride, thresh);
    }

    internal static void SimpleVFilter16Scalar(Span<byte> p, int at, int stride, int thresh)
    {
        int thresh2 = 2 * thresh + 1;
        for (int i = 0; i < 16; ++i)
            if (NeedsFilter(p, at + i, stride, thresh2))
                DoFilter2(p, at + i, stride);
    }

    internal static void SimpleHFilter16(Span<byte> p, int at, int stride, int thresh)
    {
        int thresh2 = 2 * thresh + 1;
        for (int i = 0; i < 16; ++i)
            if (NeedsFilter(p, at + i * stride, 1, thresh2))
                DoFilter2(p, at + i * stride, 1);
    }

    internal static void SimpleVFilter16i(Span<byte> p, int at, int stride, int thresh)
    {
        for (int k = 3; k > 0; --k)
        {
            at += 4 * stride;
            SimpleVFilter16(p, at, stride, thresh);
        }
    }

    internal static void SimpleHFilter16i(Span<byte> p, int at, int stride, int thresh)
    {
        for (int k = 3; k > 0; --k)
        {
            at += 4;
            SimpleHFilter16(p, at, stride, thresh);
        }
    }

    // Complex in-loop filter (section 15.3); a vertical edge (vstride 1) runs the 128-bit twin.
    internal static void FilterLoop26(
        Span<byte> p,
        int at,
        int hstride,
        int vstride,
        int size,
        int thresh,
        int ithresh,
        int hevThresh
    )
    {
        if (Vectors && vstride == 1)
            FilterLoop26V128(p, at, hstride, size, thresh, ithresh, hevThresh);
        else if (Vectors && hstride == 1)
            FilterRowsV128(p, default, at, vstride, size, thresh, ithresh, hevThresh, six: true);
        else
            FilterLoop26Scalar(p, at, hstride, vstride, size, thresh, ithresh, hevThresh);
    }

    internal static void FilterLoop26Scalar(
        Span<byte> p,
        int at,
        int hstride,
        int vstride,
        int size,
        int thresh,
        int ithresh,
        int hevThresh
    )
    {
        int thresh2 = 2 * thresh + 1;
        while (size-- > 0)
        {
            if (NeedsFilter2(p, at, hstride, thresh2, ithresh))
            {
                if (Hev(p, at, hstride, hevThresh))
                    DoFilter2(p, at, hstride);
                else
                    DoFilter6(p, at, hstride);
            }
            at += vstride;
        }
    }

    internal static void FilterLoop24(
        Span<byte> p,
        int at,
        int hstride,
        int vstride,
        int size,
        int thresh,
        int ithresh,
        int hevThresh
    )
    {
        if (Vectors && vstride == 1)
            FilterLoop24V128(p, at, hstride, size, thresh, ithresh, hevThresh);
        else if (Vectors && hstride == 1)
            FilterRowsV128(p, default, at, vstride, size, thresh, ithresh, hevThresh, six: false);
        else
            FilterLoop24Scalar(p, at, hstride, vstride, size, thresh, ithresh, hevThresh);
    }

    internal static void FilterLoop24Scalar(
        Span<byte> p,
        int at,
        int hstride,
        int vstride,
        int size,
        int thresh,
        int ithresh,
        int hevThresh
    )
    {
        int thresh2 = 2 * thresh + 1;
        while (size-- > 0)
        {
            if (NeedsFilter2(p, at, hstride, thresh2, ithresh))
            {
                if (Hev(p, at, hstride, hevThresh))
                    DoFilter2(p, at, hstride);
                else
                    DoFilter4(p, at, hstride);
            }
            at += vstride;
        }
    }

    internal static void VFilter16(Span<byte> p, int at, int stride, int thresh, int ithresh, int hevThresh) =>
        FilterLoop26(p, at, stride, 1, 16, thresh, ithresh, hevThresh);

    internal static void HFilter16(Span<byte> p, int at, int stride, int thresh, int ithresh, int hevThresh) =>
        FilterLoop26(p, at, 1, stride, 16, thresh, ithresh, hevThresh);

    internal static void VFilter16i(Span<byte> p, int at, int stride, int thresh, int ithresh, int hevThresh)
    {
        for (int k = 3; k > 0; --k)
        {
            at += 4 * stride;
            FilterLoop24(p, at, stride, 1, 16, thresh, ithresh, hevThresh);
        }
    }

    internal static void HFilter16i(Span<byte> p, int at, int stride, int thresh, int ithresh, int hevThresh)
    {
        for (int k = 3; k > 0; --k)
        {
            at += 4;
            FilterLoop24(p, at, 1, stride, 16, thresh, ithresh, hevThresh);
        }
    }

    // The 8-pixel chroma variants, over the same edge of U and V.
    internal static void VFilter8(Span<byte> u, Span<byte> v, int at, int stride, int thresh, int ithresh, int hevThresh)
    {
        if (Vectors)
        {
            FilterColumns(u, v, at, stride, 8, thresh, ithresh, hevThresh, six: true);
            return;
        }

        FilterLoop26Scalar(u, at, stride, 1, 8, thresh, ithresh, hevThresh);
        FilterLoop26Scalar(v, at, stride, 1, 8, thresh, ithresh, hevThresh);
    }

    internal static void HFilter8(Span<byte> u, Span<byte> v, int at, int stride, int thresh, int ithresh, int hevThresh)
    {
        if (Vectors)
        {
            FilterRowsV128(u, v, at, stride, 8, thresh, ithresh, hevThresh, six: true);
            return;
        }

        FilterLoop26Scalar(u, at, 1, stride, 8, thresh, ithresh, hevThresh);
        FilterLoop26Scalar(v, at, 1, stride, 8, thresh, ithresh, hevThresh);
    }

    internal static void VFilter8i(Span<byte> u, Span<byte> v, int at, int stride, int thresh, int ithresh, int hevThresh)
    {
        at += 4 * stride;
        if (Vectors)
        {
            FilterColumns(u, v, at, stride, 8, thresh, ithresh, hevThresh, six: false);
            return;
        }

        FilterLoop24Scalar(u, at, stride, 1, 8, thresh, ithresh, hevThresh);
        FilterLoop24Scalar(v, at, stride, 1, 8, thresh, ithresh, hevThresh);
    }

    internal static void HFilter8i(Span<byte> u, Span<byte> v, int at, int stride, int thresh, int ithresh, int hevThresh)
    {
        at += 4;
        if (Vectors)
        {
            FilterRowsV128(u, v, at, stride, 8, thresh, ithresh, hevThresh, six: false);
            return;
        }

        FilterLoop24Scalar(u, at, 1, stride, 8, thresh, ithresh, hevThresh);
        FilterLoop24Scalar(v, at, 1, stride, 8, thresh, ithresh, hevThresh);
    }
}
