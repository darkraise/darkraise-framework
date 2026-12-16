// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/restoration.c, av1/common/convolve.c, av1/common/convolve.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Filters;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Simd;

// Loop restoration's stripe filters: the Wiener filter (av1_highbd_wiener_convolve_add_src_c) and the self-guided
// filter (av1_apply_selfguided_restoration_c). Each takes a stripe's input with 3 samples of context on every side
// (row stride inputStride, the stripe's first sample at 3 * inputStride + 3) and writes width by height samples at
// output[outputOffset] with outputStride.
internal static class RestorationSimd
{
    private const int Border = LoopRestoration.Border;

    // FILTER_BITS, WIENER_ROUND0_BITS.
    private const int FilterBits = 7;
    private const int Round0Bits = 3;

    // SGRPROJ_RST_BITS, SGRPROJ_PRJ_BITS, SGRPROJ_SGR_BITS, SGRPROJ_MTABLE_BITS and SGRPROJ_RECIP_BITS.
    private const int RstBits = 4;
    private const int PrjBits = 7;
    private const int SgrBits = 8;
    private const int MtableBits = 20;
    private const int RecipBits = 12;

    // av1_sgr_params: the radii r[0], r[1] and their s values, by parameter set; a radius of 0 skips that filter.
    private static ReadOnlySpan<short> SgrParams =>
        [
            2,
            1,
            140,
            3236,
            2,
            1,
            112,
            2158,
            2,
            1,
            93,
            1618,
            2,
            1,
            80,
            1438,
            2,
            1,
            70,
            1295,
            2,
            1,
            58,
            1177,
            2,
            1,
            47,
            1079,
            2,
            1,
            37,
            996,
            2,
            1,
            30,
            925,
            2,
            1,
            25,
            863,
            0,
            1,
            -1,
            2589,
            0,
            1,
            -1,
            1618,
            0,
            1,
            -1,
            1177,
            0,
            1,
            -1,
            925,
            2,
            0,
            56,
            -1,
            2,
            0,
            22,
            -1,
        ];

    // av1_x_by_xplus1: 256 * x / (x + 1), with 0 mapped to 1.
    private static ReadOnlySpan<short> XByXPlus1 =>
        [
            1,
            128,
            171,
            192,
            205,
            213,
            219,
            224,
            228,
            230,
            233,
            235,
            236,
            238,
            239,
            240,
            241,
            242,
            243,
            243,
            244,
            244,
            245,
            245,
            246,
            246,
            247,
            247,
            247,
            247,
            248,
            248,
            248,
            248,
            249,
            249,
            249,
            249,
            249,
            250,
            250,
            250,
            250,
            250,
            250,
            250,
            251,
            251,
            251,
            251,
            251,
            251,
            251,
            251,
            251,
            251,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            252,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            253,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            254,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            255,
            256,
        ];

    // av1_one_by_x: round(4096 / x) for x of 1 to 25.
    private static ReadOnlySpan<short> OneByX =>
        [
            4096,
            2048,
            1365,
            1024,
            819,
            683,
            585,
            512,
            455,
            410,
            372,
            341,
            315,
            293,
            273,
            256,
            241,
            228,
            216,
            205,
            195,
            186,
            178,
            171,
            164,
        ];

    // get_conv_params_wiener: the two rounding shifts, moved by 2 at 12 bits so the intermediate fits 16 bits.
    internal static (int Round0, int Round1) WienerRounding(int bitDepth)
    {
        int round0 = Round0Bits;
        int round1 = 2 * FilterBits - round0;
        int range = bitDepth + FilterBits - round0 + 2;
        if (range > 16)
        {
            round0 += range - 16;
            round1 -= range - 16;
        }

        return (round0, round1);
    }

    // The Wiener filter: horizontally over the stripe and its 3 context rows above and below into temp (width by
    // height + 6, clamped to the intermediate range), then vertically into the output; each pass adds the centre
    // sample at 128, the taps' implicit centre step.
    internal static void Wiener(
        ReadOnlySpan<ushort> input,
        int inputStride,
        int width,
        int height,
        ReadOnlySpan<short> horizontal,
        ReadOnlySpan<short> vertical,
        Span<ushort> temp,
        Span<ushort> output,
        int outputOffset,
        int outputStride,
        int bitDepth
    )
    {
        (int round0, int round1) = WienerRounding(bitDepth);
        WienerHorizontalScalar(input, inputStride, width, height + 2 * Border, horizontal, temp, round0, bitDepth);
        WienerVerticalScalar(temp, width, height, vertical, output, outputOffset, outputStride, round1, bitDepth);
    }

