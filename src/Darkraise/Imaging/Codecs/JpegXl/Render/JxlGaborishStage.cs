// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_gaborish.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// GaborishStage: each of the three planes through a symmetric 3x3 kernel, its weights normalised to sum to one; each row
// 8, 4 or 1 samples at a time (JxlSimd.Width).
internal static class JxlGaborishStage
{
    public static void Apply(
        JxlLoopFilter filter,
        float[][] planes,
        int width,
        int height,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        float[] input = budget.Allocate<float>(JxlStageBorders.BandSize(width, height, 1), "filter band");
        for (int c = 0; c < 3; c++)
        {
            float w0 = 1;
            float w1 = filter.GaborishWeights[2 * c];
            float w2 = filter.GaborishWeights[(2 * c) + 1];
            float mul = 1.0f / (w0 + (4 * (w1 + w2)));
            w0 *= mul;
            w1 *= mul;
            w2 *= mul;
            for (int first = 0; first < height; first += JxlStageBorders.BandRows)
            {
                JxlStageBorders.PadBand(planes[c], width, height, 1, first, input);
                int rows = Math.Min(JxlStageBorders.BandRows, height - first);
                Filter(input, planes[c], width, rows, w0, w1, w2, cancellationToken, first);
            }
        }

        budget.Release(input);
    }

    // Rows of one plane from first on: input is width x height with a one-sample border, output as wide without one.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Filter(
        float[] input,
        float[] output,
        int width,
        int height,
        float w0,
        float w1,
        float w2,
        CancellationToken cancellationToken,
        int first = 0
    )
    {
        SimdWidth simd = JxlSimd.Width;
        int stride = width + 2;
        for (int y = 0; y < height; y++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Gaborish, first + y, cancellationToken);
            int m = ((y + 1) * stride) + 1;
            int o = (first + y) * width;
            int x = 0;
            if (simd == SimdWidth.V256)
            {
                x = Row<JxlLane256>(input, m, stride, output, o, x, width, w0, w1, w2);
            }

            if (simd != SimdWidth.Scalar)
            {
                x = Row<JxlLane128>(input, m, stride, output, o, x, width, w0, w1, w2);
            }

            Row<JxlScalarLane>(input, m, stride, output, o, x, width, w0, w1, w2);
        }
    }

    // The row's samples from x while a whole lane fits; returns where it stopped.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int Row<T>(
        float[] input,
        int m,
        int stride,
        float[] output,
        int o,
        int x,
        int width,
        float w0,
        float w1,
        float w2
    )
        where T : unmanaged, IJxlLane<T>
    {
        T weight0 = T.Splat(w0);
        T weight1 = T.Splat(w1);
        T weight2 = T.Splat(w2);
        int t = m - stride;
        int b = m + stride;
        for (; x + T.Count <= width; x += T.Count)
        {
            T sum0 = Get<T>(input, m + x);
            T sum1 = (Get<T>(input, m + x - 1) + Get<T>(input, m + x + 1)) + (Get<T>(input, t + x) + Get<T>(input, b + x));
            T sum2 =
                (Get<T>(input, t + x - 1) + Get<T>(input, t + x + 1)) + (Get<T>(input, b + x - 1) + Get<T>(input, b + x + 1));
            T.Store(T.MulAdd(sum2, weight2, T.MulAdd(sum1, weight1, sum0 * weight0)), output.AsSpan(o + x));
        }

        return x;
    }

    private static T Get<T>(float[] array, int offset)
        where T : unmanaged, IJxlLane<T> => T.Load(array.AsSpan(offset));
}
