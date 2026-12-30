// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComTrQuant.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

// One 1-D pass of the inverse DCT (HM's partialButterflyInverse4 to 32 with its round, shift and clip): line j reads
// source[j + i * size] for i in 0..size-1 and writes row j of target. The vector paths multiply pairs of 16-bit inputs,
// which every block of the 15-bit dynamic range has; a wider input takes the scalar path. Every partial sum stays below
// 2^27 (HevcInverseTransform), so they give the butterflies' integers.
internal static class HevcTransformSimd
{
    private const int FirstShift = 7;

    // M_n[4q][k] and M_n[4q + 2][k], k below n / 2, as the two halves of entry [q * n + k], and M_n[4q + 1][k] and
    // M_n[4q + 3][k] as those of entry [q * n + n / 2 + k]; by log2 n from 3.
    private static readonly int[][] s_pairs = [FoldedPairs(8), FoldedPairs(16), FoldedPairs(32)];

    // M[0][k] and M[1][k], then M[2][k] and M[3][k], of the two 4-point matrices.
    private static readonly int[] s_cosinePairs = Pairs4(HevcInverseTransform.Matrix(4));
    private static readonly int[] s_sinePairs = Pairs4([.. SineMatrix.ToArray().Select(value => (int)value)]);

    // The 4x4 DST matrix of 8.6.4.2.
    internal static ReadOnlySpan<short> SineMatrix => [29, 55, 74, 84, 74, 74, 0, -74, 84, -29, -74, 55, 55, -84, 74, -29];

    internal static void Pass(ReadOnlySpan<int> source, Span<int> target, int size, int shift, int minimum, int maximum)
    {
        switch (HevcSimd.Width)
        {
            case SimdWidth.V256:
                PassV256(source, target, size, shift, minimum, maximum);
                break;
            case SimdWidth.V128:
                PassV128(source, target, size, shift, minimum, maximum);
                break;
            default:
                PassScalar(source, target, size, shift, minimum, maximum);
                break;
        }
    }

    internal static void PassScalar(ReadOnlySpan<int> source, Span<int> target, int size, int shift, int minimum, int maximum) =>
        HevcInverseTransform.DctPass(source, target, size, shift, minimum, maximum);

    internal static void PassV128(ReadOnlySpan<int> source, Span<int> target, int size, int shift, int minimum, int maximum)
    {
        if (size == 4)
        {
            if (!TryPass4V128(source, target, s_cosinePairs, shift, minimum, maximum))
                PassScalar(source, target, size, shift, minimum, maximum);
            return;
        }

        int half = size >> 1;
        Span<int> pairs = stackalloc int[half * size];
        Span<int> lines = stackalloc int[size];
        int groups = (source[..(size * size)].LastIndexOfAnyExcept(0) / (4 * size)) + 1;
        if (!TryPairV128(source, pairs, lines, size, groups))
        {
            PassScalar(source, target, size, shift, minimum, maximum);
            return;
        }

        ref int factors = ref MemoryMarshal.GetArrayDataReference(s_pairs[int.Log2(size) - 3]);
        ref int inputs = ref MemoryMarshal.GetReference(pairs);
        var add = Vector128.Create(1 << (shift - 1));
        var low = Vector128.Create(minimum);
        var high = Vector128.Create(maximum);
        for (int line = 0; line < size; line++)
        {
            Span<int> row = target.Slice(line * size, size);
            if (lines[line] == 0)
            {
                row.Clear();
                continue;
            }

            for (int k = 0; k < half; k += 4)
            {
                Vector128<int> even = add;
                Vector128<int> odd = Vector128<int>.Zero;
                for (int q = 0; q < groups; q++)
                {
                    ref int input = ref Unsafe.Add(ref inputs, (2 * q * size) + line);
                    ref int factor = ref Unsafe.Add(ref factors, (q * size) + k);
                    even += SimdOps.MultiplyAddAdjacent(
                        Vector128.Create(input).AsInt16(),
                        Vector128.LoadUnsafe(ref factor).AsInt16()
                    );
                    odd += SimdOps.MultiplyAddAdjacent(
                        Vector128.Create(Unsafe.Add(ref input, size)).AsInt16(),
                        Vector128.LoadUnsafe(ref factor, (nuint)half).AsInt16()
                    );
                }

                Vector128.Clamp((even + odd) >> shift, low, high).CopyTo(row[k..]);
                Vector128<int> mirrored = Vector128.Clamp((even - odd) >> shift, low, high);
                Vector128.Shuffle(mirrored, Vector128.Create(3, 2, 1, 0)).CopyTo(row[(size - 4 - k)..]);
            }
        }
    }

