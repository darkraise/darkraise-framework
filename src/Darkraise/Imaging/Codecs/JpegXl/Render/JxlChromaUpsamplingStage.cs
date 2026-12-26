// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_chroma_upsampling.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// HorizontalChromaUpsamplingStage, then VerticalChromaUpsamplingStage, for one subsampled channel: each sample becomes
// two, three quarters of it and a quarter of its neighbour on that side, the borders mirrored (JxlStageBorders). The
// result is cut to the frame's width and height.
internal static class JxlChromaUpsamplingStage
{
    // The plane, width x height, upsampled by 2 across when hshift is 1 and down when vshift is 1, cut to
    // outWidth x outHeight; the plane itself when neither is set. The input is released once replaced.
    public static float[] Apply(
        float[] plane,
        int width,
        int height,
        int hshift,
        int vshift,
        int outWidth,
        int outHeight,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        if (hshift != 0)
        {
            int across = Math.Min(2 * width, outWidth);
            float[] wide = budget.Allocate<float>((long)across * height, "float plane");
            for (int y = 0; y < height; y++)
            {
                JxlCheckpoints.Check(JxlCheckpoint.ChromaUpsampling, y, cancellationToken);
                int row = y * width;
                int target = y * across;
                for (int x = 0; x < width; x++)
                {
                    float current = plane[row + x] * 0.75f;
                    float prev = plane[row + JxlStageBorders.Mirror(x - 1, width)];
                    float next = plane[row + JxlStageBorders.Mirror(x + 1, width)];
                    if (2 * x < across)
                    {
                        wide[target + (2 * x)] = MathF.FusedMultiplyAdd(0.25f, prev, current);
                    }

                    if ((2 * x) + 1 < across)
                    {
                        wide[target + (2 * x) + 1] = MathF.FusedMultiplyAdd(0.25f, next, current);
                    }
                }
            }

            budget.Release(plane);
            plane = wide;
            width = across;
        }

        if (vshift != 0)
        {
            int down = Math.Min(2 * height, outHeight);
            float[] tall = budget.Allocate<float>((long)width * down, "float plane");
            for (int y = 0; y < height; y++)
            {
                JxlCheckpoints.Check(JxlCheckpoint.ChromaUpsampling, y, cancellationToken);
                int top = JxlStageBorders.Mirror(y - 1, height) * width;
                int mid = y * width;
                int bottom = JxlStageBorders.Mirror(y + 1, height) * width;
                for (int x = 0; x < width; x++)
                {
                    float scaled = plane[mid + x] * 0.75f;
                    if (2 * y < down)
                    {
                        tall[(2 * y * width) + x] = MathF.FusedMultiplyAdd(plane[top + x], 0.25f, scaled);
                    }

                    if ((2 * y) + 1 < down)
                    {
                        tall[(((2 * y) + 1) * width) + x] = MathF.FusedMultiplyAdd(plane[bottom + x], 0.25f, scaled);
                    }
                }
            }

            budget.Release(plane);
            plane = tall;
        }

        return plane;
    }
}
