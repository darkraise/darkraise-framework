// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_epf.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// EPF0Stage, EPF1Stage and EPF2Stage: the edge-preserving filter's passes over the three planes, each sample replaced by
// its neighbours' mean weighted by how alike their surroundings are, against the block's inverse sigma. The weight sum
// is divided exactly: libjxl builds with JXL_HIGH_PRECISION (common.h), which selects the division over an approximate
// reciprocal.
internal static class JxlEpfStage
{
    // kMinSigma: a block whose inverse sigma is below this is left as it is.
    private const float MinSigma = -3.90524291751269967465540850526868f;

    // sads_off of EPF0: the twelve neighbours, row and column offsets.
    private static ReadOnlySpan<int> Pass0Rows => [-2, -1, -1, -1, 0, 0, 0, 0, 1, 1, 1, 2];

    private static ReadOnlySpan<int> Pass0Cols => [0, -1, 0, 1, -2, -1, 1, 2, -1, 0, 1, 0];

    // plus_off: the five samples whose differences make a SAD.
    private static ReadOnlySpan<int> PlusRows => [0, -1, 0, 1, 0];

    private static ReadOnlySpan<int> PlusCols => [0, 0, -1, 0, 1];

    // The passes the frame's iteration count asks for, in the pipeline's order: EPF0 for three, EPF1 for one or more,
    // EPF2 for two or more. sigma holds each block's inverse sigma, xBlocks apart.
    public static void Apply(
        JxlLoopFilter filter,
        float[] sigma,
        int xBlocks,
        float[][] planes,
        int width,
        int height,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        if (filter.EpfIterations >= 3)
        {
            Pass0(filter, sigma, xBlocks, planes, width, height, budget, cancellationToken);
        }

        if (filter.EpfIterations >= 1)
        {
            Pass1(filter, sigma, xBlocks, planes, width, height, budget, cancellationToken);
        }

        if (filter.EpfIterations >= 2)
        {
            Pass2(filter, sigma, xBlocks, planes, width, height, budget, cancellationToken);
        }
    }

    // The SAD multiplier of a sample: the border one on a block's first and last rows and columns.
    private static float SadMul(int x, int y, float sm, float bsm) => y % 8 is 0 or 7 || x % 8 is 0 or 7 ? bsm : sm;

    // Weight: max(0, sad * invSigma + 1).
    private static float Weight(float sad, float invSigma) => Math.Max(MathF.FusedMultiplyAdd(sad, invSigma, 1.0f), 0f);

    private static void Pass0(
        JxlLoopFilter filter,
        float[] sigma,
        int xBlocks,
        float[][] planes,
        int width,
        int height,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        const int border = 3;
        int stride = width + (2 * border);
        float[][] input = [.. planes.Take(3).Select(plane => JxlStageBorders.Padded(plane, width, height, border, budget))];
        float sm = (float)(filter.EpfPass0SigmaScale * 1.65);
        float bsm = sm * filter.EpfBorderSadMul;
        Span<float> sads = stackalloc float[12];
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int rowSigma = (y / 8) * xBlocks;
            for (int x = 0; x < width; x++)
            {
                int center = ((y + border) * stride) + x + border;
                float blockSigma = sigma[rowSigma + (x / 8)];
                if (blockSigma < MinSigma)
                {
                    Copy(planes, input, center, (y * width) + x);
                    continue;
                }

                float invSigma = blockSigma * SadMul(x, y, sm, bsm);
                sads.Clear();
                for (int c = 0; c < 3; c++)
                {
                    float[] p = input[c];
                    float scale = filter.EpfChannelScale[c];
                    for (int i = 0; i < 12; i++)
                    {
                        int neighbour = center + (Pass0Rows[i] * stride) + Pass0Cols[i];
                        float sad = 0;
                        for (int k = 0; k < 5; k++)
                        {
                            int offset = (PlusRows[k] * stride) + PlusCols[k];
                            sad += MathF.Abs(p[center + offset] - p[neighbour + offset]);
                        }

                        sads[i] = MathF.FusedMultiplyAdd(sad, scale, sads[i]);
                    }
                }

                float w = 1;
                float sx = input[0][center];
                float sy = input[1][center];
                float sb = input[2][center];
                for (int i = 0; i < 12; i++)
                {
                    int neighbour = center + (Pass0Rows[i] * stride) + Pass0Cols[i];
                    Add(input, neighbour, Weight(sads[i], invSigma), ref w, ref sx, ref sy, ref sb);
                }

                Store(planes, (y * width) + x, w, sx, sy, sb);
            }
        }