    internal static void PassV256(ReadOnlySpan<int> source, Span<int> target, int size, int shift, int minimum, int maximum)
    {
        if (size < 16)
        {
            PassV128(source, target, size, shift, minimum, maximum);
            return;
        }

        int half = size >> 1;
        Span<int> pairs = stackalloc int[half * size];
        Span<int> lines = stackalloc int[size];
        int groups = (source[..(size * size)].LastIndexOfAnyExcept(0) / (4 * size)) + 1;
        if (!TryPairV256(source, pairs, lines, size, groups))
        {
            PassScalar(source, target, size, shift, minimum, maximum);
            return;
        }

        ref int factors = ref MemoryMarshal.GetArrayDataReference(s_pairs[int.Log2(size) - 3]);
        ref int inputs = ref MemoryMarshal.GetReference(pairs);
        var add = Vector256.Create(1 << (shift - 1));
        var low = Vector256.Create(minimum);
        var high = Vector256.Create(maximum);
        for (int line = 0; line < size; line++)
        {
            Span<int> row = target.Slice(line * size, size);
            if (lines[line] == 0)
            {
                row.Clear();
                continue;
            }

            for (int k = 0; k < half; k += 8)
            {
                Vector256<int> even = add;
                Vector256<int> odd = Vector256<int>.Zero;
                for (int q = 0; q < groups; q++)
                {
                    ref int input = ref Unsafe.Add(ref inputs, (2 * q * size) + line);
                    ref int factor = ref Unsafe.Add(ref factors, (q * size) + k);
                    even += SimdOps.MultiplyAddAdjacent(
                        Vector256.Create(input).AsInt16(),
                        Vector256.LoadUnsafe(ref factor).AsInt16()
                    );
                    odd += SimdOps.MultiplyAddAdjacent(
                        Vector256.Create(Unsafe.Add(ref input, size)).AsInt16(),
                        Vector256.LoadUnsafe(ref factor, (nuint)half).AsInt16()
                    );
                }

                Vector256.Clamp((even + odd) >> shift, low, high).CopyTo(row[k..]);
                Vector256<int> mirrored = Vector256.Clamp((even - odd) >> shift, low, high);
                Vector256.Shuffle(mirrored, Vector256.Create(7, 6, 5, 4, 3, 2, 1, 0)).CopyTo(row[(size - 8 - k)..]);
            }
        }
    }

    // Both passes of the inverse DST-VII, as HevcInverseTransform.Inverse computes it for a 4x4 luma block.
    internal static void InverseSine(ReadOnlySpan<int> coefficients, Span<int> residual, int bitDepth)
    {
        Span<int> intermediate = stackalloc int[16];
        SinePass(coefficients, intermediate, FirstShift);
        SinePass(intermediate, residual, 20 - bitDepth);
    }

    private static void SinePass(ReadOnlySpan<int> source, Span<int> target, int shift)
    {
        if (
            HevcSimd.Width == SimdWidth.Scalar
            || !TryPass4V128(source, target, s_sinePairs, shift, short.MinValue, short.MaxValue)
        )
        {
            SinePassScalar(source, target, shift);
        }
    }

    // HM's fastInverseDst.
    private static void SinePassScalar(ReadOnlySpan<int> source, Span<int> target, int shift)
    {
        ReadOnlySpan<short> matrix = SineMatrix;
        for (int line = 0; line < 4; line++)
        {
            for (int k = 0; k < 4; k++)
            {
                int sum = 1 << (shift - 1);
                for (int i = 0; i < 4; i++)
                    sum += matrix[(i * 4) + k] * source[line + (i * 4)];
                target[(line * 4) + k] = Math.Clamp(sum >> shift, short.MinValue, short.MaxValue);
            }
        }
    }

    // False, and nothing written, when an input needs more than 16 bits.
    private static bool TryPass4V128(
        ReadOnlySpan<int> source,
        Span<int> target,
        int[] factorPairs,
        int shift,
        int minimum,
        int maximum
    )
    {
        var row0 = Vector128.Create(source[..4]);
        var row1 = Vector128.Create(source[4..8]);
        var row2 = Vector128.Create(source[8..12]);
        var row3 = Vector128.Create(source[12..16]);
        if ((Excess(row0) | Excess(row1) | Excess(row2) | Excess(row3)) != Vector128<int>.Zero)
            return false;

        var firstFactors = Vector128.Create(factorPairs.AsSpan(0, 4)).AsInt16();
        var secondFactors = Vector128.Create(factorPairs.AsSpan(4, 4)).AsInt16();
        Vector128<int> first = Pair(row0, row1);
        Vector128<int> second = Pair(row2, row3);
        var add = Vector128.Create(1 << (shift - 1));
        var low = Vector128.Create(minimum);
        var high = Vector128.Create(maximum);
        Line(Vector128.Shuffle(first, Vector128.Create(0)), Vector128.Shuffle(second, Vector128.Create(0))).CopyTo(target);
        Line(Vector128.Shuffle(first, Vector128.Create(1)), Vector128.Shuffle(second, Vector128.Create(1))).CopyTo(target[4..]);
        Line(Vector128.Shuffle(first, Vector128.Create(2)), Vector128.Shuffle(second, Vector128.Create(2))).CopyTo(target[8..]);
        Line(Vector128.Shuffle(first, Vector128.Create(3)), Vector128.Shuffle(second, Vector128.Create(3))).CopyTo(target[12..]);
        return true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        Vector128<int> Line(Vector128<int> a, Vector128<int> b) =>
            Vector128.Clamp(
                (
                    SimdOps.MultiplyAddAdjacent(a.AsInt16(), firstFactors)
                    + SimdOps.MultiplyAddAdjacent(b.AsInt16(), secondFactors)
                    + add
                ) >> shift,
                low,
                high
            );
    }

