// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/convolve_symmetric5.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// Symmetric5: a 5x5 filter whose weights depend only on the two distances to the centre, in either order.
internal static class JxlSymmetricFilter
{
    private const int Radius = 2;

    // Filters a plane in place and scales the result so that the weights add up to 1. The centre weighs 1 before that,
    // and weights holds, by the distances along and across: 0-1, 1-1, 0-2, 1-2 and 2-2. Samples past an edge are
    // mirrored, the edge sample included. The width is a multiple of 8 and both sides have at least 2 samples.
    public static void Apply(
        float[] plane,
        int width,
        int height,
        ReadOnlySpan<float> weights,
        CancellationToken cancellationToken
    )
    {
        double sum = 1.0 + (4 * (weights[0] + weights[1] + weights[2] + weights[4] + (2 * weights[3])));
        float scale = (float)(1.0 / sum);
        var row = new RowWeights(scale, scale * weights[0], scale * weights[2]);
        var next = new RowWeights(scale * weights[0], scale * weights[1], scale * weights[3]);
        var second = new RowWeights(scale * weights[2], scale * weights[3], scale * weights[4]);

        // The source rows around the one that is written, by their number modulo 5.
        int length = width + (2 * Radius);
        float[] source = new float[5 * length];
        for (int y = 0; y < Radius; y++)
        {
            Keep(plane, width, y, source, length);
        }

        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (y + Radius < height)
            {
                Keep(plane, width, y + Radius, source, length);
            }

            FilterRow(Row(y), Row(y - 1), Row(y + 1), Row(y - 2), Row(y + 2), row, next, second, plane.AsSpan(y * width, width));
        }

        ReadOnlySpan<float> Row(int y)
        {
            int mirrored =
                y < 0 ? -y - 1
                : y < height ? y
                : (2 * height) - 1 - y;
            return source.AsSpan(mirrored % 5 * length, length);
        }
    }

    private static void Keep(float[] plane, int width, int y, float[] source, int length)
    {
        ReadOnlySpan<float> from = plane.AsSpan(y * width, width);
        Span<float> to = source.AsSpan(y % 5 * length, length);
        from.CopyTo(to[Radius..]);
        to[0] = from[1];
        to[1] = from[0];
        to[^2] = from[^1];
        to[^1] = from[^2];
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void FilterRow(
        ReadOnlySpan<float> center,
        ReadOnlySpan<float> above,
        ReadOnlySpan<float> below,
        ReadOnlySpan<float> above2,
        ReadOnlySpan<float> below2,
        in RowWeights row,
        in RowWeights next,
        in RowWeights second,
        Span<float> output
    )
    {
        ref float to = ref MemoryMarshal.GetReference(output);
        for (int x = 0; x < output.Length; x += JxlFloat8.Count)
        {
            // The order of the additions is the reference's.
            JxlFloat8 upper = (row.Sum(center, x) + second.Sum(above2, x)) + next.Sum(above, x);
            JxlFloat8 lower = second.Sum(below2, x) + next.Sum(below, x);
            JxlFloat8.Store(upper + lower, ref to, (nuint)x);
        }
    }

    // The weights of a kernel row: its middle sample, the two beside it and the two outermost.
    private readonly struct RowWeights(float middle, float near, float far)
    {
        private readonly JxlFloat8 _middle = JxlFloat8.Splat(middle);
        private readonly JxlFloat8 _near = JxlFloat8.Splat(near);
        private readonly JxlFloat8 _far = JxlFloat8.Splat(far);

        // The weighted sums of five neighbours each, from a row that starts Radius samples before the picture.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public JxlFloat8 Sum(ReadOnlySpan<float> samples, int x)
        {
            ref float first = ref MemoryMarshal.GetReference(samples);
            var offset = (nuint)x;
            JxlFloat8 outer = _far * (JxlFloat8.Load(ref first, offset) + JxlFloat8.Load(ref first, offset + 4));
            JxlFloat8 inner = _near * (JxlFloat8.Load(ref first, offset + 1) + JxlFloat8.Load(ref first, offset + 3));
            return outer + (inner + (_middle * JxlFloat8.Load(ref first, offset + 2)));
        }
    }
}