        Release(input, budget);
    }

    private static void Pass1(
        JxlLoopFilter filter,
        float[] sigma,
        int xBlocks,
        float[][] planes,
        int width,
        int height,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        const int border = 2;
        int s = width + (2 * border);
        float[][] input = [.. planes.Take(3).Select(plane => JxlStageBorders.Padded(plane, width, height, border, budget))];
        const float sm = 1.65f;
        float bsm = sm * filter.EpfBorderSadMul;
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int rowSigma = (y / 8) * xBlocks;
            for (int x = 0; x < width; x++)
            {
                int o = ((y + border) * s) + x + border;
                float blockSigma = sigma[rowSigma + (x / 8)];
                if (blockSigma < MinSigma)
                {
                    Copy(planes, input, o, (y * width) + x);
                    continue;
                }

                float invSigma = blockSigma * SadMul(x, y, sm, bsm);
                float sad0 = 0;
                float sad1 = 0;
                float sad2 = 0;
                float sad3 = 0;
                for (int c = 0; c < 3; c++)
                {
                    // pXY: column x - 2, row y - 2 around the sample (p22).
                    float[] p = input[c];
                    float p20 = p[o - (2 * s)];
                    float p21 = p[o - s];
                    float p11 = p[o - s - 1];
                    float p31 = p[o - s + 1];
                    float p02 = p[o - 2];
                    float p12 = p[o - 1];
                    float p22 = p[o];
                    float p32 = p[o + 1];
                    float p42 = p[o + 2];
                    float p13 = p[o + s - 1];
                    float p23 = p[o + s];
                    float p33 = p[o + s + 1];
                    float p24 = p[o + (2 * s)];
                    float sad0c = MathF.Abs(p20 - p21);
                    float sad1c = MathF.Abs(p11 - p21);
                    float sad2c = MathF.Abs(p31 - p21);
                    sad1c += MathF.Abs(p02 - p12);
                    sad0c += MathF.Abs(p11 - p12);
                    float t = MathF.Abs(p12 - p22);
                    sad1c += t;
                    sad2c += t;
                    t = MathF.Abs(p22 - p21);
                    float sad3c = t;
                    sad0c += t;
                    sad0c += MathF.Abs(p31 - p32);
                    t = MathF.Abs(p22 - p32);
                    sad1c += t;
                    sad2c += t;
                    sad2c += MathF.Abs(p42 - p32);
                    sad3c += MathF.Abs(p13 - p12);
                    t = MathF.Abs(p22 - p23);
                    sad0c += t;
                    sad3c += t;
                    sad1c += MathF.Abs(p13 - p23);
                    sad2c += MathF.Abs(p33 - p23);
                    sad3c += MathF.Abs(p33 - p32);
                    sad3c += MathF.Abs(p24 - p23);
                    float scale = filter.EpfChannelScale[c];
                    sad0 = MathF.FusedMultiplyAdd(sad0c, scale, sad0);
                    sad1 = MathF.FusedMultiplyAdd(sad1c, scale, sad1);
                    sad2 = MathF.FusedMultiplyAdd(sad2c, scale, sad2);
                    sad3 = MathF.FusedMultiplyAdd(sad3c, scale, sad3);
                }

                float w = 1;
                float sx = input[0][o];
                float sy = input[1][o];
                float sb = input[2][o];
                Add(input, o - s, Weight(sad0, invSigma), ref w, ref sx, ref sy, ref sb);
                Add(input, o - 1, Weight(sad1, invSigma), ref w, ref sx, ref sy, ref sb);
                Add(input, o + 1, Weight(sad2, invSigma), ref w, ref sx, ref sy, ref sb);
                Add(input, o + s, Weight(sad3, invSigma), ref w, ref sx, ref sy, ref sb);
                Store(planes, (y * width) + x, w, sx, sy, sb);
            }
        }

        Release(input, budget);
    }

    private static void Pass2(
        JxlLoopFilter filter,
        float[] sigma,
        int xBlocks,
        float[][] planes,
        int width,
        int height,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        const int border = 1;
        int s = width + (2 * border);
        float[][] input = [.. planes.Take(3).Select(plane => JxlStageBorders.Padded(plane, width, height, border, budget))];
        float sm = (float)(filter.EpfPass2SigmaScale * 1.65);
        float bsm = sm * filter.EpfBorderSadMul;
        float scaleX = filter.EpfChannelScale[0];
        float scaleY = filter.EpfChannelScale[1];
        float scaleB = filter.EpfChannelScale[2];
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int rowSigma = (y / 8) * xBlocks;
            for (int x = 0; x < width; x++)
            {
                int o = ((y + border) * s) + x + border;
                float blockSigma = sigma[rowSigma + (x / 8)];
                if (blockSigma < MinSigma)
                {
                    Copy(planes, input, o, (y * width) + x);
                    continue;
                }

                float invSigma = blockSigma * SadMul(x, y, sm, bsm);
                float rx = input[0][o];
                float ry = input[1][o];
                float rb = input[2][o];
                float w = 1;
                float sx = rx;
                float sy = ry;
                float sb = rb;
                foreach (int n in (ReadOnlySpan<int>)[o - s, o - 1, o + 1, o + s])
                {
                    float sad = MathF.Abs(input[0][n] - rx) * scaleX;
                    sad = MathF.FusedMultiplyAdd(MathF.Abs(input[1][n] - ry), scaleY, sad);
                    sad = MathF.FusedMultiplyAdd(MathF.Abs(input[2][n] - rb), scaleB, sad);
                    Add(input, n, Weight(sad, invSigma), ref w, ref sx, ref sy, ref sb);
                }

                Store(planes, (y * width) + x, w, sx, sy, sb);
            }
        }

        Release(input, budget);
    }

    // AddPixel.
    private static void Add(float[][] input, int at, float weight, ref float w, ref float sx, ref float sy, ref float sb)
    {
        w += weight;
        sx = MathF.FusedMultiplyAdd(weight, input[0][at], sx);
        sy = MathF.FusedMultiplyAdd(weight, input[1][at], sy);
        sb = MathF.FusedMultiplyAdd(weight, input[2][at], sb);
    }

    private static void Store(float[][] planes, int at, float w, float sx, float sy, float sb)
    {
        float inverse = 1.0f / w;
        planes[0][at] = sx * inverse;
        planes[1][at] = sy * inverse;
        planes[2][at] = sb * inverse;
    }

    private static void Release(float[][] input, JxlDecodeBudget budget)
    {
        foreach (float[] plane in input)
        {
            budget.Release(plane);
        }
    }

    private static void Copy(float[][] planes, float[][] input, int from, int at)
    {
        planes[0][at] = input[0][from];
        planes[1][at] = input[1][from];
        planes[2][at] = input[2][from];
    }
}