    // The first groups * 4 rows of source as pairs: of rows 4q and 4q + 2 at [2q * size], of rows 4q + 1 and 4q + 3 at
    // [(2q + 1) * size]. lines[j] becomes non-zero when column j has a non-zero input. False when an input needs more
    // than 16 bits.
    private static bool TryPairV128(ReadOnlySpan<int> source, Span<int> pairs, Span<int> lines, int size, int groups)
    {
        ref int start = ref MemoryMarshal.GetReference(source);
        ref int target = ref MemoryMarshal.GetReference(pairs);
        Vector128<int> excess = Vector128<int>.Zero;
        for (int x = 0; x < size; x += 4)
        {
            Vector128<int> any = Vector128<int>.Zero;
            for (int q = 0; q < groups; q++)
            {
                int at = (4 * q * size) + x;
                Vector128<int> row0 = Vector128.LoadUnsafe(ref start, (nuint)at);
                Vector128<int> row1 = Vector128.LoadUnsafe(ref start, (nuint)(at + size));
                Vector128<int> row2 = Vector128.LoadUnsafe(ref start, (nuint)(at + (2 * size)));
                Vector128<int> row3 = Vector128.LoadUnsafe(ref start, (nuint)(at + (3 * size)));
                excess |= Excess(row0) | Excess(row1) | Excess(row2) | Excess(row3);
                any |= row0 | row1 | row2 | row3;
                Pair(row0, row2).StoreUnsafe(ref target, (nuint)((2 * q * size) + x));
                Pair(row1, row3).StoreUnsafe(ref target, (nuint)((((2 * q) + 1) * size) + x));
            }

            any.CopyTo(lines[x..]);
        }

        return excess == Vector128<int>.Zero;
    }

    private static bool TryPairV256(ReadOnlySpan<int> source, Span<int> pairs, Span<int> lines, int size, int groups)
    {
        ref int start = ref MemoryMarshal.GetReference(source);
        ref int target = ref MemoryMarshal.GetReference(pairs);
        Vector256<int> excess = Vector256<int>.Zero;
        for (int x = 0; x < size; x += 8)
        {
            Vector256<int> any = Vector256<int>.Zero;
            for (int q = 0; q < groups; q++)
            {
                int at = (4 * q * size) + x;
                Vector256<int> row0 = Vector256.LoadUnsafe(ref start, (nuint)at);
                Vector256<int> row1 = Vector256.LoadUnsafe(ref start, (nuint)(at + size));
                Vector256<int> row2 = Vector256.LoadUnsafe(ref start, (nuint)(at + (2 * size)));
                Vector256<int> row3 = Vector256.LoadUnsafe(ref start, (nuint)(at + (3 * size)));
                excess |= Excess(row0) | Excess(row1) | Excess(row2) | Excess(row3);
                any |= row0 | row1 | row2 | row3;
                Pair(row0, row2).StoreUnsafe(ref target, (nuint)((2 * q * size) + x));
                Pair(row1, row3).StoreUnsafe(ref target, (nuint)((((2 * q) + 1) * size) + x));
            }

            any.CopyTo(lines[x..]);
        }

        return excess == Vector256<int>.Zero;
    }

    // Zero where a value fits in 16 bits.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Excess(Vector128<int> v) => v ^ ((v << 16) >> 16);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> Excess(Vector256<int> v) => v ^ ((v << 16) >> 16);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Pair(Vector128<int> first, Vector128<int> second) =>
        (first & Vector128.Create(0xFFFF)) | (second << 16);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> Pair(Vector256<int> first, Vector256<int> second) =>
        (first & Vector256.Create(0xFFFF)) | (second << 16);

    private static int Pair(int first, int second) => (ushort)first | (second << 16);

    private static int[] Pairs4(ReadOnlySpan<int> matrix)
    {
        int[] pairs = new int[8];
        for (int k = 0; k < 4; k++)
        {
            pairs[k] = Pair(matrix[k], matrix[4 + k]);
            pairs[4 + k] = Pair(matrix[8 + k], matrix[12 + k]);
        }

        return pairs;
    }

    private static int[] FoldedPairs(int size)
    {
        ReadOnlySpan<int> matrix = HevcInverseTransform.Matrix(size);
        int half = size / 2;
        int[] pairs = new int[size * size / 4];
        for (int q = 0; q < size / 4; q++)
        {
            for (int k = 0; k < half; k++)
            {
                pairs[(q * size) + k] = Pair(matrix[(4 * q * size) + k], matrix[(((4 * q) + 2) * size) + k]);
                pairs[(q * size) + half + k] = Pair(matrix[(((4 * q) + 1) * size) + k], matrix[(((4 * q) + 3) * size) + k]);
            }
        }

        return pairs;
    }
}
