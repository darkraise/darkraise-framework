// Origin: https://code.videolan.org/videolan/dav1d/-/tree/1.5.1 src/mc_tmpl.c
// Version: dav1d 1.5.1, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.Avif.Av1.Simd;

// How a sum becomes a sample: rounded, shifted and kept within bounds.
internal readonly record struct Rounding(int Round, int Shift, int Low, int High);

// The kernels of motion compensation. Samples and the numbers between two filters are both 16 bits wide, so one filter
// serves both.
internal static class MotionSimd
{
    // Each number is the sum of eight, step apart, from the one at its place on, times the taps.
    internal static void Filter(
        ReadOnlySpan<short> from,
        int fromStride,
        int step,
        Span<short> to,
        int toStride,
        int width,
        int height,
        ReadOnlySpan<short> taps,
        Rounding rounding
    )
    {
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<short> source = from[(y * fromStride)..];
            Span<short> row = to.Slice(y * toStride, width);
            for (int x = 0; x < row.Length; x++)
            {
                int sum = rounding.Round;
                for (int k = 0; k < taps.Length; k++)
                    sum += taps[k] * source[x + k * step];
                row[x] = (short)Math.Clamp(sum >> rounding.Shift, rounding.Low, rounding.High);
            }
        }
    }

    // Two predictions put together, the first with share of all.
    internal static void Mix(
        ReadOnlySpan<short> first,
        ReadOnlySpan<short> second,
        Span<short> to,
        int toStride,
        int width,
        int height,
        int share,
        int all,
        Rounding rounding
    )
    {
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<short> a = first.Slice(y * width, width);
            ReadOnlySpan<short> b = second.Slice(y * width, width);
            Span<short> row = to.Slice(y * toStride, width);
            for (int x = 0; x < row.Length; x++)
            {
                int sum = a[x] * share + b[x] * (all - share) + rounding.Round;
                row[x] = (short)Math.Clamp(sum >> rounding.Shift, rounding.Low, rounding.High);
            }
        }
    }

    // Two predictions put together, the first with as many 64ths as the mask says.
    internal static void Mask(
        ReadOnlySpan<short> first,
        ReadOnlySpan<short> second,
        ReadOnlySpan<byte> mask,
        Span<short> to,
        int toStride,
        int width,
        int height,
        Rounding rounding
    )
    {
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<short> a = first.Slice(y * width, width);
            ReadOnlySpan<short> b = second.Slice(y * width, width);
            ReadOnlySpan<byte> m = mask.Slice(y * width, width);
            Span<short> row = to.Slice(y * toStride, width);
            for (int x = 0; x < row.Length; x++)
            {
                int sum = a[x] * m[x] + b[x] * (64 - m[x]) + rounding.Round;
                row[x] = (short)Math.Clamp(sum >> rounding.Shift, rounding.Low, rounding.High);
            }
        }
    }

    // The mask of two predictions by how much they differ: from 38 for equal ones up to 64.
    internal static void Difference(ReadOnlySpan<short> first, ReadOnlySpan<short> second, Span<byte> mask, int shift)
    {
        int round = 1 << (shift - 5);
        for (int i = 0; i < mask.Length; i++)
            mask[i] = (byte)Math.Min(38 + ((Math.Abs(first[i] - second[i]) + round) >> shift), 64);
    }

    // Samples mixed with others, of which they get as many 64ths as the mask says.
    internal static void Blend(Span<ushort> samples, ReadOnlySpan<ushort> others, ReadOnlySpan<byte> mask)
    {
        for (int i = 0; i < mask.Length; i++)
            samples[i] = (ushort)((samples[i] * (64 - mask[i]) + others[i] * mask[i] + 32) >> 6);
    }
}
