// Origin: https://vcgit.hhi.fraunhofer.de/jvet/HM/-/tree/HM-18.0 source/Lib/TLibCommon/TComTrQuant.cpp, source/Lib/TLibCommon/TComRom.cpp
// Version: HM-18.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

// The scaled-coefficient-to-residual stage of 8.6.4.2 as HM's xITrMxN computes it: a column pass clipped to the
// 16-bit coefficient range, then a row pass clipped to a 16-bit residual; the DST for 4x4 intra luma; transform skip.
// Blocks are square and row-major. Without extended_precision_processing_flag (a range extension, refused by D2) the
// dynamic range is 15 bits at every depth.
internal static class HevcInverseTransform
{
    internal const int MaxLog2Size = 5;

    private const int MatrixShift = 6;
    private const int DynamicRange = 15;

    // transMatrix of 8.6.4.2, [row m * 32 + column n]; the n-point matrix is rows
    // 0, 32/n, 2*32/n, ... of it, columns 0 to n-1.
    private static readonly int[] s_matrix = BuildMatrix();

    private static readonly int[][] s_matrices = [Square(4), Square(8), Square(16), Square(32)];

    // The 4x4 DST matrix of 8.6.4.2.
    private static ReadOnlySpan<int> Dst4 => [29, 55, 74, 84, 74, 74, 0, -74, 84, -29, -74, 55, 55, -84, 74, -29];

    internal static void Inverse(ReadOnlySpan<int> coefficients, Span<int> residual, int log2Size, bool dst, int bitDepth)
    {
        int size = 1 << log2Size;
        int count = size * size;
        Span<int> intermediate = stackalloc int[count];
        int firstShift = MatrixShift + 1;
        int secondShift = MatrixShift + DynamicRange - 1 - bitDepth;
        int low = -(1 << DynamicRange);
        int high = (1 << DynamicRange) - 1;
        if (dst)
        {
            Span<int> sums = stackalloc int[size];
            Pass(coefficients[..count], intermediate, size, true, firstShift, low, high, sums);
            Pass(intermediate, residual[..count], size, true, secondShift, short.MinValue, short.MaxValue, sums);
            return;
        }

        HevcTransformSimd.Pass(coefficients[..count], intermediate, size, firstShift, low, high);
        HevcTransformSimd.Pass(intermediate, residual[..count], size, secondShift, short.MinValue, short.MaxValue);
    }

    // One DCT pass as HM computes it, through its butterflies: the scalar path of HevcTransformSimd.Pass.
    internal static void DctPass(ReadOnlySpan<int> source, Span<int> target, int size, int shift, int minimum, int maximum)
    {
        Span<int> sums = stackalloc int[size];
        Pass(source, target, size, false, shift, minimum, maximum, sums);
    }

    // The n-point matrix M_n[i][k] at [i * n + k]: rows 0, 32/n, 2*32/n, ... of transMatrix, columns 0 to n-1.
    internal static ReadOnlySpan<int> Matrix(int size) => s_matrices[int.Log2(size) - 2];

    // xITransformSkip without rotation (a range extension): tsShift and bdShift of 8.6.4.2 folded into one shift.
    internal static void TransformSkip(ReadOnlySpan<int> coefficients, Span<int> residual, int log2Size, int bitDepth)
    {
        int count = 1 << (2 * log2Size);
        int shift = DynamicRange - bitDepth - log2Size;
        int offset = shift == 0 ? 0 : 1 << (shift - 1);
        for (int i = 0; i < count; i++)
            residual[i] = (coefficients[i] + offset) >> shift;
    }

    // One 1-D pass. Line j's inputs are source[j + i * size] for i in 0..size-1; its outputs go to row j of target, so
    // the column pass writes its result transposed and the row pass reads it back in the same pattern.
    private static void Pass(
        ReadOnlySpan<int> source,
        Span<int> target,
        int size,
        bool dst,
        int shift,
        int minimum,
        int maximum,
        Span<int> sums
    )
    {
        int add = 1 << (shift - 1);
        for (int line = 0; line < size; line++)
        {
            if (dst)
                Sine(source, line, size, sums);
            else
                Butterfly(source, line, size, size, sums);
            Span<int> row = target.Slice(line * size, size);
            for (int k = 0; k < size; k++)
                row[k] = Math.Clamp((sums[k] + add) >> shift, minimum, maximum);
        }
    }

    // sums[k] = sum over i of M_n[i][k] * source[offset + i * stride]: the even rows are the n/2-point transform, the
    // odd rows give the antisymmetric half (HM's partialButterflyInverse4 to 32 unrolled per size). Every partial sum
    // stays below 2^27, so any summation order gives HM's integers.
    private static void Butterfly(ReadOnlySpan<int> source, int offset, int stride, int n, Span<int> sums)
    {
        if (n == 1)
        {
            sums[0] = s_matrix[0] * source[offset];
            return;
        }

        int half = n >> 1;
        int rowStep = (32 / n) * 32;
        Butterfly(source, offset, stride * 2, half, sums);
        for (int k = 0; k < half; k++)
        {
            int odd = 0;
            for (int i = 1; i < n; i += 2)
                odd += s_matrix[(i * rowStep) + k] * source[offset + (i * stride)];
            sums[n - 1 - k] = odd;
        }

        for (int k = 0; k < half; k++)
        {
            int even = sums[k];
            int odd = sums[n - 1 - k];
            sums[k] = even + odd;
            sums[n - 1 - k] = even - odd;
        }
    }

    // HM's fastInverseDst.
    private static void Sine(ReadOnlySpan<int> source, int offset, int stride, Span<int> sums)
    {
        ReadOnlySpan<int> matrix = Dst4;
        for (int k = 0; k < 4; k++)
        {
            int sum = 0;
            for (int i = 0; i < 4; i++)
                sum += matrix[(i * 4) + k] * source[offset + (i * stride)];
            sums[k] = sum;
        }
    }

    private static int[] Square(int size)
    {
        int[] matrix = new int[size * size];
        int rowStep = 32 / size;
        for (int i = 0; i < size; i++)
            s_matrix.AsSpan(i * rowStep * 32, size).CopyTo(matrix.AsSpan(i * size, size));
        return matrix;
    }

    // Each entry is the integer of 8.6.4.2 for cos(pi * (2n + 1) * m / 64), signed as the cosine: the angle folds
    // to k in 0..32, and the magnitude of k = (2j + 1) * 2^t is the j-th entry of the t-th coefficient list below.
    private static int[] BuildMatrix()
    {
        int[][] magnitudes =
        [
            [90, 90, 88, 85, 82, 78, 73, 67, 61, 54, 46, 38, 31, 22, 13, 4],
            [90, 87, 80, 70, 57, 43, 25, 9],
            [89, 75, 50, 18],
            [83, 36],
            [64],
        ];
        int[] matrix = new int[32 * 32];
        for (int m = 0; m < 32; m++)
        {
            for (int n = 0; n < 32; n++)
            {
                int k = ((2 * n) + 1) * m % 128;
                int sign = 1;
                if (k > 64)
                    k = 128 - k;
                if (k > 32)
                {
                    k = 64 - k;
                    sign = -1;
                }

                int magnitude = k == 0 ? 64 : magnitudes[int.TrailingZeroCount(k)][k >> (int.TrailingZeroCount(k) + 1)];
                matrix[(m * 32) + n] = sign * magnitude;
            }
        }

        return matrix;
    }
}
