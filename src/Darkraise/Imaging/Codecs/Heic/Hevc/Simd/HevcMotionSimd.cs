using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

// (a * First + b * Second + Round) >> Shift, plus Offset, kept within BitDepth bits.
internal readonly record struct HevcWeighting(int First, int Second, int Round, int Shift, int Offset, int BitDepth);

// The kernels of 8.5.3.3. The numbers between the filters and the weighting have 16 bits, and their rows have room for a whole
// vector behind the block; a kernel that writes them, or reads samples, uses that room.
internal static class HevcMotionSimd
{
    private const int Lanes = 8;

    // Samples between those of a reference, across (step 1) or down (step stride): shift1 of 8.5.3.3.3.1 is shift.
    internal static void Filter(
        ReadOnlySpan<ushort> from,
        int fromStride,
        int step,
        Span<short> to,
        int toStride,
        int width,
        int height,
        ReadOnlySpan<short> taps,
        int shift
    ) => Filter(MemoryMarshal.Cast<ushort, short>(from), fromStride, step, to, toStride, width, height, taps, shift);

    // The second of two filters, down: shift2 is 6.
    internal static void Filter(
        ReadOnlySpan<short> from,
        int fromStride,
        Span<short> to,
        int toStride,
        int width,
        int height,
        ReadOnlySpan<short> taps
    ) => Filter(from, fromStride, fromStride, to, toStride, width, height, taps, 6);

