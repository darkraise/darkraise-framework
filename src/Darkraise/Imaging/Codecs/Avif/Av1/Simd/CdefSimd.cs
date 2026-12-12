// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/common/cdef_block.c, av1/common/cdef_block_simd.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Simd;

// CDEF's two kernels: cdef_find_dir and cdef_filter_block_internal. The vector paths work in 32-bit lanes, so every
// sum, clamp and wrap is the scalar one; the direction costs stay scalar over the vector-built partial sums.
internal static class CdefSimd
{
    private const int Partials = 8 * 15;

    private static ReadOnlySpan<int> DivTable => [0, 840, 420, 280, 210, 168, 140, 120, 105];

    // The direction (0 is 45 degrees up-right, 2 horizontal) whose lines best explain the 8x8 block at image[offset],
    // and the difference between its cost and the orthogonal direction's, over 1024.
    internal static int FindDirection(ReadOnlySpan<ushort> image, int offset, int stride, out int variance, int coeffShift) =>
        Av1Simd.Width switch
        {
            SimdWidth.V256 => FindDirectionV256(image, offset, stride, out variance, coeffShift),
            SimdWidth.V128 => FindDirectionV128(image, offset, stride, out variance, coeffShift),
            _ => FindDirectionScalar(image, offset, stride, out variance, coeffShift),
        };

    internal static int FindDirectionScalar(ReadOnlySpan<ushort> image, int offset, int stride, out int variance, int coeffShift)
    {
        Span<int> partial = stackalloc int[Partials];
        partial.Clear();
        for (int i = 0; i < 8; i++)
        {
            for (int j = 0; j < 8; j++)
            {
                int x = (image[offset + i * stride + j] >> coeffShift) - 128;
                partial[0 * 15 + i + j] += x;
                partial[1 * 15 + i + j / 2] += x;
                partial[2 * 15 + i] += x;
                partial[3 * 15 + 3 + i - j / 2] += x;
                partial[4 * 15 + 7 + i - j] += x;
                partial[5 * 15 + 3 - i / 2 + j] += x;
                partial[6 * 15 + j] += x;
                partial[7 * 15 + i / 2 + j] += x;
            }
        }
        return BestDirection(partial, out variance);
    }

    // Each row is two 4-lane halves: lo holds columns 0 to 3, hi columns 4 to 7. A line's partial sums are added at
    // the row's offset into that direction's 15 entries (reversed for directions 3 and 4, pairwise for 1 and 3).
    internal static int FindDirectionV128(ReadOnlySpan<ushort> image, int offset, int stride, out int variance, int coeffShift)
    {
        Span<int> partial = stackalloc int[Partials];
        partial.Clear();
        Vector128<int> bias = Vector128.Create(128);
        Vector128<int> reverse = Vector128.Create(3, 2, 1, 0);
        Vector128<int> columnsLo = Vector128<int>.Zero;
        Vector128<int> columnsHi = Vector128<int>.Zero;
        for (int i = 0; i < 8; i++)
        {
            (Vector128<uint> wideLo, Vector128<uint> wideHi) = Vector128.Widen(
                Vector128.Create(image.Slice(offset + i * stride, 8))
            );
            Vector128<int> lo = Vector128.ShiftRightArithmetic(wideLo.AsInt32(), coeffShift) - bias;
            Vector128<int> hi = Vector128.ShiftRightArithmetic(wideHi.AsInt32(), coeffShift) - bias;
            columnsLo += lo;
            columnsHi += hi;
            partial[2 * 15 + i] = Vector128.Sum(lo + hi);
            AddAt(partial, 0 * 15 + i, lo);
            AddAt(partial, 0 * 15 + i + 4, hi);
            AddAt(partial, 4 * 15 + i, Vector128.Shuffle(hi, reverse));
            AddAt(partial, 4 * 15 + i + 4, Vector128.Shuffle(lo, reverse));
            AddAt(partial, 5 * 15 + 3 - i / 2, lo);
            AddAt(partial, 5 * 15 + 7 - i / 2, hi);
            AddAt(partial, 7 * 15 + i / 2, lo);
            AddAt(partial, 7 * 15 + i / 2 + 4, hi);
            Vector128<int> pairLo =
                Vector128.Shuffle(lo, Vector128.Create(0, 2, 1, 3)) + Vector128.Shuffle(lo, Vector128.Create(1, 3, 0, 2));
            Vector128<int> pairHi =
                Vector128.Shuffle(hi, Vector128.Create(0, 2, 1, 3)) + Vector128.Shuffle(hi, Vector128.Create(1, 3, 0, 2));
            Vector128<int> pairs = Vector128.ConditionalSelect(
                Vector128.Create(-1, -1, 0, 0),
                pairLo,
                Vector128.Shuffle(pairHi, Vector128.Create(0, 1, 0, 1))
            );
            AddAt(partial, 1 * 15 + i, pairs);
            AddAt(partial, 3 * 15 + i, Vector128.Shuffle(pairs, reverse));
        }
        columnsLo.CopyTo(partial[(6 * 15)..]);
        columnsHi.CopyTo(partial[(6 * 15 + 4)..]);
        return BestDirection(partial, out variance);

        static void AddAt(Span<int> partial, int at, Vector128<int> values) =>
            (Vector128.Create((ReadOnlySpan<int>)partial.Slice(at, 4)) + values).CopyTo(partial[at..]);
    }

