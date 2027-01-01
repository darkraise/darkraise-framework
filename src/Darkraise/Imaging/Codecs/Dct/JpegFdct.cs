// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jfdctint.c and src/jcdctmgr.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Dct;

// jfdctint.c's jpeg_fdct_islow and jcdctmgr.c's compute_reciprocal and C quantize as the WITH_SIMD=0 build compiles
// them for 8-bit samples: DCTELEM and the divisor elements int, products in 64-bit unsigned. The transform computes in
// unchecked 32-bit int, which equals the C code's JLONG arithmetic for level-shifted 8-bit samples and wraps for any
// other input; its coefficients are the DCT scaled by 8. A divisor table is four 64-entry rows (reciprocal,
// correction, scale, shift) for the divisors q << 3 truncated to 16 bits, as start_pass_fdctmgr passes them.
internal static partial class JpegFdct
{
    private const int ConstBits = 13;
    private const int Pass1Bits = 2;

    private const int Fix0_298631336 = 2446;
    private const int Fix0_390180644 = 3196;
    private const int Fix0_541196100 = 4433;
    private const int Fix0_765366865 = 6270;
    private const int Fix0_899976223 = 7373;
    private const int Fix1_175875602 = 9633;
    private const int Fix1_501321110 = 12299;
    private const int Fix1_847759065 = 15137;
    private const int Fix1_961570560 = 16069;
    private const int Fix2_053119869 = 16819;
    private const int Fix2_562915447 = 20995;
    private const int Fix3_072711026 = 25172;

    private static readonly SimdWidth Width = SimdSupport.Detected;

    /// <summary>The quantized coefficients of a block of 8-bit samples: level shift, transform and quantization.</summary>
    public static void Transform(ReadOnlySpan<byte> samples, int stride, ReadOnlySpan<int> divisors, Span<short> output)
    {
        switch (Width)
        {
            case SimdWidth.V256:
                TransformV256(samples, stride, divisors, output);
                break;
            case SimdWidth.V128:
                TransformV128(samples, stride, divisors, output);
                break;
            default:
                TransformScalar(samples, stride, divisors, output);
                break;
        }
    }

    public static void TransformScalar(ReadOnlySpan<byte> samples, int stride, ReadOnlySpan<int> divisors, Span<short> output)
    {
        Span<int> block = stackalloc int[64];
        for (int y = 0; y < 8; y++)
        {
            ReadOnlySpan<byte> line = samples.Slice(y * stride, 8);
            for (int x = 0; x < 8; x++)
                block[(y * 8) + x] = line[x] - 128;
        }
        Islow8x8Scalar(block);
        QuantizeScalar(block, divisors, output);
    }

    public static void Islow8x8(Span<int> block)
    {
        switch (Width)
        {
            case SimdWidth.V256:
                Islow8x8V256(block);
                break;
            case SimdWidth.V128:
                Islow8x8V128(block);
                break;
            default:
                Islow8x8Scalar(block);
                break;
        }
    }

    public static void Islow8x8Scalar(Span<int> block)
    {
        CheckBlock(block.Length);
        for (int row = 0; row < 8; row++)
            Pass(block, row * 8, 1, rows: true);
        for (int column = 0; column < 8; column++)
            Pass(block, column, 8, rows: false);
    }

    public static void ComputeDivisors(ReadOnlySpan<ushort> quantTable, Span<int> divisors)
    {
        if (quantTable.Length < 64)
            throw new ArgumentException("A quantization table holds 64 values.", nameof(quantTable));
        if (divisors.Length < 256)
            throw new ArgumentException("A divisor table holds 4 rows of 64 values.", nameof(divisors));
        for (int i = 0; i < 64; i++)
            ComputeReciprocal((ushort)(quantTable[i] << 3), divisors, i);
    }

    public static void Quantize(ReadOnlySpan<int> block, ReadOnlySpan<int> divisors, Span<short> output)
    {
        switch (Width)
        {
            case SimdWidth.V256:
                QuantizeV256(block, divisors, output);
                break;
            case SimdWidth.V128:
                QuantizeV128(block, divisors, output);
                break;
            default:
                QuantizeScalar(block, divisors, output);
                break;
        }
    }

    public static void QuantizeScalar(ReadOnlySpan<int> block, ReadOnlySpan<int> divisors, Span<short> output)
    {
        CheckQuantize(block.Length, divisors.Length, output.Length);
        for (int i = 0; i < 64; i++)
        {
            int temp = block[i];
            bool negative = temp < 0;
            if (negative)
                temp = -temp;
            ulong product = (ulong)((uint)temp + (uint)divisors[64 + i]) * (uint)divisors[i];
            temp = (int)(product >> (divisors[192 + i] + 32));
            output[i] = (short)(negative ? -temp : temp);
        }
    }

