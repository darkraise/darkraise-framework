// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/strategies/generic/picture-generic.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

internal static partial class HevcEncoderSimd
{
    // The sum of absolute Hadamard coefficients before the shift to 8 bits: (sum + 1) >> 1 for a 4x4 block, else the sum
    // over the 8x8 blocks of (sum + 2) >> 2.
    internal static int Satd(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int size) =>
        HevcSimd.Width switch
        {
            SimdWidth.V256 => SatdV256(a, aStride, b, bStride, size),
            SimdWidth.V128 => SatdV128(a, aStride, b, bStride, size),
            _ => SatdScalar(a, aStride, b, bStride, size),
        };

    internal static int Ssd(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int size) =>
        HevcSimd.Width switch
        {
            SimdWidth.V256 => SsdV256(a, aStride, b, bStride, size),
            SimdWidth.V128 => SsdV128(a, aStride, b, bStride, size),
            _ => SsdScalar(a, aStride, b, bStride, size),
        };

    internal static int SatdScalar(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int size)
    {
        int block = Math.Min(size, 8);
        Span<int> difference = stackalloc int[block * block];
        int total = 0;
        for (int y = 0; y < size; y += block)
        {
            for (int x = 0; x < size; x += block)
            {
                for (int i = 0; i < difference.Length; i++)
                {
                    int row = y + (i / block);
                    int column = x + (i % block);
                    difference[i] = a[(row * aStride) + column] - b[(row * bStride) + column];
                }

                for (int distance = 1; distance < difference.Length; distance <<= 1)
                    HadamardStage(difference, distance);

                int sum = 0;
                foreach (int value in difference)
                    sum += Math.Abs(value);
                total += block == 4 ? (sum + 1) >> 1 : (sum + 2) >> 2;
            }
        }

        return total;
    }

    internal static int SsdScalar(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int size)
    {
        int sum = 0;
        for (int y = 0; y < size; y++)
        {
            ReadOnlySpan<ushort> aRow = a.Slice(y * aStride, size);
            ReadOnlySpan<ushort> bRow = b.Slice(y * bStride, size);
            for (int x = 0; x < aRow.Length; x++)
            {
                int difference = aRow[x] - bRow[x];
                sum += difference * difference;
            }
        }

        return sum;
    }