    internal static int FindDirectionV256(ReadOnlySpan<ushort> image, int offset, int stride, out int variance, int coeffShift)
    {
        Span<int> partial = stackalloc int[Partials];
        partial.Clear();
        Vector256<int> bias = Vector256.Create(128);
        Vector256<int> reverse = Vector256.Create(7, 6, 5, 4, 3, 2, 1, 0);
        Vector256<int> evens = Vector256.Create(0, 2, 4, 6, 0, 2, 4, 6);
        Vector256<int> odds = Vector256.Create(1, 3, 5, 7, 1, 3, 5, 7);
        Vector256<int> columns = Vector256<int>.Zero;
        for (int i = 0; i < 8; i++)
        {
            (Vector128<uint> wideLo, Vector128<uint> wideHi) = Vector128.Widen(
                Vector128.Create(image.Slice(offset + i * stride, 8))
            );
            Vector256<int> row = Vector256.ShiftRightArithmetic(Vector256.Create(wideLo, wideHi).AsInt32(), coeffShift) - bias;
            columns += row;
            partial[2 * 15 + i] = Vector256.Sum(row);
            AddAt(partial, 0 * 15 + i, row);
            AddAt(partial, 4 * 15 + i, Vector256.Shuffle(row, reverse));
            AddAt(partial, 5 * 15 + 3 - i / 2, row);
            AddAt(partial, 7 * 15 + i / 2, row);
            Vector128<int> pairs = (Vector256.Shuffle(row, evens) + Vector256.Shuffle(row, odds)).GetLower();
            AddAt128(partial, 1 * 15 + i, pairs);
            AddAt128(partial, 3 * 15 + i, Vector128.Shuffle(pairs, Vector128.Create(3, 2, 1, 0)));
        }
        columns.CopyTo(partial[(6 * 15)..]);
        return BestDirection(partial, out variance);

        static void AddAt(Span<int> partial, int at, Vector256<int> values) =>
            (Vector256.Create((ReadOnlySpan<int>)partial.Slice(at, 8)) + values).CopyTo(partial[at..]);

        static void AddAt128(Span<int> partial, int at, Vector128<int> values) =>
            (Vector128.Create((ReadOnlySpan<int>)partial.Slice(at, 4)) + values).CopyTo(partial[at..]);
    }