    // One islow pass over the eight values at start, start + step, ...: a row of pass 1 or a column of pass 2.
    private static void Pass(Span<int> block, int start, int step, bool rows)
    {
        int d0 = block[start],
            d1 = block[start + step],
            d2 = block[start + (2 * step)],
            d3 = block[start + (3 * step)],
            d4 = block[start + (4 * step)],
            d5 = block[start + (5 * step)],
            d6 = block[start + (6 * step)],
            d7 = block[start + (7 * step)];
        int tmp0 = d0 + d7,
            tmp7 = d0 - d7,
            tmp1 = d1 + d6,
            tmp6 = d1 - d6,
            tmp2 = d2 + d5,
            tmp5 = d2 - d5,
            tmp3 = d3 + d4,
            tmp4 = d3 - d4;

        int tmp10 = tmp0 + tmp3,
            tmp13 = tmp0 - tmp3,
            tmp11 = tmp1 + tmp2,
            tmp12 = tmp1 - tmp2;
        int shift = rows ? ConstBits - Pass1Bits : ConstBits + Pass1Bits;
        if (rows)
        {
            block[start] = (tmp10 + tmp11) << Pass1Bits;
            block[start + (4 * step)] = (tmp10 - tmp11) << Pass1Bits;
        }
        else
        {
            block[start] = Descale(tmp10 + tmp11, Pass1Bits);
            block[start + (4 * step)] = Descale(tmp10 - tmp11, Pass1Bits);
        }
        int z1 = (tmp12 + tmp13) * Fix0_541196100;
        block[start + (2 * step)] = Descale(z1 + (tmp13 * Fix0_765366865), shift);
        block[start + (6 * step)] = Descale(z1 + (tmp12 * -Fix1_847759065), shift);

        z1 = tmp4 + tmp7;
        int z2 = tmp5 + tmp6;
        int z3 = tmp4 + tmp6;
        int z4 = tmp5 + tmp7;
        int z5 = (z3 + z4) * Fix1_175875602;
        tmp4 *= Fix0_298631336;
        tmp5 *= Fix2_053119869;
        tmp6 *= Fix3_072711026;
        tmp7 *= Fix1_501321110;
        z1 *= -Fix0_899976223;
        z2 *= -Fix2_562915447;
        z3 = (z3 * -Fix1_961570560) + z5;
        z4 = (z4 * -Fix0_390180644) + z5;

        block[start + (7 * step)] = Descale(tmp4 + z1 + z3, shift);
        block[start + (5 * step)] = Descale(tmp5 + z2 + z4, shift);
        block[start + (3 * step)] = Descale(tmp6 + z2 + z3, shift);
        block[start + step] = Descale(tmp7 + z1 + z4, shift);
    }

    // compute_reciprocal with a 32-bit DCTELEM: divisor 0 or 1 makes quantize the identity.
    private static void ComputeReciprocal(ushort divisor, Span<int> divisors, int i)
    {
        if (divisor <= 1)
        {
            divisors[i] = 1;
            divisors[64 + i] = 0;
            divisors[128 + i] = 1;
            divisors[192 + i] = -32;
            return;
        }

        int r = 32 + BitOperations.Log2(divisor);
        ulong fq = (1UL << r) / divisor;
        ulong fr = (1UL << r) % divisor;
        uint c = divisor / 2u;
        if (fr == 0)
        {
            fq >>= 1;
            r--;
        }
        else if (fr <= divisor / 2u)
            c++;
        else
            fq++;

        divisors[i] = (int)(uint)fq;
        divisors[64 + i] = (int)c;
        divisors[128 + i] = 1;
        divisors[192 + i] = r - 32;
    }

    private static int Descale(int x, int n) => (x + (1 << (n - 1))) >> n;

    private static void CheckBlock(int block)
    {
        if (block < 64)
            throw new ArgumentException("A block holds 64 values.", nameof(block));
    }

    private static void CheckQuantize(int block, int divisors, int output)
    {
        CheckBlock(block);
        if (divisors < 256)
            throw new ArgumentException("A divisor table holds 4 rows of 64 values.", nameof(divisors));
        if (output < 64)
            throw new ArgumentException("The output holds 64 coefficients.", nameof(output));
    }
}