    private static void HadamardStage(Span<int> values, int distance)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if ((i & distance) != 0)
                continue;
            int upper = values[i];
            int lower = values[i + distance];
            values[i] = upper + lower;
            values[i + distance] = upper - lower;
        }
    }

    // The vector paths leave the last butterfly out, for |x + y| + |x - y| = 2 * max(|x|, |y|): what goes into it is a sum
    // of 32 differences of 10-bit samples, which 16 bits hold and a sum of 64 would not.
    internal static int SatdV128(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int size)
    {
        ref ushort aStart = ref Block(a, aStride, size);
        ref ushort bStart = ref Block(b, bStride, size);
        if (size == 4)
        {
            Vector128<short> top = Rows4(ref aStart, aStride) - Rows4(ref bStart, bStride);
            Vector128<short> bottom =
                Rows4(ref Unsafe.Add(ref aStart, 2 * aStride), aStride) - Rows4(ref Unsafe.Add(ref bStart, 2 * bStride), bStride);
            Vector128<int> sum =
                LargerOfPairs(PairStage(HalfStage(top + bottom))) + LargerOfPairs(PairStage(HalfStage(top - bottom)));
            return (Vector128.Sum(sum) + 1) >> 1;
        }

        int total = 0;
        for (int y = 0; y < size; y += 8)
        {
            for (int x = 0; x < size; x += 8)
            {
                total += Satd8x8V128(
                    ref Unsafe.Add(ref aStart, (y * aStride) + x),
                    aStride,
                    ref Unsafe.Add(ref bStart, (y * bStride) + x),
                    bStride
                );
            }
        }

        return total;
    }

    // Two 8x8 blocks side by side, one in each half.
    internal static int SatdV256(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int size)
    {
        if (size < 16)
            return SatdV128(a, aStride, b, bStride, size);

        ref ushort aStart = ref Block(a, aStride, size);
        ref ushort bStart = ref Block(b, bStride, size);
        int total = 0;
        for (int y = 0; y < size; y += 8)
        {
            for (int x = 0; x < size; x += 16)
            {
                total += Satd8x8V256(
                    ref Unsafe.Add(ref aStart, (y * aStride) + x),
                    aStride,
                    ref Unsafe.Add(ref bStart, (y * bStride) + x),
                    bStride
                );
            }
        }

        return total;
    }

    private static int Satd8x8V128(ref ushort a, int aStride, ref ushort b, int bStride)
    {
        Vector128<short> d0 = DifferenceV128(ref a, 0, ref b, 0);
        Vector128<short> d1 = DifferenceV128(ref a, aStride, ref b, bStride);
        Vector128<short> d2 = DifferenceV128(ref a, 2 * aStride, ref b, 2 * bStride);
        Vector128<short> d3 = DifferenceV128(ref a, 3 * aStride, ref b, 3 * bStride);
        Vector128<short> d4 = DifferenceV128(ref a, 4 * aStride, ref b, 4 * bStride);
        Vector128<short> d5 = DifferenceV128(ref a, 5 * aStride, ref b, 5 * bStride);
        Vector128<short> d6 = DifferenceV128(ref a, 6 * aStride, ref b, 6 * bStride);
        Vector128<short> d7 = DifferenceV128(ref a, 7 * aStride, ref b, 7 * bStride);

        (d0, d4) = (d0 + d4, d0 - d4);
        (d1, d5) = (d1 + d5, d1 - d5);
        (d2, d6) = (d2 + d6, d2 - d6);
        (d3, d7) = (d3 + d7, d3 - d7);

        (d0, d2) = (d0 + d2, d0 - d2);
        (d1, d3) = (d1 + d3, d1 - d3);
        (d4, d6) = (d4 + d6, d4 - d6);
        (d5, d7) = (d5 + d7, d5 - d7);

        (d0, d1) = (d0 + d1, d0 - d1);
        (d2, d3) = (d2 + d3, d2 - d3);
        (d4, d5) = (d4 + d5, d4 - d5);
        (d6, d7) = (d6 + d7, d6 - d7);

        Vector128<int> sum =
            LargerOfPairs(PairStage(HalfStage(d0)))
            + LargerOfPairs(PairStage(HalfStage(d1)))
            + LargerOfPairs(PairStage(HalfStage(d2)))
            + LargerOfPairs(PairStage(HalfStage(d3)))
            + LargerOfPairs(PairStage(HalfStage(d4)))
            + LargerOfPairs(PairStage(HalfStage(d5)))
            + LargerOfPairs(PairStage(HalfStage(d6)))
            + LargerOfPairs(PairStage(HalfStage(d7)));
        return (Vector128.Sum(sum) + 2) >> 2;
    }

    private static int Satd8x8V256(ref ushort a, int aStride, ref ushort b, int bStride)
    {
        Vector256<short> d0 = DifferenceV256(ref a, 0, ref b, 0);
        Vector256<short> d1 = DifferenceV256(ref a, aStride, ref b, bStride);
        Vector256<short> d2 = DifferenceV256(ref a, 2 * aStride, ref b, 2 * bStride);
        Vector256<short> d3 = DifferenceV256(ref a, 3 * aStride, ref b, 3 * bStride);
        Vector256<short> d4 = DifferenceV256(ref a, 4 * aStride, ref b, 4 * bStride);
        Vector256<short> d5 = DifferenceV256(ref a, 5 * aStride, ref b, 5 * bStride);
        Vector256<short> d6 = DifferenceV256(ref a, 6 * aStride, ref b, 6 * bStride);
        Vector256<short> d7 = DifferenceV256(ref a, 7 * aStride, ref b, 7 * bStride);

        (d0, d4) = (d0 + d4, d0 - d4);
        (d1, d5) = (d1 + d5, d1 - d5);
        (d2, d6) = (d2 + d6, d2 - d6);
        (d3, d7) = (d3 + d7, d3 - d7);

        (d0, d2) = (d0 + d2, d0 - d2);
        (d1, d3) = (d1 + d3, d1 - d3);
        (d4, d6) = (d4 + d6, d4 - d6);
        (d5, d7) = (d5 + d7, d5 - d7);

        (d0, d1) = (d0 + d1, d0 - d1);
        (d2, d3) = (d2 + d3, d2 - d3);
        (d4, d5) = (d4 + d5, d4 - d5);
        (d6, d7) = (d6 + d7, d6 - d7);

        Vector256<int> sum =
            LargerOfPairs(PairStage(HalfStage(d0)))
            + LargerOfPairs(PairStage(HalfStage(d1)))
            + LargerOfPairs(PairStage(HalfStage(d2)))
            + LargerOfPairs(PairStage(HalfStage(d3)))
            + LargerOfPairs(PairStage(HalfStage(d4)))
            + LargerOfPairs(PairStage(HalfStage(d5)))
            + LargerOfPairs(PairStage(HalfStage(d6)))
            + LargerOfPairs(PairStage(HalfStage(d7)));
        return ((Vector128.Sum(sum.GetLower()) + 2) >> 2) + ((Vector128.Sum(sum.GetUpper()) + 2) >> 2);
    }

    // The butterfly between the values four apart in every eight, the sums first.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> HalfStage(Vector128<short> v) =>
        Vector128.Shuffle(v.AsInt64(), Vector128.Create(1L, 0)).AsInt16()
        + (v * Vector128.Create(0x0001000100010001, -1L).AsInt16());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> HalfStage(Vector256<short> v) =>
        Vector256.Shuffle(v.AsInt64(), Vector256.Create(1L, 0, 3, 2)).AsInt16()
        + (v * Vector256.Create(0x0001000100010001, -1L, 0x0001000100010001, -1L).AsInt16());

    // The butterfly between the values two apart in every four.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> PairStage(Vector128<short> v) =>
        Vector128.Shuffle(v.AsInt32(), Vector128.Create(1, 0, 3, 2)).AsInt16()
        + (v * Vector128.Create(0x00010001, -1, 0x00010001, -1).AsInt16());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> PairStage(Vector256<short> v) =>
        Vector256.Shuffle(v.AsInt32(), Vector256.Create(1, 0, 3, 2, 5, 4, 7, 6)).AsInt16()
        + (v * Vector256.Create(0x00010001, -1, 0x00010001, -1, 0x00010001, -1, 0x00010001, -1).AsInt16());

    // 2 * max(|x|, |y|) of every two neighbours.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> LargerOfPairs(Vector128<short> v)
    {
        Vector128<int> magnitudes = Vector128.Abs(v).AsInt32();
        Vector128<short> swapped = ((magnitudes << 16) | Vector128.ShiftRightLogical(magnitudes, 16)).AsInt16();
        return SimdOps.MultiplyAddAdjacent(Vector128.Max(magnitudes.AsInt16(), swapped), Vector128<short>.One);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> LargerOfPairs(Vector256<short> v)
    {
        Vector256<int> magnitudes = Vector256.Abs(v).AsInt32();
        Vector256<short> swapped = ((magnitudes << 16) | Vector256.ShiftRightLogical(magnitudes, 16)).AsInt16();
        return SimdOps.MultiplyAddAdjacent(Vector256.Max(magnitudes.AsInt16(), swapped), Vector256<short>.One);
    }

    internal static int SsdV128(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int size)
    {
        ref ushort aStart = ref Block(a, aStride, size);
        ref ushort bStart = ref Block(b, bStride, size);
        if (size == 4)
        {
            Vector128<short> top = Rows4(ref aStart, aStride) - Rows4(ref bStart, bStride);
            Vector128<short> bottom =
                Rows4(ref Unsafe.Add(ref aStart, 2 * aStride), aStride) - Rows4(ref Unsafe.Add(ref bStart, 2 * bStride), bStride);
            return Vector128.Sum(SimdOps.MultiplyAddAdjacent(top, top) + SimdOps.MultiplyAddAdjacent(bottom, bottom));
        }

        Vector128<int> sum = Vector128<int>.Zero;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x += 8)
            {
                Vector128<short> difference = DifferenceV128(ref aStart, (y * aStride) + x, ref bStart, (y * bStride) + x);
                sum += SimdOps.MultiplyAddAdjacent(difference, difference);
            }
        }

        return Vector128.Sum(sum);
    }

    internal static int SsdV256(ReadOnlySpan<ushort> a, int aStride, ReadOnlySpan<ushort> b, int bStride, int size)
    {
        if (size < 16)
            return SsdV128(a, aStride, b, bStride, size);

        ref ushort aStart = ref Block(a, aStride, size);
        ref ushort bStart = ref Block(b, bStride, size);
        Vector256<int> sum = Vector256<int>.Zero;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x += 16)
            {
                Vector256<short> difference = DifferenceV256(ref aStart, (y * aStride) + x, ref bStart, (y * bStride) + x);
                sum += SimdOps.MultiplyAddAdjacent(difference, difference);
            }
        }

        return Vector256.Sum(sum);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> DifferenceV128(ref ushort a, int aOffset, ref ushort b, int bOffset) =>
        (Vector128.LoadUnsafe(ref a, (nuint)aOffset) - Vector128.LoadUnsafe(ref b, (nuint)bOffset)).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> DifferenceV256(ref ushort a, int aOffset, ref ushort b, int bOffset) =>
        (Vector256.LoadUnsafe(ref a, (nuint)aOffset) - Vector256.LoadUnsafe(ref b, (nuint)bOffset)).AsInt16();
}
