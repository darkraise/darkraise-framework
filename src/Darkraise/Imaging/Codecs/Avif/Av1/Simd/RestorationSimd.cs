// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/restoration.c, av1/common/convolve.c, av1/common/convolve.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Pixels;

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
    // sample at 128, the taps' implicit centre step. The vector paths take 8 or 16 columns a step in 32-bit lanes, as
    // the scalar sums are, and finish each row's last columns with the scalar sample.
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
        int rows = height + 2 * Border;
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                WienerHorizontalV256(input, inputStride, width, rows, horizontal, temp, round0, bitDepth);
                WienerVerticalV256(temp, width, height, vertical, output, outputOffset, outputStride, round1, bitDepth);
                break;
            case SimdWidth.V128:
                WienerHorizontalV128(input, inputStride, width, rows, horizontal, temp, round0, bitDepth);
                WienerVerticalV128(temp, width, height, vertical, output, outputOffset, outputStride, round1, bitDepth);
                break;
            default:
                WienerHorizontalScalar(input, inputStride, width, rows, horizontal, temp, round0, bitDepth);
                WienerVerticalScalar(temp, width, height, vertical, output, outputOffset, outputStride, round1, bitDepth);
                break;
        }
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
        int limit = HorizontalLimit(bitDepth, round0);
        int offset = 1 << (bitDepth + FilterBits - 1);
        for (int y = 0; y < rows; y++)
        {
            ReadOnlySpan<ushort> line = input.Slice(y * inputStride, width + 2 * Border);
            Span<ushort> target = temp.Slice(y * width, width);
            for (int x = 0; x < width; x++)
                target[x] = WienerHorizontalAt(line, x, filter, offset, round0, limit);
        }
    }

    internal static void WienerHorizontalV128(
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
        int limit = HorizontalLimit(bitDepth, round0);
        int offset = 1 << (bitDepth + FilterBits - 1);
        Vector128<int> bias = Vector128.Create(offset + ((1 << round0) >> 1));
        Vector128<int> top = Vector128.Create(limit);
        int end = width & ~7;
        for (int y = 0; y < rows; y++)
        {
            ReadOnlySpan<ushort> line = input.Slice(y * inputStride, width + 2 * Border);
            Span<ushort> target = temp.Slice(y * width, width);
            for (int x = 0; x < end; x += 8)
            {
                (Vector128<int> lo, Vector128<int> hi) = LoadV128(line, x + Border);
                lo = bias + (lo << FilterBits);
                hi = bias + (hi << FilterBits);
                for (int k = 0; k < 2 * Border + 1; k++)
                {
                    Vector128<int> tap = Vector128.Create((int)filter[k]);
                    (Vector128<int> l, Vector128<int> h) = LoadV128(line, x + k);
                    lo += l * tap;
                    hi += h * tap;
                }

                StoreV128(
                    Vector128.Min(Vector128.Max(Vector128.ShiftRightArithmetic(lo, round0), Vector128<int>.Zero), top),
                    Vector128.Min(Vector128.Max(Vector128.ShiftRightArithmetic(hi, round0), Vector128<int>.Zero), top),
                    target[x..]
                );
            }

            for (int x = end; x < width; x++)
                target[x] = WienerHorizontalAt(line, x, filter, offset, round0, limit);
        }
    }

    internal static void WienerHorizontalV256(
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
        int limit = HorizontalLimit(bitDepth, round0);
        int offset = 1 << (bitDepth + FilterBits - 1);
        Vector256<int> bias = Vector256.Create(offset + ((1 << round0) >> 1));
        Vector256<int> top = Vector256.Create(limit);
        int end = width & ~15;
        for (int y = 0; y < rows; y++)
        {
            ReadOnlySpan<ushort> line = input.Slice(y * inputStride, width + 2 * Border);
            Span<ushort> target = temp.Slice(y * width, width);
            for (int x = 0; x < end; x += 16)
            {
                (Vector256<int> lo, Vector256<int> hi) = LoadV256(line, x + Border);
                lo = bias + (lo << FilterBits);
                hi = bias + (hi << FilterBits);
                for (int k = 0; k < 2 * Border + 1; k++)
                {
                    Vector256<int> tap = Vector256.Create((int)filter[k]);
                    (Vector256<int> l, Vector256<int> h) = LoadV256(line, x + k);
                    lo += l * tap;
                    hi += h * tap;
                }

                StoreV256(
                    Vector256.Min(Vector256.Max(Vector256.ShiftRightArithmetic(lo, round0), Vector256<int>.Zero), top),
                    Vector256.Min(Vector256.Max(Vector256.ShiftRightArithmetic(hi, round0), Vector256<int>.Zero), top),
                    target[x..]
                );
            }

            for (int x = end; x < width; x++)
                target[x] = WienerHorizontalAt(line, x, filter, offset, round0, limit);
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
                target[x] = WienerVerticalAt(temp, width, y, x, filter, offset, round1, max);
        }
    }

    internal static void WienerVerticalV128(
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
        Vector128<int> bias = Vector128.Create(((1 << round1) >> 1) - offset);
        Vector128<int> top = Vector128.Create(max);
        int end = width & ~7;
        for (int y = 0; y < height; y++)
        {
            Span<ushort> target = output.Slice(outputOffset + y * outputStride, width);
            for (int x = 0; x < end; x += 8)
            {
                (Vector128<int> lo, Vector128<int> hi) = LoadV128(temp, (y + Border) * width + x);
                lo = bias + (lo << FilterBits);
                hi = bias + (hi << FilterBits);
                for (int k = 0; k < 2 * Border + 1; k++)
                {
                    Vector128<int> tap = Vector128.Create((int)filter[k]);
                    (Vector128<int> l, Vector128<int> h) = LoadV128(temp, (y + k) * width + x);
                    lo += l * tap;
                    hi += h * tap;
                }

                StoreV128(
                    Vector128.Min(Vector128.Max(Vector128.ShiftRightArithmetic(lo, round1), Vector128<int>.Zero), top),
                    Vector128.Min(Vector128.Max(Vector128.ShiftRightArithmetic(hi, round1), Vector128<int>.Zero), top),
                    target[x..]
                );
            }

            for (int x = end; x < width; x++)
                target[x] = WienerVerticalAt(temp, width, y, x, filter, offset, round1, max);
        }
    }

    internal static void WienerVerticalV256(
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
        Vector256<int> bias = Vector256.Create(((1 << round1) >> 1) - offset);
        Vector256<int> top = Vector256.Create(max);
        int end = width & ~15;
        for (int y = 0; y < height; y++)
        {
            Span<ushort> target = output.Slice(outputOffset + y * outputStride, width);
            for (int x = 0; x < end; x += 16)
            {
                (Vector256<int> lo, Vector256<int> hi) = LoadV256(temp, (y + Border) * width + x);
                lo = bias + (lo << FilterBits);
                hi = bias + (hi << FilterBits);
                for (int k = 0; k < 2 * Border + 1; k++)
                {
                    Vector256<int> tap = Vector256.Create((int)filter[k]);
                    (Vector256<int> l, Vector256<int> h) = LoadV256(temp, (y + k) * width + x);
                    lo += l * tap;
                    hi += h * tap;
                }

                StoreV256(
                    Vector256.Min(Vector256.Max(Vector256.ShiftRightArithmetic(lo, round1), Vector256<int>.Zero), top),
                    Vector256.Min(Vector256.Max(Vector256.ShiftRightArithmetic(hi, round1), Vector256<int>.Zero), top),
                    target[x..]
                );
            }

            for (int x = end; x < width; x++)
                target[x] = WienerVerticalAt(temp, width, y, x, filter, offset, round1, max);
        }
    }

    private static int HorizontalLimit(int bitDepth, int round0) => (1 << (bitDepth + 1 + FilterBits - round0)) - 1;

    private static ushort WienerHorizontalAt(
        ReadOnlySpan<ushort> line,
        int x,
        ReadOnlySpan<short> filter,
        int offset,
        int round0,
        int limit
    )
    {
        int sum = (line[x + Border] << FilterBits) + offset;
        for (int k = 0; k < 2 * Border + 1; k++)
            sum += line[x + k] * filter[k];
        return (ushort)Math.Clamp(RoundShift(sum, round0), 0, limit);
    }

    private static ushort WienerVerticalAt(
        ReadOnlySpan<ushort> temp,
        int width,
        int y,
        int x,
        ReadOnlySpan<short> filter,
        int offset,
        int round1,
        int max
    )
    {
        int sum = (temp[(y + Border) * width + x] << FilterBits) - offset;
        for (int k = 0; k < 2 * Border + 1; k++)
            sum += temp[(y + k) * width + x] * filter[k];
        return (ushort)Math.Clamp(RoundShift(sum, round1), 0, max);
    }

    // The self-guided filter of parameter set set with projection (xqd0, xqd1): the radius-2 filter on alternate
    // rows (selfguided_restoration_fast_internal) and the radius-1 filter (selfguided_restoration_internal), each
    // where its radius is not 0, projected onto the input (av1_decode_xq and the final blend). The vector paths keep
    // libaom's 32-bit lanes (unsigned where it is), look the A table up lane by lane, and finish each row's last
    // columns with the scalar sample.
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
        SimdWidth simd = Av1Simd.Width;
        if (r0 > 0)
            Guided(simd, input, inputStride, width, height, r0, parameters[2], fast: true, a, b, flt0, bitDepth);
        if (r1 > 0)
            Guided(simd, input, inputStride, width, height, r1, parameters[3], fast: false, a, b, flt1, bitDepth);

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

        xq0 = r0 > 0 ? xq0 : 0;
        xq1 = r1 > 0 ? xq1 : 0;
        switch (simd)
        {
            case SimdWidth.V256:
                ProjectV256(
                    input,
                    inputStride,
                    width,
                    height,
                    flt0,
                    flt1,
                    xq0,
                    xq1,
                    output,
                    outputOffset,
                    outputStride,
                    bitDepth
                );
                break;
            case SimdWidth.V128:
                ProjectV128(
                    input,
                    inputStride,
                    width,
                    height,
                    flt0,
                    flt1,
                    xq0,
                    xq1,
                    output,
                    outputOffset,
                    outputStride,
                    bitDepth
                );
                break;
            default:
                ProjectScalar(
                    input,
                    inputStride,
                    width,
                    height,
                    flt0,
                    flt1,
                    xq0,
                    xq1,
                    output,
                    outputOffset,
                    outputStride,
                    bitDepth
                );
                break;
        }
    }

    private static void Guided(
        SimdWidth simd,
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
        switch (simd)
        {
            case SimdWidth.V256:
                GuidedV256(input, inputStride, width, height, r, s, fast, a, b, filtered, bitDepth);
                break;
            case SimdWidth.V128:
                GuidedV128(input, inputStride, width, height, r, s, fast, a, b, filtered, bitDepth);
                break;
            default:
                GuidedScalar(input, inputStride, width, height, r, s, fast, a, b, filtered, bitDepth);
                break;
        }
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
        for (int i = -1; i < height + 1; i += fast ? 2 : 1)
        {
            int row = (i + 1) * abStride + 1;
            for (int j = -1; j < width + 1; j++)
                (a[row + j], b[row + j]) = BoxAt(input, inputStride, i, j, r, s, bitDepth);
        }

        for (int i = 0; i < height; i++)
        {
            for (int j = 0; j < width; j++)
                filtered[i * width + j] = GuidedAt(input, inputStride, a, b, abStride, i, j, fast);
        }
    }

    // Eight columns a step: the box sums of A and B in two halves of 4, the weights over A and B in two halves.
    internal static void GuidedV128(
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
        int n = (2 * r + 1) * (2 * r + 1);
        for (int i = -1; i < height + 1; i += fast ? 2 : 1)
        {
            int row = (i + 1) * abStride + 1;
            int j = -1;
            for (; j + 8 <= width + 1; j += 8)
            {
                Vector128<int> sumLo = Vector128<int>.Zero;
                Vector128<int> sumHi = Vector128<int>.Zero;
                Vector128<int> squaresLo = Vector128<int>.Zero;
                Vector128<int> squaresHi = Vector128<int>.Zero;
                for (int dy = -r; dy <= r; dy++)
                {
                    int at = (i + dy + Border) * inputStride + j + Border - r;
                    for (int dx = 0; dx <= 2 * r; dx++)
                    {
                        (Vector128<int> lo, Vector128<int> hi) = LoadV128(input, at + dx);
                        sumLo += lo;
                        sumHi += hi;
                        squaresLo += lo * lo;
                        squaresHi += hi * hi;
                    }
                }

                (Vector128<int> aLo, Vector128<int> bLo) = CoefficientsV128(sumLo, squaresLo, n, s, bitDepth);
                (Vector128<int> aHi, Vector128<int> bHi) = CoefficientsV128(sumHi, squaresHi, n, s, bitDepth);
                aLo.CopyTo(a[(row + j)..]);
                aHi.CopyTo(a[(row + j + 4)..]);
                bLo.CopyTo(b[(row + j)..]);
                bHi.CopyTo(b[(row + j + 4)..]);
            }

            for (; j < width + 1; j++)
                (a[row + j], b[row + j]) = BoxAt(input, inputStride, i, j, r, s, bitDepth);
        }

        int end = width & ~7;
        for (int i = 0; i < height; i++)
        {
            int shift = fast && (i & 1) == 1 ? SgrBits + 4 - RstBits : SgrBits + 5 - RstBits;
            Vector128<int> half = Vector128.Create((1 << shift) >> 1);
            for (int j = 0; j < end; j += 8)
            {
                int k = (i + 1) * abStride + j + 1;
                (Vector128<int> lo, Vector128<int> hi) = LoadV128(input, (i + Border) * inputStride + j + Border);
                Vector128
                    .ShiftRightArithmetic(
                        WeighV128(a, k, abStride, fast, i) * lo + WeighV128(b, k, abStride, fast, i) + half,
                        shift
                    )
                    .CopyTo(filtered[(i * width + j)..]);
                Vector128
                    .ShiftRightArithmetic(
                        WeighV128(a, k + 4, abStride, fast, i) * hi + WeighV128(b, k + 4, abStride, fast, i) + half,
                        shift
                    )
                    .CopyTo(filtered[(i * width + j + 4)..]);
            }

            for (int j = end; j < width; j++)
                filtered[i * width + j] = GuidedAt(input, inputStride, a, b, abStride, i, j, fast);
        }
    }

    // Sixteen columns a step, in two halves of 8.
    internal static void GuidedV256(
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
        int n = (2 * r + 1) * (2 * r + 1);
        for (int i = -1; i < height + 1; i += fast ? 2 : 1)
        {
            int row = (i + 1) * abStride + 1;
            int j = -1;
            for (; j + 16 <= width + 1; j += 16)
            {
                Vector256<int> sumLo = Vector256<int>.Zero;
                Vector256<int> sumHi = Vector256<int>.Zero;
                Vector256<int> squaresLo = Vector256<int>.Zero;
                Vector256<int> squaresHi = Vector256<int>.Zero;
                for (int dy = -r; dy <= r; dy++)
                {
                    int at = (i + dy + Border) * inputStride + j + Border - r;
                    for (int dx = 0; dx <= 2 * r; dx++)
                    {
                        (Vector256<int> lo, Vector256<int> hi) = LoadV256(input, at + dx);
                        sumLo += lo;
                        sumHi += hi;
                        squaresLo += lo * lo;
                        squaresHi += hi * hi;
                    }
                }

                (Vector256<int> aLo, Vector256<int> bLo) = CoefficientsV256(sumLo, squaresLo, n, s, bitDepth);
                (Vector256<int> aHi, Vector256<int> bHi) = CoefficientsV256(sumHi, squaresHi, n, s, bitDepth);
                aLo.CopyTo(a[(row + j)..]);
                aHi.CopyTo(a[(row + j + 8)..]);
                bLo.CopyTo(b[(row + j)..]);
                bHi.CopyTo(b[(row + j + 8)..]);
            }

            for (; j < width + 1; j++)
                (a[row + j], b[row + j]) = BoxAt(input, inputStride, i, j, r, s, bitDepth);
        }

        int end = width & ~15;
        for (int i = 0; i < height; i++)
        {
            int shift = fast && (i & 1) == 1 ? SgrBits + 4 - RstBits : SgrBits + 5 - RstBits;
            Vector256<int> half = Vector256.Create((1 << shift) >> 1);
            for (int j = 0; j < end; j += 16)
            {
                int k = (i + 1) * abStride + j + 1;
                (Vector256<int> lo, Vector256<int> hi) = LoadV256(input, (i + Border) * inputStride + j + Border);
                Vector256
                    .ShiftRightArithmetic(
                        WeighV256(a, k, abStride, fast, i) * lo + WeighV256(b, k, abStride, fast, i) + half,
                        shift
                    )
                    .CopyTo(filtered[(i * width + j)..]);
                Vector256
                    .ShiftRightArithmetic(
                        WeighV256(a, k + 8, abStride, fast, i) * hi + WeighV256(b, k + 8, abStride, fast, i) + half,
                        shift
                    )
                    .CopyTo(filtered[(i * width + j + 8)..]);
            }

            for (int j = end; j < width; j++)
                filtered[i * width + j] = GuidedAt(input, inputStride, a, b, abStride, i, j, fast);
        }
    }

    // One position's box sum and box sum of squares of radius r, turned into its A and B.
    private static (int A, int B) BoxAt(ReadOnlySpan<ushort> input, int inputStride, int i, int j, int r, int s, int bitDepth)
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

        return Coefficients(sum, squares, r, s, bitDepth);
    }

    // One sample's filtered value from the A and B around it (abStride apart by row, k at the sample).
    private static int GuidedAt(
        ReadOnlySpan<ushort> input,
        int inputStride,
        ReadOnlySpan<int> a,
        ReadOnlySpan<int> b,
        int abStride,
        int i,
        int j,
        bool fast
    )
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

        return RoundShift(weightA * value + weightB, shift);
    }

    private static int Cross(ReadOnlySpan<int> v, int k, int stride) =>
        v[k] + v[k - 1] + v[k + 1] + v[k - stride] + v[k + stride];

    private static int Diagonals(ReadOnlySpan<int> v, int k, int stride) =>
        v[k - 1 - stride] + v[k - 1 + stride] + v[k + 1 - stride] + v[k + 1 + stride];

    // GuidedAt's weights for 4 or 8 positions from k on.
    private static Vector128<int> WeighV128(ReadOnlySpan<int> v, int k, int stride, bool fast, int i)
    {
        Vector128<int> diagonals = At(v, k - 1 - stride) + At(v, k - 1 + stride) + At(v, k + 1 - stride) + At(v, k + 1 + stride);
        if (!fast)
            return (At(v, k) + At(v, k - 1) + At(v, k + 1) + At(v, k - stride) + At(v, k + stride)) * 4 + diagonals * 3;
        if ((i & 1) == 0)
            return (At(v, k - stride) + At(v, k + stride)) * 6 + diagonals * 5;
        return At(v, k) * 6 + (At(v, k - 1) + At(v, k + 1)) * 5;

        static Vector128<int> At(ReadOnlySpan<int> v, int at) => Vector128.Create(v.Slice(at, 4));
    }

    private static Vector256<int> WeighV256(ReadOnlySpan<int> v, int k, int stride, bool fast, int i)
    {
        Vector256<int> diagonals = At(v, k - 1 - stride) + At(v, k - 1 + stride) + At(v, k + 1 - stride) + At(v, k + 1 + stride);
        if (!fast)
            return (At(v, k) + At(v, k - 1) + At(v, k + 1) + At(v, k - stride) + At(v, k + stride)) * 4 + diagonals * 3;
        if ((i & 1) == 0)
            return (At(v, k - stride) + At(v, k + stride)) * 6 + diagonals * 5;
        return At(v, k) * 6 + (At(v, k - 1) + At(v, k + 1)) * 5;

        static Vector256<int> At(ReadOnlySpan<int> v, int at) => Vector256.Create(v.Slice(at, 8));
    }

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

    // Coefficients over 4 or 8 positions; the multiplications wrap as the scalar unsigned ones do.
    private static (Vector128<int> A, Vector128<int> B) CoefficientsV128(
        Vector128<int> sum,
        Vector128<int> squares,
        int n,
        int s,
        int bitDepth
    )
    {
        int shift = bitDepth - 8;
        Vector128<uint> a = Vector128
            .ShiftRightArithmetic(squares + Vector128.Create((1 << (2 * shift)) >> 1), 2 * shift)
            .AsUInt32();
        Vector128<uint> b = Vector128.ShiftRightArithmetic(sum + Vector128.Create((1 << shift) >> 1), shift).AsUInt32();
        Vector128<uint> an = a * (uint)n;
        Vector128<uint> bb = b * b;
        Vector128<uint> p = Vector128.AndNot(an - bb, Vector128.LessThan(an, bb));
        Vector128<uint> z = Vector128.Min(
            Vector128.ShiftRightLogical(p * (uint)s + Vector128.Create(1u << (MtableBits - 1)), MtableBits),
            Vector128.Create(255u)
        );
        Vector128<int> weight = Vector128.Create(
            XByXPlus1[(int)z.GetElement(0)],
            XByXPlus1[(int)z.GetElement(1)],
            XByXPlus1[(int)z.GetElement(2)],
            XByXPlus1[(int)z.GetElement(3)]
        );
        Vector128<uint> product = (Vector128.Create(1 << SgrBits) - weight).AsUInt32() * sum.AsUInt32() * (uint)OneByX[n - 1];
        return (weight, Vector128.ShiftRightLogical(product + Vector128.Create(1u << (RecipBits - 1)), RecipBits).AsInt32());
    }

    private static (Vector256<int> A, Vector256<int> B) CoefficientsV256(
        Vector256<int> sum,
        Vector256<int> squares,
        int n,
        int s,
        int bitDepth
    )
    {
        int shift = bitDepth - 8;
        Vector256<uint> a = Vector256
            .ShiftRightArithmetic(squares + Vector256.Create((1 << (2 * shift)) >> 1), 2 * shift)
            .AsUInt32();
        Vector256<uint> b = Vector256.ShiftRightArithmetic(sum + Vector256.Create((1 << shift) >> 1), shift).AsUInt32();
        Vector256<uint> an = a * (uint)n;
        Vector256<uint> bb = b * b;
        Vector256<uint> p = Vector256.AndNot(an - bb, Vector256.LessThan(an, bb));
        Vector256<uint> z = Vector256.Min(
            Vector256.ShiftRightLogical(p * (uint)s + Vector256.Create(1u << (MtableBits - 1)), MtableBits),
            Vector256.Create(255u)
        );
        Vector256<int> weight = Vector256.Create(
            XByXPlus1[(int)z.GetElement(0)],
            XByXPlus1[(int)z.GetElement(1)],
            XByXPlus1[(int)z.GetElement(2)],
            XByXPlus1[(int)z.GetElement(3)],
            XByXPlus1[(int)z.GetElement(4)],
            XByXPlus1[(int)z.GetElement(5)],
            XByXPlus1[(int)z.GetElement(6)],
            XByXPlus1[(int)z.GetElement(7)]
        );
        Vector256<uint> product = (Vector256.Create(1 << SgrBits) - weight).AsUInt32() * sum.AsUInt32() * (uint)OneByX[n - 1];
        return (weight, Vector256.ShiftRightLogical(product + Vector256.Create(1u << (RecipBits - 1)), RecipBits).AsInt32());
    }

    // The blend of av1_apply_selfguided_restoration_c: the input plus each filter's difference from it, weighted by
    // xq0 and xq1 (0 for a skipped filter, whose buffer is then never read for its value), truncated to 16 bits and
    // clipped to the depth.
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
            Span<ushort> target = output.Slice(outputOffset + i * outputStride, width);
            for (int j = 0; j < width; j++)
                target[j] = ProjectAt(input, inputStride, width, flt0, flt1, xq0, xq1, i, j, max);
        }
    }

    // A skipped filter's weight is 0, so its stale buffer adds nothing to the lanes.
    internal static void ProjectV128(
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
        Vector128<int> top = Vector128.Create(max);
        int end = width & ~7;
        for (int i = 0; i < height; i++)
        {
            Span<ushort> target = output.Slice(outputOffset + i * outputStride, width);
            for (int j = 0; j < end; j += 8)
            {
                int k = i * width + j;
                (Vector128<int> lo, Vector128<int> hi) = LoadV128(input, (i + Border) * inputStride + j + Border);
                StoreV128(Blend(lo, flt0, flt1, k, xq0, xq1, top), Blend(hi, flt0, flt1, k + 4, xq0, xq1, top), target[j..]);
            }

            for (int j = end; j < width; j++)
                target[j] = ProjectAt(input, inputStride, width, flt0, flt1, xq0, xq1, i, j, max);
        }

        static Vector128<int> Blend(
            Vector128<int> sample,
            ReadOnlySpan<int> flt0,
            ReadOnlySpan<int> flt1,
            int k,
            int xq0,
            int xq1,
            Vector128<int> top
        )
        {
            Vector128<int> u = sample << RstBits;
            Vector128<int> v =
                (u << PrjBits) + (Vector128.Create(flt0.Slice(k, 4)) - u) * xq0 + (Vector128.Create(flt1.Slice(k, 4)) - u) * xq1;
            Vector128<int> w = Vector128.ShiftRightArithmetic(
                v + Vector128.Create(1 << (PrjBits + RstBits - 1)),
                PrjBits + RstBits
            );
            w = Vector128.ShiftRightArithmetic(w << 16, 16);
            return Vector128.Min(Vector128.Max(w, Vector128<int>.Zero), top);
        }
    }

    internal static void ProjectV256(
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
        Vector256<int> top = Vector256.Create(max);
        int end = width & ~15;
        for (int i = 0; i < height; i++)
        {
            Span<ushort> target = output.Slice(outputOffset + i * outputStride, width);
            for (int j = 0; j < end; j += 16)
            {
                int k = i * width + j;
                (Vector256<int> lo, Vector256<int> hi) = LoadV256(input, (i + Border) * inputStride + j + Border);
                StoreV256(Blend(lo, flt0, flt1, k, xq0, xq1, top), Blend(hi, flt0, flt1, k + 8, xq0, xq1, top), target[j..]);
            }

            for (int j = end; j < width; j++)
                target[j] = ProjectAt(input, inputStride, width, flt0, flt1, xq0, xq1, i, j, max);
        }

        static Vector256<int> Blend(
            Vector256<int> sample,
            ReadOnlySpan<int> flt0,
            ReadOnlySpan<int> flt1,
            int k,
            int xq0,
            int xq1,
            Vector256<int> top
        )
        {
            Vector256<int> u = sample << RstBits;
            Vector256<int> v =
                (u << PrjBits) + (Vector256.Create(flt0.Slice(k, 8)) - u) * xq0 + (Vector256.Create(flt1.Slice(k, 8)) - u) * xq1;
            Vector256<int> w = Vector256.ShiftRightArithmetic(
                v + Vector256.Create(1 << (PrjBits + RstBits - 1)),
                PrjBits + RstBits
            );
            w = Vector256.ShiftRightArithmetic(w << 16, 16);
            return Vector256.Min(Vector256.Max(w, Vector256<int>.Zero), top);
        }
    }

    private static ushort ProjectAt(
        ReadOnlySpan<ushort> input,
        int inputStride,
        int width,
        ReadOnlySpan<int> flt0,
        ReadOnlySpan<int> flt1,
        int xq0,
        int xq1,
        int i,
        int j,
        int max
    )
    {
        int u = input[(i + Border) * inputStride + j + Border] << RstBits;
        int v = u << PrjBits;
        int k = i * width + j;
        if (xq0 != 0)
            v += xq0 * (flt0[k] - u);
        if (xq1 != 0)
            v += xq1 * (flt1[k] - u);
        short w = unchecked((short)RoundShift(v, PrjBits + RstBits));
        return (ushort)Math.Clamp((int)w, 0, max);
    }

    // Eight samples from source[at] as two 4-lane halves.
    private static (Vector128<int> Lo, Vector128<int> Hi) LoadV128(ReadOnlySpan<ushort> source, int at)
    {
        (Vector128<uint> lo, Vector128<uint> hi) = Vector128.Widen(Vector128.Create(source.Slice(at, 8)));
        return (lo.AsInt32(), hi.AsInt32());
    }

    private static (Vector256<int> Lo, Vector256<int> Hi) LoadV256(ReadOnlySpan<ushort> source, int at)
    {
        (Vector256<uint> lo, Vector256<uint> hi) = Vector256.Widen(Vector256.Create(source.Slice(at, 16)));
        return (lo.AsInt32(), hi.AsInt32());
    }

    // Two halves already clamped to 0 to 65535, narrowed into target.
    private static void StoreV128(Vector128<int> lo, Vector128<int> hi, Span<ushort> target) =>
        Vector128.Narrow(lo.AsUInt32(), hi.AsUInt32()).CopyTo(target);

    private static void StoreV256(Vector256<int> lo, Vector256<int> hi, Span<ushort> target) =>
        Vector256.Narrow(lo.AsUInt32(), hi.AsUInt32()).CopyTo(target);

    // ROUND_POWER_OF_TWO on a signed value: an arithmetic shift.
    private static int RoundShift(int value, int bits) => (value + ((1 << bits) >> 1)) >> bits;
}
