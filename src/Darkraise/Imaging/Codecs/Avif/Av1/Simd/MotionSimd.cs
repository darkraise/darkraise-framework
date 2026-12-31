// Origin: https://code.videolan.org/videolan/dav1d/-/tree/1.5.1 src/mc_tmpl.c
// Version: dav1d 1.5.1, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Simd;

// How a sum becomes a sample: rounded, shifted and kept within bounds.
internal readonly record struct Rounding(int Round, int Shift, int Low, int High);

// The kernels of motion compensation. Samples and the numbers between two filters are both 16 bits wide, so one filter
// serves both.
internal static class MotionSimd
{
    // The numbers a filter takes together.
    private const int Taps = 8;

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
        // Many filters begin and end with zeros.
        int first = 0;
        int count = taps.Length;
        while (count > 2 && taps[first] == 0 && taps[first + count - 1] == 0)
        {
            first++;
            count -= 2;
        }

        taps = taps.Slice(first, count);
        from = from[(first * step)..];
        SimdWidth vectors = Av1Simd.Width;
        if (vectors == SimdWidth.Scalar || width < 4 || (count & 1) != 0)
        {
            FilterScalar(from, fromStride, step, to, toStride, width, height, taps, rounding);
            return;
        }

        if (height <= 0)
            return;
        ArgumentOutOfRangeException.ThrowIfGreaterThan((long)(height - 1) * fromStride + (count - 1) * step + width, from.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((long)(height - 1) * toStride + width, to.Length);
        if (vectors == SimdWidth.V256 && width >= Vector256<short>.Count)
            FilterV256(from, fromStride, step, to, toStride, width, height, taps, rounding);
        else
            FilterV128(from, fromStride, step, to, toStride, width, height, taps, rounding);
    }

    private static void FilterScalar(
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

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void FilterV128(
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
        ReadOnlySpan<int> pairs = MemoryMarshal.Cast<short, int>(taps);
        var limits = new LimitsV128(rounding);
        for (int y = 0; y < height; y++)
        {
            ref short source = ref Unsafe.Add(ref MemoryMarshal.GetReference(from), y * fromStride);
            ref short row = ref Unsafe.Add(ref MemoryMarshal.GetReference(to), y * toStride);
            for (int x = 0; x < width; )
            {
                // The last ones are done with some before them again.
                bool isHalf = width < Vector128<short>.Count;
                if (!isHalf)
                    x = Math.Min(x, width - Vector128<short>.Count);
                Vector128<int> lower = limits.Round;
                Vector128<int> upper = lower;
                ref short at = ref Unsafe.Add(ref source, x);
                for (int k = 0; k < pairs.Length; k++)
                {
                    Vector128<short> a = Load(ref at, isHalf);
                    Vector128<short> b = Load(ref Unsafe.Add(ref at, step), isHalf);
                    Vector128<short> pair = Vector128.Create(pairs[k]).AsInt16();
                    lower += SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(a, b), pair);
                    upper += SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(a, b), pair);
                    at = ref Unsafe.Add(ref at, 2 * step);
                }

                Store(limits.Finish(lower, upper), ref Unsafe.Add(ref row, x), isHalf);
                x += isHalf ? 4 : Vector128<short>.Count;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void FilterV256(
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
        ReadOnlySpan<int> pairs = MemoryMarshal.Cast<short, int>(taps);
        var limits = new LimitsV256(rounding);
        for (int y = 0; y < height; y++)
        {
            ref short source = ref Unsafe.Add(ref MemoryMarshal.GetReference(from), y * fromStride);
            ref short row = ref Unsafe.Add(ref MemoryMarshal.GetReference(to), y * toStride);
            for (int x = 0; x < width; x += Vector256<short>.Count)
            {
                x = Math.Min(x, width - Vector256<short>.Count);
                Vector256<int> lower = limits.Round;
                Vector256<int> upper = lower;
                ref short at = ref Unsafe.Add(ref source, x);
                for (int k = 0; k < pairs.Length; k++)
                {
                    Vector256<short> a = Vector256.LoadUnsafe(ref at);
                    Vector256<short> b = Vector256.LoadUnsafe(ref at, (nuint)step);
                    Vector256<short> pair = Vector256.Create(pairs[k]).AsInt16();
                    lower += SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(a, b), pair);
                    upper += SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(a, b), pair);
                    at = ref Unsafe.Add(ref at, 2 * step);
                }

                limits.Finish(lower, upper).StoreUnsafe(ref Unsafe.Add(ref row, x));
            }
        }
    }