    private static void Filter(
        ReadOnlySpan<short> from,
        int fromStride,
        int step,
        Span<short> to,
        int toStride,
        int width,
        int height,
        ReadOnlySpan<short> taps,
        int shift
    )
    {
        SimdWidth vectors = HevcSimd.Width;
        if (vectors == SimdWidth.Scalar)
        {
            for (int y = 0; y < height; y++)
            {
                ReadOnlySpan<short> source = from[(y * fromStride)..];
                Span<short> row = to.Slice(y * toStride, width);
                for (int x = 0; x < row.Length; x++)
                {
                    int sum = 0;
                    for (int k = 0; k < taps.Length; k++)
                        sum += taps[k] * source[x + (k * step)];
                    row[x] = (short)(sum >> shift);
                }
            }

            return;
        }

        int whole = WholeVectors(width);
        Check(from.Length, fromStride, whole + ((taps.Length - 1) * step), height);
        Check(to.Length, toStride, whole, height);
        if (vectors == SimdWidth.V256 && whole >= Vector256<short>.Count)
            FilterV256(from, fromStride, step, to, toStride, whole, height, taps, shift);
        else
            FilterV128(from, fromStride, step, to, toStride, whole, height, taps, shift);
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
        int shift
    )
    {
        ReadOnlySpan<int> pairs = MemoryMarshal.Cast<short, int>(taps);
        bool isLong = pairs.Length == 4;
        Vector128<short> pair0 = Vector128.Create(pairs[0]).AsInt16();
        Vector128<short> pair1 = Vector128.Create(pairs[1]).AsInt16();
        Vector128<short> pair2 = isLong ? Vector128.Create(pairs[2]).AsInt16() : default;
        Vector128<short> pair3 = isLong ? Vector128.Create(pairs[3]).AsInt16() : default;
        for (int y = 0; y < height; y++)
        {
            ref short source = ref Unsafe.Add(ref MemoryMarshal.GetReference(from), y * fromStride);
            ref short row = ref Unsafe.Add(ref MemoryMarshal.GetReference(to), y * toStride);
            for (int x = 0; x < width; x += Lanes)
            {
                ref short at = ref Unsafe.Add(ref source, x);
                Vector128<short> a = Vector128.LoadUnsafe(ref at);
                Vector128<short> b = Vector128.LoadUnsafe(ref at, (nuint)step);
                Vector128<short> c = Vector128.LoadUnsafe(ref at, (nuint)(2 * step));
                Vector128<short> d = Vector128.LoadUnsafe(ref at, (nuint)(3 * step));
                Vector128<int> lower =
                    SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(a, b), pair0)
                    + SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(c, d), pair1);
                Vector128<int> upper =
                    SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(a, b), pair0)
                    + SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(c, d), pair1);
                if (isLong)
                {
                    a = Vector128.LoadUnsafe(ref at, (nuint)(4 * step));
                    b = Vector128.LoadUnsafe(ref at, (nuint)(5 * step));
                    c = Vector128.LoadUnsafe(ref at, (nuint)(6 * step));
                    d = Vector128.LoadUnsafe(ref at, (nuint)(7 * step));
                    lower +=
                        SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(a, b), pair2)
                        + SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(c, d), pair3);
                    upper +=
                        SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(a, b), pair2)
                        + SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(c, d), pair3);
                }

                Vector128.NarrowWithSaturation(lower >> shift, upper >> shift).StoreUnsafe(ref Unsafe.Add(ref row, x));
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
        int shift
    )
    {
        ReadOnlySpan<int> pairs = MemoryMarshal.Cast<short, int>(taps);
        bool isLong = pairs.Length == 4;
        Vector256<short> pair0 = Vector256.Create(pairs[0]).AsInt16();
        Vector256<short> pair1 = Vector256.Create(pairs[1]).AsInt16();
        Vector256<short> pair2 = isLong ? Vector256.Create(pairs[2]).AsInt16() : default;
        Vector256<short> pair3 = isLong ? Vector256.Create(pairs[3]).AsInt16() : default;
        for (int y = 0; y < height; y++)
        {
            ref short source = ref Unsafe.Add(ref MemoryMarshal.GetReference(from), y * fromStride);
            ref short row = ref Unsafe.Add(ref MemoryMarshal.GetReference(to), y * toStride);
            for (int x = 0; x < width; x += Vector256<short>.Count)
            {
                // The last ones are done with some before them again.
                x = Math.Min(x, width - Vector256<short>.Count);
                ref short at = ref Unsafe.Add(ref source, x);
                Vector256<short> a = Vector256.LoadUnsafe(ref at);
                Vector256<short> b = Vector256.LoadUnsafe(ref at, (nuint)step);
                Vector256<short> c = Vector256.LoadUnsafe(ref at, (nuint)(2 * step));
                Vector256<short> d = Vector256.LoadUnsafe(ref at, (nuint)(3 * step));
                Vector256<int> lower =
                    SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(a, b), pair0)
                    + SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(c, d), pair1);
                Vector256<int> upper =
                    SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(a, b), pair0)
                    + SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(c, d), pair1);
                if (isLong)
                {
                    a = Vector256.LoadUnsafe(ref at, (nuint)(4 * step));
                    b = Vector256.LoadUnsafe(ref at, (nuint)(5 * step));
                    c = Vector256.LoadUnsafe(ref at, (nuint)(6 * step));
                    d = Vector256.LoadUnsafe(ref at, (nuint)(7 * step));
                    lower +=
                        SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(a, b), pair2)
                        + SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(c, d), pair3);
                    upper +=
                        SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(a, b), pair2)
                        + SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(c, d), pair3);
                }

                SimdOps.NarrowHalves(lower >> shift, upper >> shift).StoreUnsafe(ref Unsafe.Add(ref row, x));
            }
        }
    }

    // Whole samples with 14 bits.
    internal static void Widen(
        ReadOnlySpan<ushort> from,
        int fromStride,
        Span<short> to,
        int toStride,
        int width,
        int height,
        int shift
    )
    {
        SimdWidth vectors = HevcSimd.Width;
        bool isScalar = vectors == SimdWidth.Scalar;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<ushort> source = from.Slice(y * fromStride, width);
            Span<short> row = to.Slice(y * toStride, width);
            int x = 0;
            for (; vectors == SimdWidth.V256 && x <= row.Length - Vector256<short>.Count; x += Vector256<short>.Count)
                (Vector256.Create(source.Slice(x, Vector256<short>.Count)) << shift).AsInt16().CopyTo(row[x..]);
            for (; !isScalar && x <= row.Length - Lanes; x += Lanes)
                (Vector128.Create(source.Slice(x, Lanes)) << shift).AsInt16().CopyTo(row[x..]);
            for (; x < row.Length; x++)
                row[x] = (short)(source[x] << shift);
        }
    }

    // 8.5.3.3.4.2 with one picture.
    internal static void Store(
        ReadOnlySpan<short> from,
        int fromStride,
        Span<ushort> to,
        int toStride,
        int width,
        int height,
        int bitDepth
    )
    {
        int shift = 14 - bitDepth;
        short round = (short)(1 << (shift - 1));
        short highest = (short)((1 << bitDepth) - 1);
        SimdWidth vectors = HevcSimd.Width;
        bool isScalar = vectors == SimdWidth.Scalar;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<short> source = from.Slice(y * fromStride, width);
            Span<ushort> row = to.Slice(y * toStride, width);
            int x = 0;
            for (; vectors == SimdWidth.V256 && x <= row.Length - Vector256<short>.Count; x += Vector256<short>.Count)
            {
                Vector256<short> sum = Vector256.AddSaturate(
                    Vector256.Create(source.Slice(x, Vector256<short>.Count)),
                    Vector256.Create(round)
                );
                Keep(sum >> shift, highest).CopyTo(row[x..]);
            }

            for (; !isScalar && x <= row.Length - Lanes; x += Lanes)
            {
                Vector128<short> sum = Vector128.AddSaturate(Vector128.Create(source.Slice(x, Lanes)), Vector128.Create(round));
                Keep(sum >> shift, highest).CopyTo(row[x..]);
            }

            for (; x < row.Length; x++)
                row[x] = (ushort)Math.Clamp((source[x] + round) >> shift, 0, highest);
        }
    }

    // 8.5.3.3.4.2 with two pictures.
    internal static void Average(
        ReadOnlySpan<short> first,
        ReadOnlySpan<short> second,
        int fromStride,
        Span<ushort> to,
        int toStride,
        int width,
        int height,
        int bitDepth
    )
    {
        int shift = 15 - bitDepth;
        short round = (short)(1 << (shift - 1));
        short highest = (short)((1 << bitDepth) - 1);
        SimdWidth vectors = HevcSimd.Width;
        bool isScalar = vectors == SimdWidth.Scalar;
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<short> a = first.Slice(y * fromStride, width);
            ReadOnlySpan<short> b = second.Slice(y * fromStride, width);
            Span<ushort> row = to.Slice(y * toStride, width);
            int x = 0;
            for (; vectors == SimdWidth.V256 && x <= row.Length - Vector256<short>.Count; x += Vector256<short>.Count)
            {
                Vector256<short> sum = Vector256.AddSaturate(
                    Vector256.AddSaturate(
                        Vector256.Create(a.Slice(x, Vector256<short>.Count)),
                        Vector256.Create(b.Slice(x, Vector256<short>.Count))
                    ),
                    Vector256.Create(round)
                );
                Keep(sum >> shift, highest).CopyTo(row[x..]);
            }

            for (; !isScalar && x <= row.Length - Lanes; x += Lanes)
            {
                // A sum that does not fit is above every sample, or below 0.
                Vector128<short> sum = Vector128.AddSaturate(
                    Vector128.AddSaturate(Vector128.Create(a.Slice(x, Lanes)), Vector128.Create(b.Slice(x, Lanes))),
                    Vector128.Create(round)
                );
                Keep(sum >> shift, highest).CopyTo(row[x..]);
            }

            for (; x < row.Length; x++)
                row[x] = (ushort)Math.Clamp((a[x] + b[x] + round) >> shift, 0, highest);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Keep(Vector128<short> samples, short highest) =>
        Vector128.Min(Vector128.Max(samples, Vector128<short>.Zero), Vector128.Create(highest)).AsUInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ushort> Keep(Vector256<short> samples, short highest) =>
        Vector256.Min(Vector256.Max(samples, Vector256<short>.Zero), Vector256.Create(highest)).AsUInt16();

    // 8.5.3.3.4.3.
    internal static void Weigh(
        ReadOnlySpan<short> first,
        ReadOnlySpan<short> second,
        int fromStride,
        Span<ushort> to,
        int toStride,
        int width,
        int height,
        HevcWeighting weighting
    )
    {
        int highest = (1 << weighting.BitDepth) - 1;
        bool isScalar = HevcSimd.Width == SimdWidth.Scalar;
        Vector128<short> pair = Vector128.Create((weighting.First & 0xFFFF) | (weighting.Second << 16)).AsInt16();
        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<short> a = first.Slice(y * fromStride, width);
            ReadOnlySpan<short> b = second.Slice(y * fromStride, width);
            Span<ushort> row = to.Slice(y * toStride, width);
            int x = 0;
            for (; !isScalar && x <= row.Length - Lanes; x += Lanes)
            {
                Vector128<short> left = Vector128.Create(a.Slice(x, Lanes));
                Vector128<short> right = Vector128.Create(b.Slice(x, Lanes));
                Vector128<int> lower = Weigh(SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(left, right), pair), weighting);
                Vector128<int> upper = Weigh(SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(left, right), pair), weighting);
                Keep(Vector128.NarrowWithSaturation(lower, upper), (short)highest).CopyTo(row[x..]);
            }

            for (; x < row.Length; x++)
            {
                int sum = (a[x] * weighting.First) + (b[x] * weighting.Second) + weighting.Round;
                row[x] = (ushort)Math.Clamp((sum >> weighting.Shift) + weighting.Offset, 0, highest);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Weigh(Vector128<int> sums, HevcWeighting weighting) =>
        ((sums + Vector128.Create(weighting.Round)) >> weighting.Shift) + Vector128.Create(weighting.Offset);

    private static int WholeVectors(int width) => (width + Lanes - 1) & -Lanes;

    // The last row has to have all that a kernel reads or writes.
    private static void Check(int length, int stride, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(((long)(height - 1) * stride) + width, length);
    }
}
