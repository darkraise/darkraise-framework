// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/strategies/generic/sao-generic.c, src/sao.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

// What the encoder's SAO decision reads from a block of at most 64x64 samples of at most 10 bits, whose first ones the
// spans start with: how many samples each category or band holds, and the sum of source - reconstruction over them.
internal static class HevcSaoSearchSimd
{
    internal const int Categories = 4;
    internal const int Bands = 32;

    // How many differences of 10-bit samples a 16-bit lane can add up.
    private const int LaneCapacity = 32;

    // The samples that are not on the block's border, by category: 0 below both neighbours, 1 below one and equal to the
    // other, 2 above one and equal to the other, 3 above both. The neighbours lie across samples before and after. Only
    // the bits of mask count, of every sample.
    internal static void EdgeStatistics(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<ushort> reconstruction,
        int stride,
        int width,
        int height,
        int across,
        int mask,
        Span<int> sums,
        Span<int> counts
    )
    {
        int inner = width - 2;
        switch (HevcSimd.Width)
        {
            case SimdWidth.V256 when inner >= Vector256<short>.Count:
                EdgeStatisticsV256(source, reconstruction, stride, width, height, across, mask, sums, counts);
                break;
            case SimdWidth.V256 or SimdWidth.V128 when inner >= Vector128<short>.Count:
                EdgeStatisticsV128(source, reconstruction, stride, width, height, across, mask, sums, counts);
                break;
            default:
                EdgeStatisticsScalar(source, reconstruction, stride, width, height, across, mask, sums, counts);
                break;
        }
    }

    internal static void EdgeStatisticsScalar(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<ushort> reconstruction,
        int stride,
        int width,
        int height,
        int across,
        int mask,
        Span<int> sums,
        Span<int> counts
    )
    {
        // By the sum of the two signs plus 2; the middle one holds the samples no offset applies to.
        Span<int> sumBySign = stackalloc int[5];
        Span<int> countBySign = stackalloc int[5];
        sumBySign.Clear();
        countBySign.Clear();
        for (int y = 1; y < height - 1; y++)
        {
            for (int at = (y * stride) + 1; at < (y * stride) + width - 1; at++)
            {
                int sample = reconstruction[at] & mask;
                int before = reconstruction[at - across] & mask;
                int after = reconstruction[at + across] & mask;
                int sign = 2 + Math.Sign(sample - before) + Math.Sign(sample - after);
                sumBySign[sign] += (source[at] & mask) - sample;
                countBySign[sign]++;
            }
        }

        (sums[0], sums[1], sums[2], sums[3]) = (sumBySign[0], sumBySign[1], sumBySign[3], sumBySign[4]);
        (counts[0], counts[1], counts[2], counts[3]) = (countBySign[0], countBySign[1], countBySign[3], countBySign[4]);
    }

