// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jdsample.c and src/jcsample.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Pixels;

// The four H2V1/H2V2 kernels in 16-bit lanes, which hold every intermediate (at most 4,088). A vector step covers
// the samples whose neighbours or pairs lie inside the row; the edges and the tail go through the scalar formula.
// Two outputs of an upsampled input interleave as (even | odd << 8) in a 16-bit lane, stored little-endian, and a
// pair of downsampler inputs is a 16-bit lane read the same way.
internal static partial class JpegResample
{
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void UpsampleH2V1FancyV256(ReadOnlySpan<byte> input, int inputWidth, Span<byte> output)
    {
        CheckWidth(inputWidth, 1);
        CheckLength(input.Length, inputWidth, nameof(input));
        CheckLength(output.Length, 2 * inputWidth, nameof(output));
        int i = 1;
        for (; i < inputWidth - 1 && inputWidth > 33; i += 32)
        {
            // The last step ends at the last sample but one, over some of the step before it.
            i = Math.Min(i, inputWidth - 33);
            Vector256<byte> left = Vector256.Create<byte>(input.Slice(i - 1, 32));
            Vector256<byte> current = Vector256.Create<byte>(input.Slice(i, 32));
            Vector256<byte> right = Vector256.Create<byte>(input.Slice(i + 1, 32));
            (Vector256<ushort> l0, Vector256<ushort> l1) = Vector256.Widen(left);
            (Vector256<ushort> c0, Vector256<ushort> c1) = Vector256.Widen(current);
            (Vector256<ushort> r0, Vector256<ushort> r1) = Vector256.Widen(right);
            H2V1Pair(c0, l0, r0).AsByte().CopyTo(output.Slice(2 * i, 32));
            H2V1Pair(c1, l1, r1).AsByte().CopyTo(output.Slice((2 * i) + 32, 32));
        }
        H2V1FancyScalarRange(input, inputWidth, output, 0, 1);
        H2V1FancyScalarRange(input, inputWidth, output, i, inputWidth);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void UpsampleH2V1FancyV128(ReadOnlySpan<byte> input, int inputWidth, Span<byte> output)
    {
        CheckWidth(inputWidth, 1);
        CheckLength(input.Length, inputWidth, nameof(input));
        CheckLength(output.Length, 2 * inputWidth, nameof(output));
        int i = 1;
        for (; i < inputWidth - 1 && inputWidth > 17; i += 16)
        {
            // The last step ends at the last sample but one, over some of the step before it.
            i = Math.Min(i, inputWidth - 17);
            Vector128<byte> left = Vector128.Create<byte>(input.Slice(i - 1, 16));
            Vector128<byte> current = Vector128.Create<byte>(input.Slice(i, 16));
            Vector128<byte> right = Vector128.Create<byte>(input.Slice(i + 1, 16));
            (Vector128<ushort> l0, Vector128<ushort> l1) = Vector128.Widen(left);
            (Vector128<ushort> c0, Vector128<ushort> c1) = Vector128.Widen(current);
            (Vector128<ushort> r0, Vector128<ushort> r1) = Vector128.Widen(right);
            H2V1Pair(c0, l0, r0).AsByte().CopyTo(output.Slice(2 * i, 16));
            H2V1Pair(c1, l1, r1).AsByte().CopyTo(output.Slice((2 * i) + 16, 16));
        }
        H2V1FancyScalarRange(input, inputWidth, output, 0, 1);
        H2V1FancyScalarRange(input, inputWidth, output, i, inputWidth);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void UpsampleH2V2FancyV256(
        ReadOnlySpan<byte> nearer,
        ReadOnlySpan<byte> further,
        int inputWidth,
        Span<byte> output
    )
    {
        CheckFancy2(nearer.Length, further.Length, inputWidth, output.Length);
        int i = 1;
        for (; i < inputWidth - 1 && inputWidth > 33; i += 32)
        {
            // The last step ends at the last sample but one, over some of the step before it.
            i = Math.Min(i, inputWidth - 33);
            (Vector256<ushort> l0, Vector256<ushort> l1) = ColumnSums256(nearer, further, i - 1);
            (Vector256<ushort> c0, Vector256<ushort> c1) = ColumnSums256(nearer, further, i);
            (Vector256<ushort> r0, Vector256<ushort> r1) = ColumnSums256(nearer, further, i + 1);
            H2V2Pair(c0, l0, r0).AsByte().CopyTo(output.Slice(2 * i, 32));
            H2V2Pair(c1, l1, r1).AsByte().CopyTo(output.Slice((2 * i) + 32, 32));
        }
        H2V2FancyScalarRange(nearer, further, inputWidth, output, 0, 1);
        H2V2FancyScalarRange(nearer, further, inputWidth, output, i, inputWidth);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void UpsampleH2V2FancyV128(
        ReadOnlySpan<byte> nearer,
        ReadOnlySpan<byte> further,
        int inputWidth,
        Span<byte> output
    )
    {
        CheckFancy2(nearer.Length, further.Length, inputWidth, output.Length);
        int i = 1;
        for (; i < inputWidth - 1 && inputWidth > 17; i += 16)
        {
            // The last step ends at the last sample but one, over some of the step before it.
            i = Math.Min(i, inputWidth - 17);
            (Vector128<ushort> l0, Vector128<ushort> l1) = ColumnSums128(nearer, further, i - 1);
            (Vector128<ushort> c0, Vector128<ushort> c1) = ColumnSums128(nearer, further, i);
            (Vector128<ushort> r0, Vector128<ushort> r1) = ColumnSums128(nearer, further, i + 1);
            H2V2Pair(c0, l0, r0).AsByte().CopyTo(output.Slice(2 * i, 16));
            H2V2Pair(c1, l1, r1).AsByte().CopyTo(output.Slice((2 * i) + 16, 16));
        }
        H2V2FancyScalarRange(nearer, further, inputWidth, output, 0, 1);
        H2V2FancyScalarRange(nearer, further, inputWidth, output, i, inputWidth);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void DownsampleH2V1V256(ReadOnlySpan<byte> input, int outputWidth, Span<byte> output)
    {
        CheckDown(input.Length, outputWidth, output.Length);
        Vector256<ushort> bias = Vector256.Create(0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, (ushort)1);
        int k = 0;
        for (; k + 32 <= outputWidth && (2 * k) + 64 <= input.Length; k += 32)
        {
            Vector256<ushort> a = Vector256.Create<byte>(input.Slice(2 * k, 32)).AsUInt16();
            Vector256<ushort> b = Vector256.Create<byte>(input.Slice((2 * k) + 32, 32)).AsUInt16();
            Vector256<ushort> low = ((a & Vector256.Create((ushort)0xFF)) + (a >> 8) + bias) >> 1;
            Vector256<ushort> high = ((b & Vector256.Create((ushort)0xFF)) + (b >> 8) + bias) >> 1;
            Vector256.Narrow(low, high).CopyTo(output.Slice(k, 32));
        }
        H2V1Down(input, outputWidth, output, k);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void DownsampleH2V1V128(ReadOnlySpan<byte> input, int outputWidth, Span<byte> output)
    {
        CheckDown(input.Length, outputWidth, output.Length);
        Vector128<ushort> bias = Vector128.Create(0, 1, 0, 1, 0, 1, 0, (ushort)1);
        int k = 0;
        for (; k + 16 <= outputWidth && (2 * k) + 32 <= input.Length; k += 16)
        {
            Vector128<ushort> a = Vector128.Create<byte>(input.Slice(2 * k, 16)).AsUInt16();
            Vector128<ushort> b = Vector128.Create<byte>(input.Slice((2 * k) + 16, 16)).AsUInt16();
            Vector128<ushort> low = ((a & Vector128.Create((ushort)0xFF)) + (a >> 8) + bias) >> 1;
            Vector128<ushort> high = ((b & Vector128.Create((ushort)0xFF)) + (b >> 8) + bias) >> 1;
            Vector128.Narrow(low, high).CopyTo(output.Slice(k, 16));
        }
        H2V1Down(input, outputWidth, output, k);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void DownsampleH2V2V256(ReadOnlySpan<byte> row0, ReadOnlySpan<byte> row1, int outputWidth, Span<byte> output)
    {
        CheckDown(row0.Length, outputWidth, output.Length);
        CheckDown(row1.Length, outputWidth, output.Length);
        Vector256<ushort> bias = Vector256.Create(1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1, (ushort)2);
        int length = Math.Min(row0.Length, row1.Length);
        int k = 0;
        for (; k + 32 <= outputWidth && (2 * k) + 64 <= length; k += 32)
        {
            Vector256<ushort> low = (PairSums256(row0, row1, 2 * k) + bias) >> 2;
            Vector256<ushort> high = (PairSums256(row0, row1, (2 * k) + 32) + bias) >> 2;
            Vector256.Narrow(low, high).CopyTo(output.Slice(k, 32));
        }
        H2V2Down(row0, row1, outputWidth, output, k);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void DownsampleH2V2V128(ReadOnlySpan<byte> row0, ReadOnlySpan<byte> row1, int outputWidth, Span<byte> output)
    {
        CheckDown(row0.Length, outputWidth, output.Length);
        CheckDown(row1.Length, outputWidth, output.Length);
        Vector128<ushort> bias = Vector128.Create(1, 2, 1, 2, 1, 2, 1, (ushort)2);
        int length = Math.Min(row0.Length, row1.Length);
        int k = 0;
        for (; k + 16 <= outputWidth && (2 * k) + 32 <= length; k += 16)
        {
            Vector128<ushort> low = (PairSums128(row0, row1, 2 * k) + bias) >> 2;
            Vector128<ushort> high = (PairSums128(row0, row1, (2 * k) + 16) + bias) >> 2;
            Vector128.Narrow(low, high).CopyTo(output.Slice(k, 16));
        }
        H2V2Down(row0, row1, outputWidth, output, k);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ushort> H2V1Pair(Vector256<ushort> current, Vector256<ushort> left, Vector256<ushort> right)
    {
        Vector256<ushort> triple = current * 3;
        Vector256<ushort> even = (triple + left + Vector256<ushort>.One) >> 2;
        Vector256<ushort> odd = (triple + right + Vector256.Create((ushort)2)) >> 2;
        return even | (odd << 8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> H2V1Pair(Vector128<ushort> current, Vector128<ushort> left, Vector128<ushort> right)
    {
        Vector128<ushort> triple = current * 3;
        Vector128<ushort> even = (triple + left + Vector128<ushort>.One) >> 2;
        Vector128<ushort> odd = (triple + right + Vector128.Create((ushort)2)) >> 2;
        return even | (odd << 8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ushort> H2V2Pair(Vector256<ushort> current, Vector256<ushort> left, Vector256<ushort> right)
    {
        Vector256<ushort> triple = current * 3;
        Vector256<ushort> even = (triple + left + Vector256.Create((ushort)8)) >> 4;
        Vector256<ushort> odd = (triple + right + Vector256.Create((ushort)7)) >> 4;
        return even | (odd << 8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> H2V2Pair(Vector128<ushort> current, Vector128<ushort> left, Vector128<ushort> right)
    {
        Vector128<ushort> triple = current * 3;
        Vector128<ushort> even = (triple + left + Vector128.Create((ushort)8)) >> 4;
        Vector128<ushort> odd = (triple + right + Vector128.Create((ushort)7)) >> 4;
        return even | (odd << 8);
    }

    // 3 * nearer + further over the 32 (or 16) columns from start, in two halves.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector256<ushort>, Vector256<ushort>) ColumnSums256(
        ReadOnlySpan<byte> nearer,
        ReadOnlySpan<byte> further,
        int start
    )
    {
        (Vector256<ushort> n0, Vector256<ushort> n1) = Vector256.Widen(Vector256.Create<byte>(nearer.Slice(start, 32)));
        (Vector256<ushort> f0, Vector256<ushort> f1) = Vector256.Widen(Vector256.Create<byte>(further.Slice(start, 32)));
        return ((n0 * 3) + f0, (n1 * 3) + f1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector128<ushort>, Vector128<ushort>) ColumnSums128(
        ReadOnlySpan<byte> nearer,
        ReadOnlySpan<byte> further,
        int start
    )
    {
        (Vector128<ushort> n0, Vector128<ushort> n1) = Vector128.Widen(Vector128.Create<byte>(nearer.Slice(start, 16)));
        (Vector128<ushort> f0, Vector128<ushort> f1) = Vector128.Widen(Vector128.Create<byte>(further.Slice(start, 16)));
        return ((n0 * 3) + f0, (n1 * 3) + f1);
    }

    // The four-sample sums of the 16 (or 8) output columns whose inputs start at start.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ushort> PairSums256(ReadOnlySpan<byte> row0, ReadOnlySpan<byte> row1, int start)
    {
        Vector256<ushort> a = Vector256.Create<byte>(row0.Slice(start, 32)).AsUInt16();
        Vector256<ushort> b = Vector256.Create<byte>(row1.Slice(start, 32)).AsUInt16();
        Vector256<ushort> mask = Vector256.Create((ushort)0xFF);
        return (a & mask) + (a >> 8) + (b & mask) + (b >> 8);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> PairSums128(ReadOnlySpan<byte> row0, ReadOnlySpan<byte> row1, int start)
    {
        Vector128<ushort> a = Vector128.Create<byte>(row0.Slice(start, 16)).AsUInt16();
        Vector128<ushort> b = Vector128.Create<byte>(row1.Slice(start, 16)).AsUInt16();
        Vector128<ushort> mask = Vector128.Create((ushort)0xFF);
        return (a & mask) + (a >> 8) + (b & mask) + (b >> 8);
    }

    private static void H2V1FancyScalarRange(ReadOnlySpan<byte> input, int width, Span<byte> output, int from, int to)
    {
        for (int i = from; i < to; i++)
        {
            int value = 3 * input[i];
            output[2 * i] = (byte)((value + input[Math.Max(i - 1, 0)] + 1) >> 2);
            output[(2 * i) + 1] = (byte)((value + input[Math.Min(i + 1, width - 1)] + 2) >> 2);
        }
    }

    private static void H2V2FancyScalarRange(
        ReadOnlySpan<byte> nearer,
        ReadOnlySpan<byte> further,
        int width,
        Span<byte> output,
        int from,
        int to
    )
    {
        for (int i = from; i < to; i++)
        {
            int current = (3 * nearer[i]) + further[i];
            int left = Math.Max(i - 1, 0),
                right = Math.Min(i + 1, width - 1);
            output[2 * i] = (byte)(((3 * current) + (3 * nearer[left]) + further[left] + 8) >> 4);
            output[(2 * i) + 1] = (byte)(((3 * current) + (3 * nearer[right]) + further[right] + 7) >> 4);
        }
    }

    private static void CheckFancy2(int nearer, int further, int width, int output)
    {
        CheckWidth(width, 1);
        CheckLength(nearer, width, nameof(nearer));
        CheckLength(further, width, nameof(further));
        CheckLength(output, 2 * width, nameof(output));
    }
}