    // Eight numbers times eight taps.
    internal static int Sum(ReadOnlySpan<short> samples, ReadOnlySpan<short> taps)
    {
        int sum = 0;
        for (int i = 0; i < Taps; i++)
            sum += samples[i] * taps[i];
        return sum;
    }

    // Eight numbers, each from the eight samples from its place on by the filter of its own.
    internal static void WarpAcross(ReadOnlySpan<short> samples, ReadOnlySpan<short> filters, Span<short> to, int shift)
    {
        int round = 1 << shift >> 1;
        if (Av1Simd.Width == SimdWidth.Scalar)
        {
            for (int i = 0; i < Taps; i++)
                to[i] = (short)((Sum(samples[i..], filters[(i * Taps)..]) + round) >> shift);
            return;
        }

        WarpAcrossV128(samples, filters, to, round, shift);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void WarpAcrossV128(
        ReadOnlySpan<short> samples,
        ReadOnlySpan<short> filters,
        Span<short> to,
        int round,
        int shift
    )
    {
        for (int i = 0; i < Taps; i++)
        {
            Vector128<int> sums = SimdOps.MultiplyAddAdjacent(
                Vector128.Create(samples.Slice(i, Taps)),
                Vector128.Create(filters.Slice(i * Taps, Taps))
            );
            to[i] = (short)((Vector128.Sum(sums) + round) >> shift);
        }
    }

    // Eight samples, each from the eight numbers below one another in its column by the filter of its own.
    internal static void WarpDown(ReadOnlySpan<short> rows, ReadOnlySpan<short> filters, Span<short> to, Rounding rounding)
    {
        if (Av1Simd.Width == SimdWidth.Scalar)
        {
            for (int i = 0; i < Taps; i++)
            {
                int sum = rounding.Round;
                for (int k = 0; k < Taps; k++)
                    sum += rows[k * Taps + i] * filters[i * Taps + k];
                to[i] = (short)Math.Clamp(sum >> rounding.Shift, rounding.Low, rounding.High);
            }

            return;
        }

        WarpDownV128(rows, filters, to, rounding);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void WarpDownV128(ReadOnlySpan<short> rows, ReadOnlySpan<short> filters, Span<short> to, Rounding rounding)
    {
        ReadOnlySpan<int> pairs = MemoryMarshal.Cast<short, int>(filters)[..(Taps * Taps / 2)];
        var limits = new LimitsV128(rounding);
        Vector128<int> lower = limits.Round;
        Vector128<int> upper = lower;
        for (int k = 0; k < Taps / 2; k++)
        {
            Vector128<short> a = Vector128.Create(rows.Slice(2 * k * Taps, Taps));
            Vector128<short> b = Vector128.Create(rows.Slice((2 * k + 1) * Taps, Taps));
            Vector128<int> first = Vector128.Create(pairs[k], pairs[k + 4], pairs[k + 8], pairs[k + 12]);
            Vector128<int> second = Vector128.Create(pairs[k + 16], pairs[k + 20], pairs[k + 24], pairs[k + 28]);
            lower += SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(a, b), first.AsInt16());
            upper += SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(a, b), second.AsInt16());
        }

        limits.Finish(lower, upper).CopyTo(to);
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
        SimdWidth vectors = Av1Simd.Width;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<short> a = first.Slice(y * width, width);
            ReadOnlySpan<short> b = second.Slice(y * width, width);
            Span<short> row = to.Slice(y * toStride, width);
            if (vectors == SimdWidth.V256 && width >= Vector256<short>.Count)
            {
                MixV256(a, b, row, share, all, rounding);
                continue;
            }

            if (vectors != SimdWidth.Scalar && width >= Vector128<short>.Count)
            {
                MixV128(a, b, row, share, all, rounding);
                continue;
            }

            for (int x = 0; x < row.Length; x++)
            {
                int sum = a[x] * share + b[x] * (all - share) + rounding.Round;
                row[x] = (short)Math.Clamp(sum >> rounding.Shift, rounding.Low, rounding.High);
            }
        }
    }

    // The sides of blocks are powers of two, so that vectors divide a row.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void MixV128(
        ReadOnlySpan<short> a,
        ReadOnlySpan<short> b,
        Span<short> row,
        int share,
        int all,
        Rounding rounding
    )
    {
        Vector128<short> shares = Vector128.Create(share | (all - share) << 16).AsInt16();
        var limits = new LimitsV128(rounding);
        for (int x = 0; x < row.Length; x += Vector128<short>.Count)
        {
            Vector128<short> one = Vector128.Create(a[x..]);
            Vector128<short> other = Vector128.Create(b[x..]);
            limits
                .Finish(
                    limits.Round + SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(one, other), shares),
                    limits.Round + SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(one, other), shares)
                )
                .CopyTo(row[x..]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void MixV256(
        ReadOnlySpan<short> a,
        ReadOnlySpan<short> b,
        Span<short> row,
        int share,
        int all,
        Rounding rounding
    )
    {
        Vector256<short> shares = Vector256.Create(share | (all - share) << 16).AsInt16();
        var limits = new LimitsV256(rounding);
        for (int x = 0; x < row.Length; x += Vector256<short>.Count)
        {
            Vector256<short> one = Vector256.Create(a[x..]);
            Vector256<short> other = Vector256.Create(b[x..]);
            limits
                .Finish(
                    limits.Round + SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(one, other), shares),
                    limits.Round + SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(one, other), shares)
                )
                .CopyTo(row[x..]);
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
        bool isScalar = Av1Simd.Width == SimdWidth.Scalar || width < Vector128<short>.Count;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<short> a = first.Slice(y * width, width);
            ReadOnlySpan<short> b = second.Slice(y * width, width);
            ReadOnlySpan<byte> m = mask.Slice(y * width, width);
            Span<short> row = to.Slice(y * toStride, width);
            if (!isScalar)
            {
                MaskV128(a, b, m, row, rounding);
                continue;
            }

            for (int x = 0; x < row.Length; x++)
            {
                int sum = a[x] * m[x] + b[x] * (64 - m[x]) + rounding.Round;
                row[x] = (short)Math.Clamp(sum >> rounding.Shift, rounding.Low, rounding.High);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void MaskV128(
        ReadOnlySpan<short> a,
        ReadOnlySpan<short> b,
        ReadOnlySpan<byte> mask,
        Span<short> row,
        Rounding rounding
    )
    {
        Vector128<short> all = Vector128.Create((short)64);
        var limits = new LimitsV128(rounding);
        for (int x = 0; x < row.Length; x += Vector128<short>.Count)
        {
            Vector128<short> one = Vector128.Create(a[x..]);
            Vector128<short> other = Vector128.Create(b[x..]);
            Vector128<short> share = Vector128
                .WidenLower(Vector128.CreateScalar(MemoryMarshal.Read<ulong>(mask[x..])).AsByte())
                .AsInt16();
            Vector128<short> rest = all - share;
            limits
                .Finish(
                    limits.Round + SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(one, other), SimdOps.ZipLower(share, rest)),
                    limits.Round + SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(one, other), SimdOps.ZipUpper(share, rest))
                )
                .CopyTo(row[x..]);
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Load(ref short from, bool isHalf) =>
        isHalf
            ? Vector128.CreateScalar(Unsafe.ReadUnaligned<long>(ref Unsafe.As<short, byte>(ref from))).AsInt16()
            : Vector128.LoadUnsafe(ref from);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store(Vector128<short> numbers, ref short to, bool isHalf)
    {
        if (isHalf)
            Unsafe.WriteUnaligned(ref Unsafe.As<short, byte>(ref to), numbers.AsInt64().ToScalar());
        else
            numbers.StoreUnsafe(ref to);
    }

    // A rounding for vectors of sums.
    private readonly struct LimitsV128(Rounding rounding)
    {
        private readonly Vector128<short> _low = Vector128.Create((short)rounding.Low);
        private readonly Vector128<short> _high = Vector128.Create((short)rounding.High);
        private readonly int _shift = rounding.Shift;

        internal readonly Vector128<int> Round = Vector128.Create(rounding.Round);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector128<short> Finish(Vector128<int> lower, Vector128<int> upper) =>
            Vector128.Min(Vector128.Max(Vector128.NarrowWithSaturation(lower >> _shift, upper >> _shift), _low), _high);
    }

    // The same for sums whose halves are by turns in the lower and the upper vector.
    private readonly struct LimitsV256(Rounding rounding)
    {
        private readonly Vector256<short> _low = Vector256.Create((short)rounding.Low);
        private readonly Vector256<short> _high = Vector256.Create((short)rounding.High);
        private readonly int _shift = rounding.Shift;

        internal readonly Vector256<int> Round = Vector256.Create(rounding.Round);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Vector256<short> Finish(Vector256<int> lower, Vector256<int> upper) =>
            Vector256.Min(Vector256.Max(SimdOps.NarrowHalves(lower >> _shift, upper >> _shift), _low), _high);
    }
}