    private static void EdgeStatisticsV128(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<ushort> reconstruction,
        int stride,
        int width,
        int height,
        int across,
        int mask,
        Span<int> sums,
        Span<int> counts
    )
    {
        const int Lanes = 8;
        ref ushort sourceStart = ref Block(source, stride, width, height);
        ref ushort start = ref Block(reconstruction, stride, width, height);
        int inner = width - 2;
        int vectors = (inner + Lanes - 1) / Lanes;
        int rowsAtOnce = LaneCapacity / vectors;

        // A row's last vector ends at its last sample and leaves out the samples the one before it has counted.
        Vector128<short> last = Vector128.GreaterThanOrEqual(
            Vector128<short>.Indices,
            Vector128.Create((short)((vectors * Lanes) - inner))
        );
        var bits = Vector128.Create((ushort)mask);
        Vector128<short> count0 = Vector128<short>.Zero;
        Vector128<short> count1 = Vector128<short>.Zero;
        Vector128<short> count2 = Vector128<short>.Zero;
        Vector128<short> count3 = Vector128<short>.Zero;
        Vector128<int> sum0 = Vector128<int>.Zero;
        Vector128<int> sum1 = Vector128<int>.Zero;
        Vector128<int> sum2 = Vector128<int>.Zero;
        Vector128<int> sum3 = Vector128<int>.Zero;
        for (int y = 1; y < height - 1; )
        {
            Vector128<short> part0 = Vector128<short>.Zero;
            Vector128<short> part1 = Vector128<short>.Zero;
            Vector128<short> part2 = Vector128<short>.Zero;
            Vector128<short> part3 = Vector128<short>.Zero;
            for (int end = Math.Min(y + rowsAtOnce, height - 1); y < end; y++)
            {
                for (int i = 0; i < vectors; i++)
                {
                    bool isLast = i == vectors - 1;
                    int at = (y * stride) + (isLast ? width - 1 - Lanes : 1 + (i * Lanes));
                    Vector128<short> sample = (Vector128.LoadUnsafe(ref start, (nuint)at) & bits).AsInt16();
                    Vector128<short> before = (Vector128.LoadUnsafe(ref start, (nuint)(at - across)) & bits).AsInt16();
                    Vector128<short> after = (Vector128.LoadUnsafe(ref start, (nuint)(at + across)) & bits).AsInt16();
                    Vector128<short> error = (Vector128.LoadUnsafe(ref sourceStart, (nuint)at) & bits).AsInt16() - sample;
                    Vector128<short> sign =
                        Vector128.GreaterThan(before, sample)
                        - Vector128.GreaterThan(sample, before)
                        + Vector128.GreaterThan(after, sample)
                        - Vector128.GreaterThan(sample, after);
                    if (isLast)
                        sign &= last;
                    Vector128<short> is0 = Vector128.Equals(sign, Vector128.Create((short)-2));
                    Vector128<short> is1 = Vector128.Equals(sign, Vector128<short>.AllBitsSet);
                    Vector128<short> is2 = Vector128.Equals(sign, Vector128<short>.One);
                    Vector128<short> is3 = Vector128.Equals(sign, Vector128.Create((short)2));
                    count0 -= is0;
                    count1 -= is1;
                    count2 -= is2;
                    count3 -= is3;
                    part0 += error & is0;
                    part1 += error & is1;
                    part2 += error & is2;
                    part3 += error & is3;
                }
            }

            sum0 += Vector128.WidenLower(part0) + Vector128.WidenUpper(part0);
            sum1 += Vector128.WidenLower(part1) + Vector128.WidenUpper(part1);
            sum2 += Vector128.WidenLower(part2) + Vector128.WidenUpper(part2);
            sum3 += Vector128.WidenLower(part3) + Vector128.WidenUpper(part3);
        }

        (sums[0], sums[1], sums[2], sums[3]) = (
            Vector128.Sum(sum0),
            Vector128.Sum(sum1),
            Vector128.Sum(sum2),
            Vector128.Sum(sum3)
        );
        (counts[0], counts[1], counts[2], counts[3]) = (
            Vector128.Sum(count0),
            Vector128.Sum(count1),
            Vector128.Sum(count2),
            Vector128.Sum(count3)
        );
    }

