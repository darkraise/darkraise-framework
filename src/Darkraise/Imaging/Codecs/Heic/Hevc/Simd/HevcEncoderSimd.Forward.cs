// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/strategies/generic/dct-generic.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

// The forward transforms: the rows, then the columns, each sum rounded, shifted and cut to 16 bits. With M the matrix,
// coefficient (v, h) is the sum over y of M[v][y] * (the sum over x of M[h][x] * residual[y][x]).
internal static partial class HevcEncoderSimd
{
    // M[v][2p] and M[v][2p + 1] as the two halves of entry [v * size / 2 + p], by log2 size from 2; the DST comes last.
    private static readonly int[][] s_rowPairs =
    [
        RowPairs(Matrix(4)),
        RowPairs(Matrix(8)),
        RowPairs(Matrix(16)),
        RowPairs(Matrix(32)),
        RowPairs(HevcTransformSimd.SineMatrix.ToArray()),
    ];

    // The same pairs in the order a vector of frequencies takes them: for a size of 4 entry [p * 4 + h]; above, entry
    // [p * size + h / 2] for an even h and [p * size + size / 2 + h / 2] for an odd one, p below size / 4.
    private static readonly int[][] s_frequencyPairs =
    [
        FrequencyPairs(s_rowPairs[0], 4),
        FrequencyPairs(s_rowPairs[1], 8),
        FrequencyPairs(s_rowPairs[2], 16),
        FrequencyPairs(s_rowPairs[3], 32),
        FrequencyPairs(s_rowPairs[4], 4),
    ];

    // residual's magnitude is below 1024. sine selects the DST-VII, which exists at size 4 alone.
    internal static void Forward(
        ReadOnlySpan<short> residual,
        Span<short> coefficients,
        int size,
        bool sine,
        int rowShift,
        int columnShift
    )
    {
        switch (HevcSimd.Width)
        {
            case SimdWidth.V256:
                ForwardV256(residual, coefficients, size, sine, rowShift, columnShift);
                break;
            case SimdWidth.V128:
                ForwardV128(residual, coefficients, size, sine, rowShift, columnShift);
                break;
            default:
                ForwardScalar(residual, coefficients, size, sine, rowShift, columnShift);
                break;
        }
    }

    internal static void ForwardScalar(
        ReadOnlySpan<short> residual,
        Span<short> coefficients,
        int size,
        bool sine,
        int rowShift,
        int columnShift
    )
    {
        Span<short> frequencies = stackalloc short[size * size];
        if (sine)
        {
            SinePass(residual, frequencies, rowShift);
            SinePass(frequencies, coefficients, columnShift);
        }
        else
        {
            CosinePass(residual, frequencies, size, rowShift);
            CosinePass(frequencies, coefficients, size, columnShift);
        }
    }

    // fast_forward_dst_4_generic: line j of source becomes column j of target.
    private static void SinePass(ReadOnlySpan<short> source, Span<short> target, int shift)
    {
        ReadOnlySpan<short> matrix = HevcTransformSimd.SineMatrix;
        int add = 1 << (shift - 1);
        for (int line = 0; line < 4; line++)
        {
            ReadOnlySpan<short> values = source.Slice(line * 4, 4);
            for (int k = 0; k < 4; k++)
            {
                int sum = add;
                for (int i = 0; i < 4; i++)
                    sum += matrix[(k * 4) + i] * values[i];
                target[(k * 4) + line] = (short)(sum >> shift);
            }
        }
    }

    // partial_butterfly_4 to 32: the odd frequencies come from the differences of the line's mirrored entries, the even
    // ones from their sums as from a line of half the length. Line j of source becomes column j of target.
    private static void CosinePass(ReadOnlySpan<short> source, Span<short> target, int size, int shift)
    {
        ReadOnlySpan<int> matrix = HevcInverseTransform.Matrix(size);
        Span<int> values = stackalloc int[size];
        int add = 1 << (shift - 1);
        for (int line = 0; line < size; line++)
        {
            for (int i = 0; i < size; i++)
                values[i] = source[(line * size) + i];

            int step = 1;
            for (int half = size >> 1; half > 0; half >>= 1)
            {
                for (int k = step; k < size; k += 2 * step)
                {
                    int sum = add;
                    for (int i = 0; i < half; i++)
                        sum += matrix[(k * size) + i] * (values[i] - values[(2 * half) - 1 - i]);
                    target[(k * size) + line] = (short)(sum >> shift);
                }

                for (int i = 0; i < half; i++)
                    values[i] += values[(2 * half) - 1 - i];
                step <<= 1;
            }

            target[line] = (short)(((matrix[0] * values[0]) + add) >> shift);
        }
    }

