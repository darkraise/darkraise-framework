using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Video.Encoders;

/// <summary>Tells how much samples differ, for samples of up to 10 bits and blocks of 4 to 64 samples across.</summary>
/// <remarks>Where a processor has no vectors of 256 bits, the runtime takes two of 128.</remarks>
internal static class SampleMatch
{
    /// <summary>Sums the differences, of any multiple of 4 samples across.</summary>
    internal static int Differences(
        ReadOnlySpan<ushort> a,
        int strideA,
        ReadOnlySpan<ushort> b,
        int strideB,
        int width,
        int height
    )
    {
        Check(a.Length, strideA, width, height);
        Check(b.Length, strideB, width, height);
        ref ushort first = ref MemoryMarshal.GetReference(a),
            second = ref MemoryMarshal.GetReference(b);
        Vector256<int> sum = default;
        Vector128<int> rest = default;
        for (int row = 0; row < height; row++)
        {
            int i = 0;
            for (; i + 16 <= width; i += 16)
            {
                Vector256<ushort> x = Vector256.LoadUnsafe(ref first, (nuint)i),
                    y = Vector256.LoadUnsafe(ref second, (nuint)i);
                Vector256<short> apart = (Vector256.Max(x, y) - Vector256.Min(x, y)).AsInt16();
                sum += SimdOps.MultiplyAddAdjacent(apart, Vector256<short>.One);
            }

            if ((width & 8) != 0)
            {
                rest += DifferencesOfRow(ref Unsafe.Add(ref first, i), ref Unsafe.Add(ref second, i), 8);
                i += 8;
            }

            if ((width & 4) != 0)
                rest += DifferencesOfRow(ref Unsafe.Add(ref first, i), ref Unsafe.Add(ref second, i), 4);
            first = ref Unsafe.Add(ref first, strideA);
            second = ref Unsafe.Add(ref second, strideB);
        }

        return Vector256.Sum(sum) + Vector128.Sum(rest);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> DifferencesOfRow(ref ushort a, ref ushort b, int width)
    {
        Vector128<ushort> x = LoadRow(ref a, width),
            y = LoadRow(ref b, width);
        return SimdOps.MultiplyAddAdjacent((Vector128.Max(x, y) - Vector128.Min(x, y)).AsInt16(), Vector128<short>.One);
    }

    /// <summary>Sums the squares of the differences, of a block of at most 64 rows and 4, 8 or a multiple of 16 samples across.</summary>
    internal static long Squares(ReadOnlySpan<ushort> a, int strideA, ReadOnlySpan<ushort> b, int strideB, int width, int height)
    {
        Check(a.Length, strideA, width, height);
        Check(b.Length, strideB, width, height);
        ref ushort first = ref MemoryMarshal.GetReference(a),
            second = ref MemoryMarshal.GetReference(b);
        if (width >= 16)
        {
            Vector256<int> sum = default;
            for (int row = 0; row < height; row++)
            {
                for (int i = 0; i < width; i += 16)
                {
                    Vector256<short> apart = (
                        Vector256.LoadUnsafe(ref first, (nuint)i) - Vector256.LoadUnsafe(ref second, (nuint)i)
                    ).AsInt16();
                    sum += SimdOps.MultiplyAddAdjacent(apart, apart);
                }

                first = ref Unsafe.Add(ref first, strideA);
                second = ref Unsafe.Add(ref second, strideB);
            }

            (Vector256<long> lower, Vector256<long> upper) = Vector256.Widen(sum);
            return Vector256.Sum(lower + upper);
        }

        Vector128<int> small = default;
        for (int row = 0; row < height; row++)
        {
            Vector128<short> apart = (LoadRow(ref first, width) - LoadRow(ref second, width)).AsInt16();
            small += SimdOps.MultiplyAddAdjacent(apart, apart);
            first = ref Unsafe.Add(ref first, strideA);
            second = ref Unsafe.Add(ref second, strideB);
        }

        (Vector128<long> low, Vector128<long> high) = Vector128.Widen(small);
        return Vector128.Sum(low + high);
    }

    /// <summary>Writes the differences, of 4, 8 or a multiple of 16 samples across.</summary>
    internal static void Subtract(
        ReadOnlySpan<ushort> a,
        int strideA,
        ReadOnlySpan<ushort> b,
        int strideB,
        Span<short> to,
        int stride,
        int width,
        int height
    )
    {
        Check(a.Length, strideA, width, height);
        Check(b.Length, strideB, width, height);
        Check(to.Length, stride, width, height);
        ref ushort first = ref MemoryMarshal.GetReference(a),
            second = ref MemoryMarshal.GetReference(b);
        ref short target = ref MemoryMarshal.GetReference(to);
        for (int row = 0; row < height; row++)
        {
            if (width == 4)
            {
                Vector128<ushort> apart = LoadRow(ref first, 4) - LoadRow(ref second, 4);
                Unsafe.WriteUnaligned(ref Unsafe.As<short, byte>(ref target), apart.AsUInt64().ToScalar());
            }
            else if (width == 8)
            {
                (Vector128.LoadUnsafe(ref first) - Vector128.LoadUnsafe(ref second)).AsInt16().StoreUnsafe(ref target);
            }
            else
            {
                for (nuint i = 0; i < (nuint)width; i += 16)
                    (Vector256.LoadUnsafe(ref first, i) - Vector256.LoadUnsafe(ref second, i))
                        .AsInt16()
                        .StoreUnsafe(ref target, i);
            }

            first = ref Unsafe.Add(ref first, strideA);
            second = ref Unsafe.Add(ref second, strideB);
            target = ref Unsafe.Add(ref target, stride);
        }
    }

    /// <summary>
    /// Sums how much of every pattern of 8 x 8 samples, or of 4 x 4 for narrow blocks, is in the differences, which tells better
    /// than the differences themselves what they cost.
    /// </summary>
    internal static int Patterns(ReadOnlySpan<ushort> a, int strideA, ReadOnlySpan<ushort> b, int strideB, int width, int height)
    {
        Check(a.Length, strideA, width, height);
        Check(b.Length, strideB, width, height);
        ref ushort first = ref MemoryMarshal.GetReference(a),
            second = ref MemoryMarshal.GetReference(b);
        long sum = 0;
        if (((width | height) & 7) != 0)
        {
            for (int row = 0; row < height; row += 4)
            {
                for (int i = 0; i < width; i += 4)
                    sum += PatternsOf4(
                        ref Unsafe.Add(ref first, row * strideA + i),
                        strideA,
                        ref Unsafe.Add(ref second, row * strideB + i),
                        strideB
                    );
            }

            return (int)sum;
        }

        for (int row = 0; row < height; row += 8)
        {
            ref ushort x = ref Unsafe.Add(ref first, row * strideA),
                y = ref Unsafe.Add(ref second, row * strideB);
            int i = 0;
            for (; SimdSupport.Detected == SimdWidth.V256 && i + 16 <= width; i += 16)
                sum += PatternsOf16(ref Unsafe.Add(ref x, i), strideA, ref Unsafe.Add(ref y, i), strideB);
            for (; i < width; i += 8)
                sum += PatternsOf8(ref Unsafe.Add(ref x, i), strideA, ref Unsafe.Add(ref y, i), strideB);
        }

        return (int)sum;
    }

    // The sums are 8 times those of patterns of length 1. The last step takes the larger of two, which is half of what |a + b| and
    // |a - b| are together, so that nothing passes 16 bits.
    private static int PatternsOf8(ref ushort a, int strideA, ref ushort b, int strideB)
    {
        Vector128<short> v0 = RowV128(ref a, ref b, 0, strideA, strideB),
            v1 = RowV128(ref a, ref b, 1, strideA, strideB),
            v2 = RowV128(ref a, ref b, 2, strideA, strideB),
            v3 = RowV128(ref a, ref b, 3, strideA, strideB),
            v4 = RowV128(ref a, ref b, 4, strideA, strideB),
            v5 = RowV128(ref a, ref b, 5, strideA, strideB),
            v6 = RowV128(ref a, ref b, 6, strideA, strideB),
            v7 = RowV128(ref a, ref b, 7, strideA, strideB);
        (v0, v4) = (v0 + v4, v0 - v4);
        (v1, v5) = (v1 + v5, v1 - v5);
        (v2, v6) = (v2 + v6, v2 - v6);
        (v3, v7) = (v3 + v7, v3 - v7);
        (v0, v2) = (v0 + v2, v0 - v2);
        (v1, v3) = (v1 + v3, v1 - v3);
        (v4, v6) = (v4 + v6, v4 - v6);
        (v5, v7) = (v5 + v7, v5 - v7);
        (v0, v1) = (v0 + v1, v0 - v1);
        (v2, v3) = (v2 + v3, v2 - v3);
        (v4, v5) = (v4 + v5, v4 - v5);
        (v6, v7) = (v6 + v7, v6 - v7);
        // Putting rows together by turns three times exchanges rows and columns; each time is followed by a step.
        (v0, v4) = Turn(v0, v4);
        (v1, v5) = Turn(v1, v5);
        (v2, v6) = Turn(v2, v6);
        (v3, v7) = Turn(v3, v7);
        (v0, v2) = Turn(v0, v2);
        (v1, v3) = Turn(v1, v3);
        (v4, v6) = Turn(v4, v6);
        (v5, v7) = Turn(v5, v7);
        Vector128<int> sum = Last(v0, v1) + Last(v2, v3) + Last(v4, v5) + Last(v6, v7);
        return Vector128.Sum(sum) + 2 >> 2;

        static (Vector128<short>, Vector128<short>) Turn(Vector128<short> a, Vector128<short> b)
        {
            Vector128<short> lower = SimdOps.ZipLower(a, b),
                upper = SimdOps.ZipUpper(a, b);
            return (lower + upper, lower - upper);
        }

        static Vector128<int> Last(Vector128<short> a, Vector128<short> b)
        {
            Vector128<short> lower = Vector128.Abs(SimdOps.ZipLower(a, b)),
                upper = Vector128.Abs(SimdOps.ZipUpper(a, b));
            return SimdOps.MultiplyAddAdjacent(Vector128.Max(lower, upper), Vector128<short>.One);
        }
    }

    // Two blocks beside one another.
    private static int PatternsOf16(ref ushort a, int strideA, ref ushort b, int strideB)
    {
        Vector256<short> v0 = RowV256(ref a, ref b, 0, strideA, strideB),
            v1 = RowV256(ref a, ref b, 1, strideA, strideB),
            v2 = RowV256(ref a, ref b, 2, strideA, strideB),
            v3 = RowV256(ref a, ref b, 3, strideA, strideB),
            v4 = RowV256(ref a, ref b, 4, strideA, strideB),
            v5 = RowV256(ref a, ref b, 5, strideA, strideB),
            v6 = RowV256(ref a, ref b, 6, strideA, strideB),
            v7 = RowV256(ref a, ref b, 7, strideA, strideB);
        (v0, v4) = (v0 + v4, v0 - v4);
        (v1, v5) = (v1 + v5, v1 - v5);
        (v2, v6) = (v2 + v6, v2 - v6);
        (v3, v7) = (v3 + v7, v3 - v7);
        (v0, v2) = (v0 + v2, v0 - v2);
        (v1, v3) = (v1 + v3, v1 - v3);
        (v4, v6) = (v4 + v6, v4 - v6);
        (v5, v7) = (v5 + v7, v5 - v7);
        (v0, v1) = (v0 + v1, v0 - v1);
        (v2, v3) = (v2 + v3, v2 - v3);
        (v4, v5) = (v4 + v5, v4 - v5);
        (v6, v7) = (v6 + v7, v6 - v7);
        // Putting rows together by turns three times exchanges rows and columns; each time is followed by a step.
        (v0, v4) = Turn(v0, v4);
        (v1, v5) = Turn(v1, v5);
        (v2, v6) = Turn(v2, v6);
        (v3, v7) = Turn(v3, v7);
        (v0, v2) = Turn(v0, v2);
        (v1, v3) = Turn(v1, v3);
        (v4, v6) = Turn(v4, v6);
        (v5, v7) = Turn(v5, v7);
        Vector256<int> sum = Last(v0, v1) + Last(v2, v3) + Last(v4, v5) + Last(v6, v7);
        // Each of both blocks is rounded by itself.
        return (Vector128.Sum(sum.GetLower()) + 2 >> 2) + (Vector128.Sum(sum.GetUpper()) + 2 >> 2);

        static (Vector256<short>, Vector256<short>) Turn(Vector256<short> a, Vector256<short> b)
        {
            Vector256<short> lower = SimdOps.ZipLower(a, b),
                upper = SimdOps.ZipUpper(a, b);
            return (lower + upper, lower - upper);
        }

        static Vector256<int> Last(Vector256<short> a, Vector256<short> b)
        {
            Vector256<short> lower = Vector256.Abs(SimdOps.ZipLower(a, b)),
                upper = Vector256.Abs(SimdOps.ZipUpper(a, b));
            return SimdOps.MultiplyAddAdjacent(Vector256.Max(lower, upper), Vector256<short>.One);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> RowV256(ref ushort a, ref ushort b, int row, int strideA, int strideB) =>
        (Vector256.LoadUnsafe(ref a, (nuint)(row * strideA)) - Vector256.LoadUnsafe(ref b, (nuint)(row * strideB))).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> RowV128(ref ushort a, ref ushort b, int row, int strideA, int strideB) =>
        (Vector128.LoadUnsafe(ref a, (nuint)(row * strideA)) - Vector128.LoadUnsafe(ref b, (nuint)(row * strideB))).AsInt16();

    private static int PatternsOf4(ref ushort a, int strideA, ref ushort b, int strideB)
    {
        // Rows 0 and 1 in one vector, 2 and 3 in the other.
        Vector128<short> upper = TwoRows(ref a, strideA, ref b, strideB),
            lower = TwoRows(ref Unsafe.Add(ref a, 2 * strideA), strideA, ref Unsafe.Add(ref b, 2 * strideB), strideB);
        (upper, lower) = (upper + lower, upper - lower);
        (upper, lower) = Turn(upper, lower);
        (upper, lower) = Turn(upper, lower);
        (upper, lower) = Turn(upper, lower);
        Vector128<short> first = Vector128.Abs(upper),
            second = Vector128.Abs(lower);
        // As large as for 8 x 8.
        return Vector128.Sum(SimdOps.MultiplyAddAdjacent(first + second, Vector128<short>.One)) + 1 >> 2;

        static (Vector128<short>, Vector128<short>) Turn(Vector128<short> a, Vector128<short> b)
        {
            Vector128<short> even = SimdOps.ZipLower(a, b),
                odd = SimdOps.ZipUpper(a, b);
            return (even + odd, even - odd);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> TwoRows(ref ushort a, int strideA, ref ushort b, int strideB) =>
        (
            Vector128.Create(LoadRow(ref a, 4).GetLower(), LoadRow(ref Unsafe.Add(ref a, strideA), 4).GetLower())
            - Vector128.Create(LoadRow(ref b, 4).GetLower(), LoadRow(ref Unsafe.Add(ref b, strideB), 4).GetLower())
        ).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> LoadRow(ref ushort from, int width) =>
        width == 4
            ? Vector128.CreateScalar(Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<ushort, byte>(ref from))).AsUInt16()
            : Vector128.LoadUnsafe(ref from);

    private static void Check(int length, int stride, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, (height - 1) * stride + width);
        ArgumentOutOfRangeException.ThrowIfNegative(stride);
    }
}