    private static void EdgeStatisticsV256(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<ushort> reconstruction,
        int stride,
        int width,
        int height,
        int across,
        int mask,
        Span<int> sums,
        Span<int> counts
    )
    {
        const int Lanes = 16;
        ref ushort sourceStart = ref Block(source, stride, width, height);
        ref ushort start = ref Block(reconstruction, stride, width, height);
        int inner = width - 2;
        int vectors = (inner + Lanes - 1) / Lanes;
        int rowsAtOnce = LaneCapacity / vectors;
        Vector256<short> last = Vector256.GreaterThanOrEqual(
            Vector256<short>.Indices,
            Vector256.Create((short)((vectors * Lanes) - inner))
        );
        var bits = Vector256.Create((ushort)mask);
        Vector256<short> count0 = Vector256<short>.Zero;
        Vector256<short> count1 = Vector256<short>.Zero;
        Vector256<short> count2 = Vector256<short>.Zero;
        Vector256<short> count3 = Vector256<short>.Zero;
        Vector256<int> sum0 = Vector256<int>.Zero;
        Vector256<int> sum1 = Vector256<int>.Zero;
        Vector256<int> sum2 = Vector256<int>.Zero;
        Vector256<int> sum3 = Vector256<int>.Zero;
        for (int y = 1; y < height - 1; )
        {
            Vector256<short> part0 = Vector256<short>.Zero;
            Vector256<short> part1 = Vector256<short>.Zero;
            Vector256<short> part2 = Vector256<short>.Zero;
            Vector256<short> part3 = Vector256<short>.Zero;
            for (int end = Math.Min(y + rowsAtOnce, height - 1); y < end; y++)
            {
                for (int i = 0; i < vectors; i++)
                {
                    bool isLast = i == vectors - 1;
                    int at = (y * stride) + (isLast ? width - 1 - Lanes : 1 + (i * Lanes));
                    Vector256<short> sample = (Vector256.LoadUnsafe(ref start, (nuint)at) & bits).AsInt16();
                    Vector256<short> before = (Vector256.LoadUnsafe(ref start, (nuint)(at - across)) & bits).AsInt16();
                    Vector256<short> after = (Vector256.LoadUnsafe(ref start, (nuint)(at + across)) & bits).AsInt16();
                    Vector256<short> error = (Vector256.LoadUnsafe(ref sourceStart, (nuint)at) & bits).AsInt16() - sample;
                    Vector256<short> sign =
                        Vector256.GreaterThan(before, sample)
                        - Vector256.GreaterThan(sample, before)
                        + Vector256.GreaterThan(after, sample)
                        - Vector256.GreaterThan(sample, after);
                    if (isLast)
                        sign &= last;
                    Vector256<short> is0 = Vector256.Equals(sign, Vector256.Create((short)-2));
                    Vector256<short> is1 = Vector256.Equals(sign, Vector256<short>.AllBitsSet);
                    Vector256<short> is2 = Vector256.Equals(sign, Vector256<short>.One);
                    Vector256<short> is3 = Vector256.Equals(sign, Vector256.Create((short)2));
                    count0 -= is0;
                    count1 -= is1;
                    count2 -= is2;
                    count3 -= is3;
                    part0 += error & is0;
                    part1 += error & is1;
                    part2 += error & is2;
                    part3 += error & is3;
                }
            }

            sum0 += Vector256.WidenLower(part0) + Vector256.WidenUpper(part0);
            sum1 += Vector256.WidenLower(part1) + Vector256.WidenUpper(part1);
            sum2 += Vector256.WidenLower(part2) + Vector256.WidenUpper(part2);
            sum3 += Vector256.WidenLower(part3) + Vector256.WidenUpper(part3);
        }

        (sums[0], sums[1], sums[2], sums[3]) = (
            Vector256.Sum(sum0),
            Vector256.Sum(sum1),
            Vector256.Sum(sum2),
            Vector256.Sum(sum3)
        );
        (counts[0], counts[1], counts[2], counts[3]) = (
            Vector256.Sum(count0),
            Vector256.Sum(count1),
            Vector256.Sum(count2),
            Vector256.Sum(count3)
        );
    }

    // All the samples, by the value of their five highest bits.
    internal static void BandStatistics(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<ushort> reconstruction,
        int stride,
        int width,
        int height,
        int bitDepth,
        Span<int> sums,
        Span<int> counts
    )
    {
        sums.Clear();
        counts.Clear();
        int shift = bitDepth - 5;
        for (int y = 0; y < height; y++)
        {
            for (int at = y * stride; at < (y * stride) + width; at++)
            {
                int sample = reconstruction[at];
                int band = sample >> shift;
                sums[band] += source[at] - sample;
                counts[band]++;
            }
        }
    }

    // The block's first sample, once the span is known to hold its last one.
    private static ref ushort Block(ReadOnlySpan<ushort> samples, int stride, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((stride * (height - 1)) + width, samples.Length);
        return ref MemoryMarshal.GetReference(samples);
    }
}
