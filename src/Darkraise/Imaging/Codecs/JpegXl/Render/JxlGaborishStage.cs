// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_gaborish.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// GaborishStage: each of the three planes through a symmetric 3x3 kernel, its weights normalised to sum to one.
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
        for (int c = 0; c < 3; c++)
        {
            float w0 = 1;
            float w1 = filter.GaborishWeights[2 * c];
            float w2 = filter.GaborishWeights[(2 * c) + 1];
            float mul = 1.0f / (w0 + (4 * (w1 + w2)));
            w0 *= mul;
            w1 *= mul;
            w2 *= mul;
            float[] input = JxlStageBorders.Padded(planes[c], width, height, 1, budget);
            float[] output = planes[c];
            int stride = width + 2;
            for (int y = 0; y < height; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int m = ((y + 1) * stride) + 1;
                int t = m - stride;
                int b = m + stride;
                for (int x = 0; x < width; x++)
                {
                    float sum0 = input[m + x];
                    float sum1 = (input[m + x - 1] + input[m + x + 1]) + (input[t + x] + input[b + x]);
                    float sum2 = (input[t + x - 1] + input[t + x + 1]) + (input[b + x - 1] + input[b + x + 1]);
                    output[(y * width) + x] = MathF.FusedMultiplyAdd(sum2, w2, MathF.FusedMultiplyAdd(sum1, w1, sum0 * w0));
                }
            }

            budget.Release(input);
        }
    }
}