    internal static void WienerHorizontalScalar(
        ReadOnlySpan<ushort> input,
        int inputStride,
        int width,
        int rows,
        ReadOnlySpan<short> filter,
        Span<ushort> temp,
        int round0,
        int bitDepth
    )
    {
        int limit = (1 << (bitDepth + 1 + FilterBits - round0)) - 1;
        int offset = 1 << (bitDepth + FilterBits - 1);
        for (int y = 0; y < rows; y++)
        {
            ReadOnlySpan<ushort> line = input.Slice(y * inputStride, width + 2 * Border);
            Span<ushort> target = temp.Slice(y * width, width);
            for (int x = 0; x < width; x++)
            {
                int sum = (line[x + Border] << FilterBits) + offset;
                for (int k = 0; k < 2 * Border + 1; k++)
                    sum += line[x + k] * filter[k];
                target[x] = (ushort)Math.Clamp(RoundShift(sum, round0), 0, limit);
            }
        }
    }

    internal static void WienerVerticalScalar(
        ReadOnlySpan<ushort> temp,
        int width,
        int height,
        ReadOnlySpan<short> filter,
        Span<ushort> output,
        int outputOffset,
        int outputStride,
        int round1,
        int bitDepth
    )
    {
        int max = (1 << bitDepth) - 1;
        int offset = 1 << (bitDepth + round1 - 1);
        for (int y = 0; y < height; y++)
        {
            Span<ushort> target = output.Slice(outputOffset + y * outputStride, width);
            for (int x = 0; x < width; x++)
            {
                int sum = (temp[(y + Border) * width + x] << FilterBits) - offset;
                for (int k = 0; k < 2 * Border + 1; k++)
                    sum += temp[(y + k) * width + x] * filter[k];
                target[x] = (ushort)Math.Clamp(RoundShift(sum, round1), 0, max);
            }
        }
    }

    // The self-guided filter of parameter set set with projection (xqd0, xqd1): the radius-2 filter on alternate
    // rows (selfguided_restoration_fast_internal) and the radius-1 filter (selfguided_restoration_internal), each
    // where its radius is not 0, projected onto the input (av1_decode_xq and the final blend).
    internal static void SelfGuided(
        ReadOnlySpan<ushort> input,
        int inputStride,
        int width,
        int height,
        int set,
        int xqd0,
        int xqd1,
        LoopRestoration.Scratch scratch,
        Span<ushort> output,
        int outputOffset,
        int outputStride,
        int bitDepth
    )
    {
        ReadOnlySpan<short> parameters = SgrParams.Slice(set * 4, 4);
        int r0 = parameters[0];
        int r1 = parameters[1];
        int area = width * height;
        int abArea = (width + 2) * (height + 2);
        Span<int> ints = scratch.Ints(2 * area + 2 * abArea);
        Span<int> flt0 = ints[..area];
        Span<int> flt1 = ints.Slice(area, area);
        Span<int> a = ints.Slice(2 * area, abArea);
        Span<int> b = ints.Slice(2 * area + abArea, abArea);
        if (r0 > 0)
            GuidedScalar(input, inputStride, width, height, r0, parameters[2], fast: true, a, b, flt0, bitDepth);
        if (r1 > 0)
            GuidedScalar(input, inputStride, width, height, r1, parameters[3], fast: false, a, b, flt1, bitDepth);

        int xq0;
        int xq1;
        if (r0 == 0)
        {
            xq0 = 0;
            xq1 = (1 << PrjBits) - xqd1;
        }
        else if (r1 == 0)
        {
            xq0 = xqd0;
            xq1 = 0;
        }
        else
        {
            xq0 = xqd0;
            xq1 = (1 << PrjBits) - xq0 - xqd1;
        }

        ProjectScalar(
            input,
            inputStride,
            width,
            height,
            flt0,
            flt1,
            r0 > 0 ? xq0 : 0,
            r1 > 0 ? xq1 : 0,
            output,
            outputOffset,
            outputStride,
            bitDepth
        );
    }