    private static int BestDirection(ReadOnlySpan<int> partial, out int variance)
    {
        Span<int> cost = stackalloc int[8];
        cost.Clear();
        for (int i = 0; i < 8; i++)
        {
            cost[2] += partial[2 * 15 + i] * partial[2 * 15 + i];
            cost[6] += partial[6 * 15 + i] * partial[6 * 15 + i];
        }

        cost[2] *= DivTable[8];
        cost[6] *= DivTable[8];
        for (int i = 0; i < 7; i++)
        {
            cost[0] += (partial[i] * partial[i] + partial[14 - i] * partial[14 - i]) * DivTable[i + 1];
            cost[4] +=
                (partial[4 * 15 + i] * partial[4 * 15 + i] + partial[4 * 15 + 14 - i] * partial[4 * 15 + 14 - i])
                * DivTable[i + 1];
        }

        cost[0] += partial[7] * partial[7] * DivTable[8];
        cost[4] += partial[4 * 15 + 7] * partial[4 * 15 + 7] * DivTable[8];
        for (int i = 1; i < 8; i += 2)
        {
            for (int j = 0; j < 5; j++)
                cost[i] += partial[i * 15 + 3 + j] * partial[i * 15 + 3 + j];
            cost[i] *= DivTable[8];
            for (int j = 0; j < 3; j++)
            {
                cost[i] +=
                    (partial[i * 15 + j] * partial[i * 15 + j] + partial[i * 15 + 10 - j] * partial[i * 15 + 10 - j])
                    * DivTable[2 * j + 2];
            }
        }

        int bestCost = 0;
        int bestDir = 0;
        for (int i = 0; i < 8; i++)
        {
            if (cost[i] > bestCost)
            {
                bestCost = cost[i];
                bestDir = i;
            }
        }

        variance = (bestCost - cost[(bestDir + 4) & 7]) >> 10;
        return bestDir;
    }