    internal static void ForwardV128(
        ReadOnlySpan<short> residual,
        Span<short> coefficients,
        int size,
        bool sine,
        int rowShift,
        int columnShift
    )
    {
        if (size == 4)
        {
            Forward4V128(residual, coefficients, sine, rowShift, columnShift);
            return;
        }

        Span<short> frequencies = stackalloc short[size * size];
        bool isSmall = RowsV128(residual, frequencies, size, rowShift);
        ColumnsV128(frequencies, coefficients, size, columnShift, isSmall);
    }

    internal static void ForwardV256(
        ReadOnlySpan<short> residual,
        Span<short> coefficients,
        int size,
        bool sine,
        int rowShift,
        int columnShift
    )
    {
        if (size < 16)
        {
            ForwardV128(residual, coefficients, size, sine, rowShift, columnShift);
            return;
        }

        Span<short> frequencies = stackalloc short[size * size];
        bool isSmall = RowsV256(residual, frequencies, size, rowShift);
        ColumnsV256(frequencies, coefficients, size, columnShift, isSmall);
    }

    // Both passes over whole lines, whose sums need no more than 16 bits after the shift.
    private static void Forward4V128(
        ReadOnlySpan<short> residual,
        Span<short> coefficients,
        bool sine,
        int rowShift,
        int columnShift
    )
    {
        int matrix = sine ? s_rowPairs.Length - 1 : 0;
        ref int lanes = ref MemoryMarshal.GetArrayDataReference(s_frequencyPairs[matrix]);
        Vector128<int> first = Vector128.LoadUnsafe(ref lanes);
        Vector128<int> second = Vector128.LoadUnsafe(ref lanes, 4);
        ref short source = ref Block(residual, 4, 4);
        Vector128<int> top = Vector128.LoadUnsafe(ref source).AsInt32();
        Vector128<int> bottom = Vector128.LoadUnsafe(ref source, 8).AsInt32();
        Vector128<short> upper = PackPairs(
            Frequencies(Vector128.Shuffle(top, Vector128.Create(0)), Vector128.Shuffle(top, Vector128.Create(1)), rowShift),
            Frequencies(Vector128.Shuffle(top, Vector128.Create(2)), Vector128.Shuffle(top, Vector128.Create(3)), rowShift)
        );
        Vector128<short> lower = PackPairs(
            Frequencies(Vector128.Shuffle(bottom, Vector128.Create(0)), Vector128.Shuffle(bottom, Vector128.Create(1)), rowShift),
            Frequencies(Vector128.Shuffle(bottom, Vector128.Create(2)), Vector128.Shuffle(bottom, Vector128.Create(3)), rowShift)
        );

        ref int rows = ref MemoryMarshal.GetArrayDataReference(s_rowPairs[matrix]);
        ref short target = ref Block<short>(coefficients, 4, 4);
        Vector128.Narrow(Column(ref rows, 0), Column(ref rows, 2)).StoreUnsafe(ref target);
        Vector128.Narrow(Column(ref rows, 4), Column(ref rows, 6)).StoreUnsafe(ref target, 8);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        Vector128<int> Frequencies(Vector128<int> left, Vector128<int> right, int shift) =>
            WeightedSum(left, first, right, second, shift);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        Vector128<int> Column(ref int factors, int at) =>
            WeightedSum(
                upper.AsInt32(),
                Vector128.Create(Unsafe.Add(ref factors, at)),
                lower.AsInt32(),
                Vector128.Create(Unsafe.Add(ref factors, at + 1)),
                columnShift
            );
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> WeightedSum(
        Vector128<int> a,
        Vector128<int> aWeights,
        Vector128<int> b,
        Vector128<int> bWeights,
        int shift
    ) =>
        (
            SimdOps.MultiplyAddAdjacent(a.AsInt16(), aWeights.AsInt16())
            + SimdOps.MultiplyAddAdjacent(b.AsInt16(), bWeights.AsInt16())
            + Vector128.Create(1 << (shift - 1))
        ) >> shift;

    // The rows' frequencies, from the sums and differences of mirrored entries. Returns whether the sum of any two results
    // fits in 16 bits.
    private static bool RowsV128(ReadOnlySpan<short> source, Span<short> target, int size, int shift)
    {
        ref int pairs = ref MemoryMarshal.GetArrayDataReference(s_frequencyPairs[int.Log2(size) - 2]);
        ref short sourceStart = ref Block(source, size, size);
        ref short targetStart = ref Block<short>(target, size, size);
        int half = size >> 1;
        Span<short> sums = stackalloc short[16];
        Span<short> differences = stackalloc short[16];
        ref int sumPairs = ref Unsafe.As<short, int>(ref MemoryMarshal.GetReference(sums));
        ref int differencePairs = ref Unsafe.As<short, int>(ref MemoryMarshal.GetReference(differences));
        var add = Vector128.Create(1 << (shift - 1));
        Vector128<short> magnitudes = Vector128<short>.Zero;
        for (int y = 0; y < size; y++)
        {
            FoldRow(ref Unsafe.Add(ref sourceStart, y * size), size, sums, differences);
            for (int h = 0; h < half; h += 4)
            {
                Vector128<int> even = add;
                Vector128<int> odd = add;
                for (int p = 0; p < half >> 1; p++)
                {
                    ref int lanes = ref Unsafe.Add(ref pairs, (p * size) + h);
                    even += SimdOps.MultiplyAddAdjacent(
                        Vector128.Create(Unsafe.Add(ref sumPairs, p)).AsInt16(),
                        Vector128.LoadUnsafe(ref lanes).AsInt16()
                    );
                    odd += SimdOps.MultiplyAddAdjacent(
                        Vector128.Create(Unsafe.Add(ref differencePairs, p)).AsInt16(),
                        Vector128.LoadUnsafe(ref lanes, (nuint)half).AsInt16()
                    );
                }

                Vector128<short> row = PackPairs(even >> shift, odd >> shift);
                row.StoreUnsafe(ref targetStart, (nuint)((y * size) + (2 * h)));
                magnitudes |= row ^ (row >> 15);
            }
        }

        return (magnitudes & Vector128.Create((short)0x4000)) == Vector128<short>.Zero;
    }

    private static bool RowsV256(ReadOnlySpan<short> source, Span<short> target, int size, int shift)
    {
        ref int pairs = ref MemoryMarshal.GetArrayDataReference(s_frequencyPairs[int.Log2(size) - 2]);
        ref short sourceStart = ref Block(source, size, size);
        ref short targetStart = ref Block<short>(target, size, size);
        int half = size >> 1;
        Span<short> sums = stackalloc short[16];
        Span<short> differences = stackalloc short[16];
        ref int sumPairs = ref Unsafe.As<short, int>(ref MemoryMarshal.GetReference(sums));
        ref int differencePairs = ref Unsafe.As<short, int>(ref MemoryMarshal.GetReference(differences));
        var add = Vector256.Create(1 << (shift - 1));
        Vector256<short> magnitudes = Vector256<short>.Zero;
        for (int y = 0; y < size; y++)
        {
            FoldRow(ref Unsafe.Add(ref sourceStart, y * size), size, sums, differences);
            for (int h = 0; h < half; h += 8)
            {
                Vector256<int> even = add;
                Vector256<int> odd = add;
                for (int p = 0; p < half >> 1; p++)
                {
                    ref int lanes = ref Unsafe.Add(ref pairs, (p * size) + h);
                    even += SimdOps.MultiplyAddAdjacent(
                        Vector256.Create(Unsafe.Add(ref sumPairs, p)).AsInt16(),
                        Vector256.LoadUnsafe(ref lanes).AsInt16()
                    );
                    odd += SimdOps.MultiplyAddAdjacent(
                        Vector256.Create(Unsafe.Add(ref differencePairs, p)).AsInt16(),
                        Vector256.LoadUnsafe(ref lanes, (nuint)half).AsInt16()
                    );
                }

                Vector256<short> row = PackPairs(even >> shift, odd >> shift);
                row.StoreUnsafe(ref targetStart, (nuint)((y * size) + (2 * h)));
                magnitudes |= row ^ (row >> 15);
            }
        }

        return (magnitudes & Vector256.Create((short)0x4000)) == Vector256<short>.Zero;
    }

    // sums[x] = row[x] + row[size - 1 - x] and differences[x] = row[x] - row[size - 1 - x], x below size / 2.
    private static void FoldRow(ref short row, int size, Span<short> sums, Span<short> differences)
    {
        var mirror = Vector128.Create((short)7, 6, 5, 4, 3, 2, 1, 0);
        for (int x = 0; x < size >> 1; x += 8)
        {
            Vector128<short> left = Vector128.LoadUnsafe(ref row, (nuint)x);
            Vector128<short> right = Vector128.Shuffle(Vector128.LoadUnsafe(ref row, (nuint)(size - 8 - x)), mirror);
            (left + right).CopyTo(sums[x..]);
            (left - right).CopyTo(differences[x..]);
        }
    }

    // The columns' frequencies. The rows' results take almost all of 16 bits, so mirrored rows are folded only when isSmall
    // says that their sums fit; otherwise whole columns are multiplied.
    private static void ColumnsV128(ReadOnlySpan<short> source, Span<short> target, int size, int shift, bool isSmall)
    {
        ref int matrix = ref MemoryMarshal.GetArrayDataReference(s_rowPairs[int.Log2(size) - 2]);
        ref short sourceStart = ref Block(source, size, size);
        ref short targetStart = ref Block<short>(target, size, size);
        int count = isSmall ? size >> 2 : size >> 1;
        int oddRows = isSmall ? size >> 1 : 0;
        Span<Vector128<short>> pairs = stackalloc Vector128<short>[32];
        var add = Vector128.Create(1 << (shift - 1));
        for (int x = 0; x < size; x += 8)
        {
            for (int p = 0; p < count; p++)
            {
                Vector128<short> first = Vector128.LoadUnsafe(ref sourceStart, (nuint)((2 * p * size) + x));
                Vector128<short> second = Vector128.LoadUnsafe(ref sourceStart, (nuint)((((2 * p) + 1) * size) + x));
                if (isSmall)
                {
                    Vector128<short> last = Vector128.LoadUnsafe(ref sourceStart, (nuint)(((size - 1 - (2 * p)) * size) + x));
                    Vector128<short> next = Vector128.LoadUnsafe(ref sourceStart, (nuint)(((size - 2 - (2 * p)) * size) + x));
                    (pairs[oddRows + (2 * p)], pairs[oddRows + (2 * p) + 1]) = PairRows(first - last, second - next);
                    first += last;
                    second += next;
                }

                (pairs[2 * p], pairs[(2 * p) + 1]) = PairRows(first, second);
            }

            for (int v = 0; v < size; v++)
            {
                ref Vector128<short> rows = ref pairs[(v & 1) * oddRows];
                ref int factors = ref Unsafe.Add(ref matrix, v * (size >> 1));
                Vector128<int> even = add;
                Vector128<int> odd = add;
                for (int p = 0; p < count; p++)
                {
                    Vector128<short> factor = Vector128.Create(Unsafe.Add(ref factors, p)).AsInt16();
                    even += SimdOps.MultiplyAddAdjacent(Unsafe.Add(ref rows, 2 * p), factor);
                    odd += SimdOps.MultiplyAddAdjacent(Unsafe.Add(ref rows, (2 * p) + 1), factor);
                }

                PackPairs(even >> shift, odd >> shift).StoreUnsafe(ref targetStart, (nuint)((v * size) + x));
            }
        }
    }

    private static void ColumnsV256(ReadOnlySpan<short> source, Span<short> target, int size, int shift, bool isSmall)
    {
        ref int matrix = ref MemoryMarshal.GetArrayDataReference(s_rowPairs[int.Log2(size) - 2]);
        ref short sourceStart = ref Block(source, size, size);
        ref short targetStart = ref Block<short>(target, size, size);
        int count = isSmall ? size >> 2 : size >> 1;
        int oddRows = isSmall ? size >> 1 : 0;
        Span<Vector256<short>> pairs = stackalloc Vector256<short>[32];
        var add = Vector256.Create(1 << (shift - 1));
        for (int x = 0; x < size; x += 16)
        {
            for (int p = 0; p < count; p++)
            {
                Vector256<short> first = Vector256.LoadUnsafe(ref sourceStart, (nuint)((2 * p * size) + x));
                Vector256<short> second = Vector256.LoadUnsafe(ref sourceStart, (nuint)((((2 * p) + 1) * size) + x));
                if (isSmall)
                {
                    Vector256<short> last = Vector256.LoadUnsafe(ref sourceStart, (nuint)(((size - 1 - (2 * p)) * size) + x));
                    Vector256<short> next = Vector256.LoadUnsafe(ref sourceStart, (nuint)(((size - 2 - (2 * p)) * size) + x));
                    (pairs[oddRows + (2 * p)], pairs[oddRows + (2 * p) + 1]) = PairRows(first - last, second - next);
                    first += last;
                    second += next;
                }

                (pairs[2 * p], pairs[(2 * p) + 1]) = PairRows(first, second);
            }

            for (int v = 0; v < size; v++)
            {
                ref Vector256<short> rows = ref pairs[(v & 1) * oddRows];
                ref int factors = ref Unsafe.Add(ref matrix, v * (size >> 1));
                Vector256<int> even = add;
                Vector256<int> odd = add;
                for (int p = 0; p < count; p++)
                {
                    Vector256<short> factor = Vector256.Create(Unsafe.Add(ref factors, p)).AsInt16();
                    even += SimdOps.MultiplyAddAdjacent(Unsafe.Add(ref rows, 2 * p), factor);
                    odd += SimdOps.MultiplyAddAdjacent(Unsafe.Add(ref rows, (2 * p) + 1), factor);
                }

                PackPairs(even >> shift, odd >> shift).StoreUnsafe(ref targetStart, (nuint)((v * size) + x));
            }
        }
    }

    // The low halves of even and of odd as neighbours: even's 16-bit value first in each 32 bits.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> PackPairs(Vector128<int> even, Vector128<int> odd) =>
        ((even & Vector128.Create(0xFFFF)) | (odd << 16)).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> PackPairs(Vector256<int> even, Vector256<int> odd) =>
        ((even & Vector256.Create(0xFFFF)) | (odd << 16)).AsInt16();

    // The entries of two rows as pairs, those of the even columns and those of the odd ones.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector128<short> Even, Vector128<short> Odd) PairRows(Vector128<short> first, Vector128<short> second) =>
        (
            PackPairs(first.AsInt32(), second.AsInt32()),
            (Vector128.ShiftRightLogical(first.AsInt32(), 16) | (second.AsInt32() & Vector128.Create(~0xFFFF))).AsInt16()
        );

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector256<short> Even, Vector256<short> Odd) PairRows(Vector256<short> first, Vector256<short> second) =>
        (
            PackPairs(first.AsInt32(), second.AsInt32()),
            (Vector256.ShiftRightLogical(first.AsInt32(), 16) | (second.AsInt32() & Vector256.Create(~0xFFFF))).AsInt16()
        );

    private static short[] Matrix(int size) => [.. HevcInverseTransform.Matrix(size).ToArray().Select(value => (short)value)];

    private static int[] RowPairs(short[] matrix)
    {
        int[] pairs = new int[matrix.Length / 2];
        for (int i = 0; i < pairs.Length; i++)
            pairs[i] = (ushort)matrix[2 * i] | (matrix[(2 * i) + 1] << 16);
        return pairs;
    }

    private static int[] FrequencyPairs(int[] rowPairs, int size)
    {
        int lines = size == 4 ? 2 : size / 4;
        int[] pairs = new int[lines * size];
        for (int p = 0; p < lines; p++)
        {
            for (int h = 0; h < size; h++)
            {
                int lane =
                    size == 4 ? h
                    : (h & 1) == 0 ? h / 2
                    : (size + h) / 2;
                pairs[(p * size) + lane] = rowPairs[(h * size / 2) + p];
            }
        }

        return pairs;
    }
}