    // calculate_intermediate_result and the filter of one radius: A and B over the stripe and a 1-sample border (every
    // other row from -1 when fast), then each sample's weighted A and B around it applied to the sample.
    internal static void GuidedScalar(
        ReadOnlySpan<ushort> input,
        int inputStride,
        int width,
        int height,
        int r,
        int s,
        bool fast,
        Span<int> a,
        Span<int> b,
        Span<int> filtered,
        int bitDepth
    )
    {
        int abStride = width + 2;
        int step = fast ? 2 : 1;
        for (int i = -1; i < height + 1; i += step)
        {
            for (int j = -1; j < width + 1; j++)
            {
                int sum = 0;
                int squares = 0;
                for (int dy = -r; dy <= r; dy++)
                {
                    ReadOnlySpan<ushort> line = input.Slice((i + dy + Border) * inputStride + j + Border - r, 2 * r + 1);
                    foreach (ushort value in line)
                    {
                        sum += value;
                        squares += value * value;
                    }
                }

                (a[(i + 1) * abStride + j + 1], b[(i + 1) * abStride + j + 1]) = Coefficients(sum, squares, r, s, bitDepth);
            }
        }

        for (int i = 0; i < height; i++)
        {
            for (int j = 0; j < width; j++)
            {
                int k = (i + 1) * abStride + j + 1;
                int value = input[(i + Border) * inputStride + j + Border];
                int weightA;
                int weightB;
                int shift;
                if (!fast)
                {
                    weightA = Cross(a, k, abStride) * 4 + Diagonals(a, k, abStride) * 3;
                    weightB = Cross(b, k, abStride) * 4 + Diagonals(b, k, abStride) * 3;
                    shift = SgrBits + 5 - RstBits;
                }
                else if ((i & 1) == 0)
                {
                    weightA = (a[k - abStride] + a[k + abStride]) * 6 + Diagonals(a, k, abStride) * 5;
                    weightB = (b[k - abStride] + b[k + abStride]) * 6 + Diagonals(b, k, abStride) * 5;
                    shift = SgrBits + 5 - RstBits;
                }
                else
                {
                    weightA = a[k] * 6 + (a[k - 1] + a[k + 1]) * 5;
                    weightB = b[k] * 6 + (b[k - 1] + b[k + 1]) * 5;
                    shift = SgrBits + 4 - RstBits;
                }

                filtered[i * width + j] = RoundShift(weightA * value + weightB, shift);
            }
        }
    }

    private static int Cross(Span<int> v, int k, int stride) => v[k] + v[k - 1] + v[k + 1] + v[k - stride] + v[k + stride];

    private static int Diagonals(Span<int> v, int k, int stride) =>
        v[k - 1 - stride] + v[k - 1 + stride] + v[k + 1 - stride] + v[k + 1 + stride];

    // One position's A (the blend factor, 1 to 256) and B from the box sum and the box sum of squares of radius r, in
    // libaom's unsigned 32-bit arithmetic.
    internal static (int A, int B) Coefficients(int sum, int squares, int r, int s, int bitDepth)
    {
        uint n = (uint)((2 * r + 1) * (2 * r + 1));
        uint a = (uint)RoundShift(squares, 2 * (bitDepth - 8));
        uint b = (uint)RoundShift(sum, bitDepth - 8);
        uint p = a * n < b * b ? 0 : a * n - b * b;
        uint z = unchecked(p * (uint)s + (1u << (MtableBits - 1))) >> MtableBits;
        int weight = XByXPlus1[(int)Math.Min(z, 255u)];
        uint product = unchecked((uint)((1 << SgrBits) - weight) * (uint)sum * (uint)OneByX[(int)n - 1]);
        return (weight, (int)(unchecked(product + (1u << (RecipBits - 1))) >> RecipBits));
    }

    // The blend of av1_apply_selfguided_restoration_c: the input plus each filter's difference from it, weighted by
    // xq0 and xq1 (0 for a skipped filter), truncated to 16 bits and clipped to the depth.
    internal static void ProjectScalar(
        ReadOnlySpan<ushort> input,
        int inputStride,
        int width,
        int height,
        ReadOnlySpan<int> flt0,
        ReadOnlySpan<int> flt1,
        int xq0,
        int xq1,
        Span<ushort> output,
        int outputOffset,
        int outputStride,
        int bitDepth
    )
    {
        int max = (1 << bitDepth) - 1;
        for (int i = 0; i < height; i++)
        {
            for (int j = 0; j < width; j++)
            {
                int u = input[(i + Border) * inputStride + j + Border] << RstBits;
                int v = u << PrjBits;
                int k = i * width + j;
                if (xq0 != 0)
                    v += xq0 * (flt0[k] - u);
                if (xq1 != 0)
                    v += xq1 * (flt1[k] - u);
                short w = unchecked((short)RoundShift(v, PrjBits + RstBits));
                output[outputOffset + i * outputStride + j] = (ushort)Math.Clamp((int)w, 0, max);
            }
        }
    }

    // ROUND_POWER_OF_TWO on a signed value: an arithmetic shift.
    private static int RoundShift(int value, int bits) => (value + ((1 << bits) >> 1)) >> bits;
}
