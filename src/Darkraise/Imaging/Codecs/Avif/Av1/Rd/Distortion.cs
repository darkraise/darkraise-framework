// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 aom_dsp/avg.c, aom_dsp/fwd_txfm.c, aom_dsp/sad.c, aom_dsp/sse.c, aom_dsp/variance.c, av1/encoder/rdopt.c, av1/encoder/hybrid_fwd_txfm.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Transform;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Rd;

// The distortion measures the intra searches read: the sum of squared differences, the block variance, the
// Walsh-Hadamard transforms of av1_quick_txfm with their SATD, and the transform-domain block error. A depth of 8 takes
// libaom's lowbd forms (8-bit input is coded through 8-bit buffers), 10 and 12 its highbd forms.
internal static class Distortion
{
    // aom_sse and aom_highbd_sse.
    internal static long Sse(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int width, int height)
    {
        long sse = 0;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> rowA = a.Slice(y * aStride, width);
            ReadOnlySpan<ushort> rowB = b.Slice(y * bStride, width);
            for (int x = 0; x < width; x++)
            {
                int diff = rowA[x] - rowB[x];
                sse += diff * diff;
            }
        }

        return sse;
    }

    // aom_variance<W>x<H> at 8 bits, aom_highbd_<depth>_variance<W>x<H> above: the variance, with the sum of squared
    // differences in sse (both rounded down to 8-bit scale above 8 bits).
    internal static uint Variance(
        ReadOnlySpan<ushort> a,
        int aStride,
        ReadOnlySpan<ushort> b,
        int bStride,
        int width,
        int height,
        int bitDepth,
        out uint sse
    )
    {
        long sum = 0;
        ulong squares = 0;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> rowA = a.Slice(y * aStride, width);
            ReadOnlySpan<ushort> rowB = b.Slice(y * bStride, width);
            int rowSum = 0;
            for (int x = 0; x < width; x++)
            {
                int diff = rowA[x] - rowB[x];
                rowSum += diff;
                squares += (uint)(diff * diff);
            }

            sum += rowSum;
        }

        int area = width * height;
        if (bitDepth == 8)
        {
            sse = (uint)squares;
            return sse - (uint)((long)(int)sum * (int)sum / area);
        }

        int sseShift = 2 * (bitDepth - 8);
        int sumShift = bitDepth - 8;
        sse = (uint)((squares + (1UL << sseShift >> 1)) >> sseShift);
        int roundedSum = (int)((sum + (1L << sumShift >> 1)) >> sumShift);
        long variance = sse - (long)roundedSum * roundedSum / area;
        return variance >= 0 ? (uint)variance : 0;
    }

    // av1_quick_txfm with use_hadamard: wht_fwd_txfm at 8 bits, highbd_wht_fwd_txfm above (whose 4x4 is the lowbd
    // one), for TX_4X4, TX_8X8, TX_16X16 and TX_32X32.
    internal static void Hadamard(TxSize txSize, ReadOnlySpan<short> diff, int stride, Span<int> coeff, int bitDepth)
    {
        bool highbd = bitDepth > 8;
        switch (txSize)
        {
            case TxSize.Tx4x4:
                Hadamard4x4(diff, stride, coeff);
                break;
            case TxSize.Tx8x8:
                if (highbd)
                    HighbdHadamard8x8(diff, stride, coeff);
                else
                    Hadamard8x8(diff, stride, coeff);
                break;
            case TxSize.Tx16x16:
                Hadamard16x16(diff, stride, coeff, highbd);
                break;
            case TxSize.Tx32x32:
                Hadamard32x32(diff, stride, coeff, highbd);
                break;
            default:
                throw new ArgumentException($"The Hadamard transform is square of 4 to 32, not {txSize}.", nameof(txSize));
        }
    }

    // aom_hadamard_lp_8x8 and aom_hadamard_lp_16x16: the 16-bit forms the non-RD search takes at 8 bits.
    internal static void HadamardLp(TxSize txSize, ReadOnlySpan<short> diff, int stride, Span<short> coeff)
    {
        Span<int> wide = stackalloc int[256];
        if (txSize == TxSize.Tx8x8)
        {
            Hadamard8x8(diff, stride, wide);
            for (int i = 0; i < 64; i++)
                coeff[i] = (short)wide[i];
            return;
        }

        if (txSize != TxSize.Tx16x16)
            throw new ArgumentException($"The low-precision Hadamard transform is 8x8 or 16x16, not {txSize}.", nameof(txSize));
        for (int idx = 0; idx < 4; idx++)
        {
            Hadamard8x8(diff[((idx >> 1) * 8 * stride + (idx & 1) * 8)..], stride, wide.Slice(idx * 64, 64));
            for (int i = 0; i < 64; i++)
                coeff[idx * 64 + i] = (short)wide[idx * 64 + i];
        }

        for (int idx = 0; idx < 64; idx++)
        {
            short a0 = coeff[idx];
            short a1 = coeff[idx + 64];
            short a2 = coeff[idx + 128];
            short a3 = coeff[idx + 192];
            short b0 = (short)((a0 + a1) >> 1);
            short b1 = (short)((a0 - a1) >> 1);
            short b2 = (short)((a2 + a3) >> 1);
            short b3 = (short)((a2 - a3) >> 1);
            coeff[idx] = (short)(b0 + b2);
            coeff[idx + 64] = (short)(b1 + b3);
            coeff[idx + 128] = (short)(b0 - b2);
            coeff[idx + 192] = (short)(b1 - b3);
        }
    }

    // aom_sad<w>x<h> and aom_highbd_sad<w>x<h>.
    internal static uint Sad(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int width, int height)
    {
        uint sad = 0;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                sad += (uint)Math.Abs(a[y * aStride + x] - b[y * bStride + x]);
        }

        return sad;
    }

    // aom_fdct4x4_lp (lowPrecision, 16-bit intermediates and output) and aom_fdct4x4 (tran_low_t), whose output is
    // row by row.
    internal static void Fdct4x4(ReadOnlySpan<short> input, int stride, Span<int> output, bool lowPrecision)
    {
        const int Cospi8 = 15137;
        const int Cospi16 = 11585;
        const int Cospi24 = 6270;
        Span<int> intermediate = stackalloc int[16];
        Span<long> inHigh = stackalloc long[4];
        Span<long> step = stackalloc long[4];
        Span<int> temp = stackalloc int[4];
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < 4; i++)
            {
                if (pass == 0)
                {
                    for (int k = 0; k < 4; k++)
                        inHigh[k] = input[k * stride + i] * 16;
                    if (i == 0 && inHigh[0] != 0)
                        inHigh[0]++;
                }
                else
                {
                    for (int k = 0; k < 4; k++)
                        inHigh[k] = intermediate[k * 4 + i];
                }

                step[0] = inHigh[0] + inHigh[3];
                step[1] = inHigh[1] + inHigh[2];
                step[2] = inHigh[1] - inHigh[2];
                step[3] = inHigh[0] - inHigh[3];
                temp[0] = Narrow(FdctRoundShift((step[0] + step[1]) * Cospi16), lowPrecision);
                temp[2] = Narrow(FdctRoundShift((step[0] - step[1]) * Cospi16), lowPrecision);
                temp[1] = Narrow(FdctRoundShift(step[2] * Cospi24 + step[3] * Cospi8), lowPrecision);
                temp[3] = Narrow(FdctRoundShift(-step[2] * Cospi8 + step[3] * Cospi24), lowPrecision);
                for (int k = 0; k < 4; k++)
                {
                    if (pass == 0)
                        intermediate[i * 4 + k] = temp[k];
                    else
                        output[k * 4 + i] = temp[k];
                }
            }
        }

        for (int i = 0; i < 16; i++)
            output[i] = Narrow((output[i] + 1) >> 2, lowPrecision);
    }

    // av1_block_error_lp.
    internal static long BlockErrorLp(ReadOnlySpan<short> coeff, ReadOnlySpan<short> dqcoeff)
    {
        long error = 0;
        for (int i = 0; i < coeff.Length; i++)
        {
            int diff = coeff[i] - dqcoeff[i];
            error += diff * diff;
        }

        return error;
    }

    // aom_satd.
    internal static int Satd(ReadOnlySpan<int> coeff)
    {
        int satd = 0;
        foreach (int c in coeff)
            satd += Math.Abs(c);
        return satd;
    }

    // aom_satd_lp.
    internal static int Satd(ReadOnlySpan<short> coeff)
    {
        int satd = 0;
        foreach (short c in coeff)
            satd += Math.Abs((int)c);
        return satd;
    }

    // av1_block_error at 8 bits, av1_highbd_block_error above: the squared error between the transform coefficients
    // and their dequantised values, and in ssz the coefficients' energy, both rounded to 8-bit scale.
    internal static long BlockError(ReadOnlySpan<int> coeff, ReadOnlySpan<int> dqcoeff, int bitDepth, out long ssz)
    {
        long error = 0;
        long squares = 0;
        if (bitDepth == 8)
        {
            for (int i = 0; i < coeff.Length; i++)
            {
                int diff = coeff[i] - dqcoeff[i];
                error += unchecked(diff * diff);
                squares += unchecked(coeff[i] * coeff[i]);
            }

            ssz = squares;
            return error;
        }

        for (int i = 0; i < coeff.Length; i++)
        {
            long diff = coeff[i] - dqcoeff[i];
            error += diff * diff;
            squares += (long)coeff[i] * coeff[i];
        }

        int shift = 2 * (bitDepth - 8);
        long rounding = (1L << shift) >> 1;
        ssz = (squares + rounding) >> shift;
        return (error + rounding) >> shift;
    }

    private static void Hadamard4x4(ReadOnlySpan<short> diff, int stride, Span<int> coeff)
    {
        Span<short> buffer = stackalloc short[16];
        Span<short> buffer2 = stackalloc short[16];
        for (int idx = 0; idx < 4; idx++)
            Column4(diff[idx..], stride, buffer.Slice(idx * 4, 4));
        for (int idx = 0; idx < 4; idx++)
            Column4(buffer[idx..], 4, buffer2.Slice(idx * 4, 4));
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4; j++)
                coeff[i * 4 + j] = buffer2[j * 4 + i];
        }
    }

    private static void Column4(ReadOnlySpan<short> s, int stride, Span<short> coeff)
    {
        short b0 = (short)((s[0] + s[stride]) >> 1);
        short b1 = (short)((s[0] - s[stride]) >> 1);
        short b2 = (short)((s[2 * stride] + s[3 * stride]) >> 1);
        short b3 = (short)((s[2 * stride] - s[3 * stride]) >> 1);
        coeff[0] = (short)(b0 + b2);
        coeff[1] = (short)(b1 + b3);
        coeff[2] = (short)(b0 - b2);
        coeff[3] = (short)(b1 - b3);
    }

    // aom_hadamard_8x8: both passes in 16 bits, transposed on output.
    private static void Hadamard8x8(ReadOnlySpan<short> diff, int stride, Span<int> coeff)
    {
        Span<short> buffer = stackalloc short[64];
        Span<short> buffer2 = stackalloc short[64];
        for (int idx = 0; idx < 8; idx++)
            Column8(diff[idx..], stride, buffer.Slice(idx * 8, 8));
        for (int idx = 0; idx < 8; idx++)
            Column8(buffer[idx..], 8, buffer2.Slice(idx * 8, 8));
        for (int i = 0; i < 8; i++)
        {
            for (int j = 0; j < 8; j++)
                coeff[i * 8 + j] = buffer2[j * 8 + i];
        }
    }

    // aom_highbd_hadamard_8x8: the second pass in 32 bits, not transposed.
    private static void HighbdHadamard8x8(ReadOnlySpan<short> diff, int stride, Span<int> coeff)
    {
        Span<short> buffer = stackalloc short[64];
        for (int idx = 0; idx < 8; idx++)
            Column8(diff[idx..], stride, buffer.Slice(idx * 8, 8));
        Span<int> column = stackalloc int[8];
        for (int idx = 0; idx < 8; idx++)
        {
            ReadOnlySpan<short> s = buffer[idx..];
            int b0 = s[0] + s[8];
            int b1 = s[0] - s[8];
            int b2 = s[16] + s[24];
            int b3 = s[16] - s[24];
            int b4 = s[32] + s[40];
            int b5 = s[32] - s[40];
            int b6 = s[48] + s[56];
            int b7 = s[48] - s[56];
            Butterfly(b0, b1, b2, b3, b4, b5, b6, b7, coeff.Slice(idx * 8, 8));
        }
    }

    private static void Column8(ReadOnlySpan<short> s, int stride, Span<short> coeff)
    {
        short b0 = (short)(s[0] + s[stride]);
        short b1 = (short)(s[0] - s[stride]);
        short b2 = (short)(s[2 * stride] + s[3 * stride]);
        short b3 = (short)(s[2 * stride] - s[3 * stride]);
        short b4 = (short)(s[4 * stride] + s[5 * stride]);
        short b5 = (short)(s[4 * stride] - s[5 * stride]);
        short b6 = (short)(s[6 * stride] + s[7 * stride]);
        short b7 = (short)(s[6 * stride] - s[7 * stride]);
        short c0 = (short)(b0 + b2);
        short c1 = (short)(b1 + b3);
        short c2 = (short)(b0 - b2);
        short c3 = (short)(b1 - b3);
        short c4 = (short)(b4 + b6);
        short c5 = (short)(b5 + b7);
        short c6 = (short)(b4 - b6);
        short c7 = (short)(b5 - b7);
        coeff[0] = (short)(c0 + c4);
        coeff[7] = (short)(c1 + c5);
        coeff[3] = (short)(c2 + c6);
        coeff[4] = (short)(c3 + c7);
        coeff[2] = (short)(c0 - c4);
        coeff[6] = (short)(c1 - c5);
        coeff[1] = (short)(c2 - c6);
        coeff[5] = (short)(c3 - c7);
    }

    private static void Butterfly(int b0, int b1, int b2, int b3, int b4, int b5, int b6, int b7, Span<int> coeff)
    {
        int c0 = b0 + b2;
        int c1 = b1 + b3;
        int c2 = b0 - b2;
        int c3 = b1 - b3;
        int c4 = b4 + b6;
        int c5 = b5 + b7;
        int c6 = b4 - b6;
        int c7 = b5 - b7;
        coeff[0] = c0 + c4;
        coeff[7] = c1 + c5;
        coeff[3] = c2 + c6;
        coeff[4] = c3 + c7;
        coeff[2] = c0 - c4;
        coeff[6] = c1 - c5;
        coeff[1] = c2 - c6;
        coeff[5] = c3 - c7;
    }

    // aom_hadamard_16x16 (whose output swaps columns 4-7 and 8-11 of each row of 16) and aom_highbd_hadamard_16x16.
    private static void Hadamard16x16(ReadOnlySpan<short> diff, int stride, Span<int> coeff, bool highbd)
    {
        for (int idx = 0; idx < 4; idx++)
        {
            ReadOnlySpan<short> src = diff[((idx >> 1) * 8 * stride + (idx & 1) * 8)..];
            if (highbd)
                HighbdHadamard8x8(src, stride, coeff.Slice(idx * 64, 64));
            else
                Hadamard8x8(src, stride, coeff.Slice(idx * 64, 64));
        }

        Combine(coeff, 64, 1);
        if (highbd)
            return;
        for (int i = 0; i < 16; i++)
        {
            for (int j = 0; j < 4; j++)
                (coeff[i * 16 + 4 + j], coeff[i * 16 + 8 + j]) = (coeff[i * 16 + 8 + j], coeff[i * 16 + 4 + j]);
        }
    }

    private static void Hadamard32x32(ReadOnlySpan<short> diff, int stride, Span<int> coeff, bool highbd)
    {
        for (int idx = 0; idx < 4; idx++)
            Hadamard16x16(diff[((idx >> 1) * 16 * stride + (idx & 1) * 16)..], stride, coeff.Slice(idx * 256, 256), highbd);
        Combine(coeff, 256, 2);
    }

    private static void Combine(Span<int> coeff, int quarter, int shift)
    {
        for (int idx = 0; idx < quarter; idx++)
        {
            int a0 = coeff[idx];
            int a1 = coeff[idx + quarter];
            int a2 = coeff[idx + 2 * quarter];
            int a3 = coeff[idx + 3 * quarter];
            int b0 = (a0 + a1) >> shift;
            int b1 = (a0 - a1) >> shift;
            int b2 = (a2 + a3) >> shift;
            int b3 = (a2 - a3) >> shift;
            coeff[idx] = b0 + b2;
            coeff[idx + quarter] = b1 + b3;
            coeff[idx + 2 * quarter] = b0 - b2;
            coeff[idx + 3 * quarter] = b1 - b3;
        }
    }

    // fdct_round_shift: DCT_CONST_BITS 14.
    private static long FdctRoundShift(long value) => (value + (1 << 13)) >> 14;

    private static int Narrow(long value, bool toInt16) => toInt16 ? (short)value : (int)value;
}
