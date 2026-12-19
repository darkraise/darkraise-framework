// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComTrQuant.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

// One 1-D pass of the inverse DCT (HM's partialButterflyInverse8 to 32 with its round, shift and clip): line j reads
// source[j + i * size] for i in 0..size-1 and writes row j of target. The vector paths sum M_n[i][k] * input over the
// line's non-zero inputs, 4 or 8 outputs k at a time; every partial sum stays below 2^27 (HevcInverseTransform), so
// they give the butterflies' integers. The 4-point DCT and the DST stay scalar.
internal static class HevcTransformSimd
{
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
        if (size < 8)
        {
            PassScalar(source, target, size, shift, minimum, maximum);
            return;
        }

        ReadOnlySpan<int> matrix = HevcInverseTransform.Matrix(size);
        Span<int> inputs = stackalloc int[size];
        var add = Vector128.Create(1 << (shift - 1));
        var low = Vector128.Create(minimum);
        var high = Vector128.Create(maximum);
        for (int line = 0; line < size; line++)
        {
            int last = Gather(source, line, size, inputs);
            Span<int> row = target.Slice(line * size, size);
            for (int k = 0; k < size; k += 4)
            {
                Vector128<int> sum = Vector128<int>.Zero;
                for (int i = 0; i <= last; i++)
                {
                    if (inputs[i] != 0)
                        sum += Vector128.Create(inputs[i]) * Vector128.Create(matrix.Slice((i * size) + k, 4));
                }

                Vector128.Clamp(Vector128.ShiftRightArithmetic(sum + add, shift), low, high).CopyTo(row[k..]);
            }
        }
    }

    internal static void PassV256(ReadOnlySpan<int> source, Span<int> target, int size, int shift, int minimum, int maximum)
    {
        if (size < 8)
        {
            PassV128(source, target, size, shift, minimum, maximum);
            return;
        }

        ReadOnlySpan<int> matrix = HevcInverseTransform.Matrix(size);
        Span<int> inputs = stackalloc int[size];
        var add = Vector256.Create(1 << (shift - 1));
        var low = Vector256.Create(minimum);
        var high = Vector256.Create(maximum);
        for (int line = 0; line < size; line++)
        {
            int last = Gather(source, line, size, inputs);
            Span<int> row = target.Slice(line * size, size);
            for (int k = 0; k < size; k += 8)
            {
                Vector256<int> sum = Vector256<int>.Zero;
                for (int i = 0; i <= last; i++)
                {
                    if (inputs[i] != 0)
                        sum += Vector256.Create(inputs[i]) * Vector256.Create(matrix.Slice((i * size) + k, 8));
                }

                Vector256.Clamp(Vector256.ShiftRightArithmetic(sum + add, shift), low, high).CopyTo(row[k..]);
            }
        }
    }

    // Line j's inputs in order; returns the index of the last non-zero one, or -1.
    private static int Gather(ReadOnlySpan<int> source, int line, int size, Span<int> inputs)
    {
        int last = -1;
        for (int i = 0; i < size; i++)
        {
            int value = source[line + (i * size)];
            inputs[i] = value;
            if (value != 0)
                last = i;
        }

        return last;
    }
}