    // The block of bw x bh samples at input[at] (rows Cdef.Stride apart), smoothed along dir into dst. bw is 4 or 8.
    internal static void FilterBlock(
        Span<ushort> dst,
        int dstOffset,
        int dstride,
        ReadOnlySpan<ushort> input,
        int at,
        int priStrength,
        int secStrength,
        int dir,
        int damping,
        int coeffShift,
        int bw,
        int bh
    )
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                FilterBlockV256(dst, dstOffset, dstride, input, at, priStrength, secStrength, dir, damping, coeffShift, bw, bh);
                break;
            case SimdWidth.V128:
                FilterBlockV128(dst, dstOffset, dstride, input, at, priStrength, secStrength, dir, damping, coeffShift, bw, bh);
                break;
            default:
                FilterBlockScalar(dst, dstOffset, dstride, input, at, priStrength, secStrength, dir, damping, coeffShift, bw, bh);
                break;
        }
    }

    internal static void FilterBlockScalar(
        Span<ushort> dst,
        int dstOffset,
        int dstride,
        ReadOnlySpan<ushort> input,
        int at,
        int priStrength,
        int secStrength,
        int dir,
        int damping,
        int coeffShift,
        int bw,
        int bh
    )
    {
        bool primary = priStrength != 0;
        bool secondary = secStrength != 0;
        bool clip = primary && secondary;
        int tap0 = ((priStrength >> coeffShift) & 1) == 0 ? 4 : 3;
        int tap1 = ((priStrength >> coeffShift) & 1) == 0 ? 2 : 3;
        for (int i = 0; i < bh; i++)
        {
            for (int j = 0; j < bw; j++)
            {
                int position = at + i * Cdef.Stride + j;
                int x = input[position];
                int sum = 0;
                int max = x;
                int min = x;
                for (int k = 0; k < 2; k++)
                {
                    if (primary)
                    {
                        int offset = Cdef.Direction(dir, k);
                        int p0 = input[position + offset];
                        int p1 = input[position - offset];
                        int tap = k == 0 ? tap0 : tap1;
                        sum += tap * Constrain(p0 - x, priStrength, damping);
                        sum += tap * Constrain(p1 - x, priStrength, damping);
                        if (clip)
                        {
                            if (p0 != Cdef.VeryLarge)
                                max = Math.Max(p0, max);
                            if (p1 != Cdef.VeryLarge)
                                max = Math.Max(p1, max);
                            min = Math.Min(Math.Min(p0, min), p1);
                        }
                    }

                    if (secondary)
                    {
                        int plus = Cdef.Direction(dir + 2, k);
                        int minus = Cdef.Direction(dir - 2, k);
                        int s0 = input[position + plus];
                        int s1 = input[position - plus];
                        int s2 = input[position + minus];
                        int s3 = input[position - minus];
                        if (clip)
                        {
                            if (s0 != Cdef.VeryLarge)
                                max = Math.Max(s0, max);
                            if (s1 != Cdef.VeryLarge)
                                max = Math.Max(s1, max);
                            if (s2 != Cdef.VeryLarge)
                                max = Math.Max(s2, max);
                            if (s3 != Cdef.VeryLarge)
                                max = Math.Max(s3, max);
                            min = Math.Min(Math.Min(Math.Min(Math.Min(s0, min), s1), s2), s3);
                        }

                        int tap = k == 0 ? 2 : 1;
                        sum += tap * Constrain(s0 - x, secStrength, damping);
                        sum += tap * Constrain(s1 - x, secStrength, damping);
                        sum += tap * Constrain(s2 - x, secStrength, damping);
                        sum += tap * Constrain(s3 - x, secStrength, damping);
                    }
                }

                int y = x + ((8 + sum - (sum < 0 ? 1 : 0)) >> 4);
                if (clip)
                    y = Math.Clamp(y, min, max);
                dst[dstOffset + i * dstride + j] = (ushort)y;
            }
        }
    }

    // constrain
    private static int Constrain(int diff, int threshold, int damping)
    {
        if (threshold == 0)
            return 0;
        int shift = Math.Max(0, damping - Cdef.Msb(threshold));
        int magnitude = Math.Abs(diff);
        int value = Math.Clamp(threshold - (magnitude >> shift), 0, magnitude);
        return diff < 0 ? -value : value;
    }

    // Four samples of one row per step: a row of 8 is two steps. The secondary taps' VeryLarge borders are masked out
    // of the maximum as the scalar path skips them (every sample is at least 0, so a masked 0 never wins).
    internal static void FilterBlockV128(
        Span<ushort> dst,
        int dstOffset,
        int dstride,
        ReadOnlySpan<ushort> input,
        int at,
        int priStrength,
        int secStrength,
        int dir,
        int damping,
        int coeffShift,
        int bw,
        int bh
    )
    {
        bool primary = priStrength != 0;
        bool secondary = secStrength != 0;
        bool clip = primary && secondary;
        int odd = (priStrength >> coeffShift) & 1;
        var tap0 = Vector128.Create(odd == 0 ? 4 : 3);
        var tap1 = Vector128.Create(odd == 0 ? 2 : 3);
        int priShift = primary ? Math.Max(0, damping - Cdef.Msb(priStrength)) : 0;
        int secShift = secondary ? Math.Max(0, damping - Cdef.Msb(secStrength)) : 0;
        var pri = Vector128.Create(priStrength);
        var sec = Vector128.Create(secStrength);
        Span<int> lanes = stackalloc int[4];
        for (int i = 0; i < bh; i++)
        {
            for (int j = 0; j < bw; j += 4)
            {
                int position = at + i * Cdef.Stride + j;
                Vector128<int> x = Load(input, position);
                Vector128<int> sum = Vector128<int>.Zero;
                Vector128<int> max = x;
                Vector128<int> min = x;
                for (int k = 0; k < 2; k++)
                {
                    if (primary)
                    {
                        int offset = Cdef.Direction(dir, k);
                        Vector128<int> p0 = Load(input, position + offset);
                        Vector128<int> p1 = Load(input, position - offset);
                        Vector128<int> tap = k == 0 ? tap0 : tap1;
                        sum += tap * (Constrain(p0 - x, pri, priShift) + Constrain(p1 - x, pri, priShift));
                        if (clip)
                        {
                            max = Vector128.Max(Vector128.Max(max, Visible(p0)), Visible(p1));
                            min = Vector128.Min(Vector128.Min(min, p0), p1);
                        }
                    }

                    if (secondary)
                    {
                        int plus = Cdef.Direction(dir + 2, k);
                        int minus = Cdef.Direction(dir - 2, k);
                        Vector128<int> s0 = Load(input, position + plus);
                        Vector128<int> s1 = Load(input, position - plus);
                        Vector128<int> s2 = Load(input, position + minus);
                        Vector128<int> s3 = Load(input, position - minus);
                        if (clip)
                        {
                            max = Vector128.Max(Vector128.Max(max, Visible(s0)), Visible(s1));
                            max = Vector128.Max(Vector128.Max(max, Visible(s2)), Visible(s3));
                            min = Vector128.Min(Vector128.Min(Vector128.Min(Vector128.Min(min, s0), s1), s2), s3);
                        }

                        Vector128<int> constrained =
                            Constrain(s0 - x, sec, secShift)
                            + Constrain(s1 - x, sec, secShift)
                            + Constrain(s2 - x, sec, secShift)
                            + Constrain(s3 - x, sec, secShift);
                        sum += k == 0 ? constrained + constrained : constrained;
                    }
                }

                Vector128<int> y =
                    x + Vector128.ShiftRightArithmetic(Vector128.Create(8) + sum + Vector128.ShiftRightArithmetic(sum, 31), 4);
                if (clip)
                    y = Vector128.Min(Vector128.Max(y, min), max);
                y.CopyTo(lanes);
                int target = dstOffset + i * dstride + j;
                for (int l = 0; l < 4; l++)
                    dst[target + l] = (ushort)lanes[l];
            }
        }

        static Vector128<int> Load(ReadOnlySpan<ushort> input, int at) =>
            Vector128.Create(input[at], input[at + 1], input[at + 2], input[at + 3]);

        static Vector128<int> Visible(Vector128<int> sample) =>
            Vector128.AndNot(sample, Vector128.Equals(sample, Vector128.Create((int)Cdef.VeryLarge)));

        static Vector128<int> Constrain(Vector128<int> diff, Vector128<int> threshold, int shift)
        {
            Vector128<int> magnitude = Vector128.Abs(diff);
            Vector128<int> value = Vector128.Min(
                Vector128.Max(threshold - Vector128.ShiftRightArithmetic(magnitude, shift), Vector128<int>.Zero),
                magnitude
            );
            return Vector128.ConditionalSelect(Vector128.LessThan(diff, Vector128<int>.Zero), -value, value);
        }
    }

    // Eight samples per step: one row of 8, or two rows of 4.
    internal static void FilterBlockV256(
        Span<ushort> dst,
        int dstOffset,
        int dstride,
        ReadOnlySpan<ushort> input,
        int at,
        int priStrength,
        int secStrength,
        int dir,
        int damping,
        int coeffShift,
        int bw,
        int bh
    )
    {
        bool primary = priStrength != 0;
        bool secondary = secStrength != 0;
        bool clip = primary && secondary;
        int odd = (priStrength >> coeffShift) & 1;
        var tap0 = Vector256.Create(odd == 0 ? 4 : 3);
        var tap1 = Vector256.Create(odd == 0 ? 2 : 3);
        int priShift = primary ? Math.Max(0, damping - Cdef.Msb(priStrength)) : 0;
        int secShift = secondary ? Math.Max(0, damping - Cdef.Msb(secStrength)) : 0;
        var pri = Vector256.Create(priStrength);
        var sec = Vector256.Create(secStrength);
        int rows = bw == 8 ? 1 : 2;
        Span<int> lanes = stackalloc int[8];
        for (int i = 0; i < bh; i += rows)
        {
            int position = at + i * Cdef.Stride;
            Vector256<int> x = Load(input, position, bw);
            Vector256<int> sum = Vector256<int>.Zero;
            Vector256<int> max = x;
            Vector256<int> min = x;
            for (int k = 0; k < 2; k++)
            {
                if (primary)
                {
                    int offset = Cdef.Direction(dir, k);
                    Vector256<int> p0 = Load(input, position + offset, bw);
                    Vector256<int> p1 = Load(input, position - offset, bw);
                    Vector256<int> tap = k == 0 ? tap0 : tap1;
                    sum += tap * (Constrain(p0 - x, pri, priShift) + Constrain(p1 - x, pri, priShift));
                    if (clip)
                    {
                        max = Vector256.Max(Vector256.Max(max, Visible(p0)), Visible(p1));
                        min = Vector256.Min(Vector256.Min(min, p0), p1);
                    }
                }

                if (secondary)
                {
                    int plus = Cdef.Direction(dir + 2, k);
                    int minus = Cdef.Direction(dir - 2, k);
                    Vector256<int> s0 = Load(input, position + plus, bw);
                    Vector256<int> s1 = Load(input, position - plus, bw);
                    Vector256<int> s2 = Load(input, position + minus, bw);
                    Vector256<int> s3 = Load(input, position - minus, bw);
                    if (clip)
                    {
                        max = Vector256.Max(Vector256.Max(max, Visible(s0)), Visible(s1));
                        max = Vector256.Max(Vector256.Max(max, Visible(s2)), Visible(s3));
                        min = Vector256.Min(Vector256.Min(Vector256.Min(Vector256.Min(min, s0), s1), s2), s3);
                    }

                    Vector256<int> constrained =
                        Constrain(s0 - x, sec, secShift)
                        + Constrain(s1 - x, sec, secShift)
                        + Constrain(s2 - x, sec, secShift)
                        + Constrain(s3 - x, sec, secShift);
                    sum += k == 0 ? constrained + constrained : constrained;
                }
            }

            Vector256<int> y =
                x + Vector256.ShiftRightArithmetic(Vector256.Create(8) + sum + Vector256.ShiftRightArithmetic(sum, 31), 4);
            if (clip)
                y = Vector256.Min(Vector256.Max(y, min), max);
            y.CopyTo(lanes);
            int target = dstOffset + i * dstride;
            for (int l = 0; l < 8; l++)
                dst[target + (bw == 8 ? l : (l >> 2) * dstride + (l & 3))] = (ushort)lanes[l];
        }

        static Vector256<int> Load(ReadOnlySpan<ushort> input, int at, int bw)
        {
            if (bw == 8)
            {
                (Vector128<uint> lo, Vector128<uint> hi) = Vector128.Widen(Vector128.Create(input.Slice(at, 8)));
                return Vector256.Create(lo, hi).AsInt32();
            }
            int next = at + Cdef.Stride;
            return Vector256.Create(
                input[at],
                input[at + 1],
                input[at + 2],
                input[at + 3],
                input[next],
                input[next + 1],
                input[next + 2],
                input[next + 3]
            );
        }

        static Vector256<int> Visible(Vector256<int> sample) =>
            Vector256.AndNot(sample, Vector256.Equals(sample, Vector256.Create((int)Cdef.VeryLarge)));

        static Vector256<int> Constrain(Vector256<int> diff, Vector256<int> threshold, int shift)
        {
            Vector256<int> magnitude = Vector256.Abs(diff);
            Vector256<int> value = Vector256.Min(
                Vector256.Max(threshold - Vector256.ShiftRightArithmetic(magnitude, shift), Vector256<int>.Zero),
                magnitude
            );
            return Vector256.ConditionalSelect(Vector256.LessThan(diff, Vector256<int>.Zero), -value, value);
        }
    }
}
