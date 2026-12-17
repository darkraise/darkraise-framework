// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_upsampling.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// UpsamplingStage: a plane enlarged 2, 4 or 8 times, each output sample a 5x5 kernel over the input around its source
// sample (border 2, mirrored), clamped to that neighbourhood's range. Highway's MulAdd is fused, as in JxlDct.
internal static class JxlUpsamplingStage
{
    // The plane, width x height, upsampled by 1 << shift and cut to outWidth x outHeight (the next stage's size); the
    // input is released.
    public static float[] Apply(
        float[] plane,
        int width,
        int height,
        int shift,
        int outWidth,
        int outHeight,
        JxlCustomTransform weights,
        JxlDecodeBudget budget,
        CancellationToken cancellationToken
    )
    {
        float[] kernel = Kernel(weights, shift);
        int n = 1 << shift;
        float[] input = JxlStageBorders.Padded(plane, width, height, 2, budget);
        budget.Release(plane);
        float[] output = budget.Allocate<float>((long)outWidth * outHeight, "upsampled plane");
        int stride = width + 4;
        Span<float> window = stackalloc float[25];
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                float min = input[((y + 2) * stride) + x + 2];
                float max = min;
                for (int iy = 0; iy < 5; iy++)
                {
                    int row = ((y + iy) * stride) + x;
                    for (int ix = 0; ix < 5; ix++)
                    {
                        float v = input[row + ix];
                        window[(iy * 5) + ix] = v;
                        min = MathF.Min(v, min);
                        max = MathF.Max(v, max);
                    }
                }

                for (int oy = 0; oy < n; oy++)
                {
                    int ty = (y * n) + oy;
                    if (ty >= outHeight)
                    {
                        break;
                    }

                    for (int ox = 0; ox < n; ox++)
                    {
                        int tx = (x * n) + ox;
                        if (tx >= outWidth)
                        {
                            break;
                        }

                        float result = 0;
                        for (int iy = 0; iy < 5; iy++)
                        {
                            for (int ix = 0; ix < 5; ix++)
                            {
                                result = MathF.FusedMultiplyAdd(
                                    kernel[KernelIndex(n, ox, oy, ix, iy)],
                                    window[(iy * 5) + ix],
                                    result
                                );
                            }
                        }

                        // Avoid overshooting.
                        output[((long)ty * outWidth) + tx] = Math.Clamp(result, min, max);
                    }
                }
            }
        }

        budget.Release(input);
        return output;
    }

    // kernel_[4][4][5][5], filled from the triangle of weights the transform data holds for this factor.
    private static float[] Kernel(JxlCustomTransform data, int shift)
    {
        float[] weights = shift switch
        {
            1 => data.Upsampling2Weights,
            2 => data.Upsampling4Weights,
            3 => data.Upsampling8Weights,
            _ => throw new MalformedFileException($"A JPEG XL upsampling shift of {shift} is outside 1 to 3."),
        };
        int n = 1 << (shift - 1);
        float[] kernel = new float[4 * 4 * 5 * 5];
        for (int i = 0; i < 5 * n; i++)
        {
            for (int j = 0; j < 5 * n; j++)
            {
                int y = Math.Min(i, j);
                int x = Math.Max(i, j);
                kernel[((((j / 5) * 4) + (i / 5)) * 25) + ((j % 5) * 5) + (i % 5)] = weights[
                    (5 * n * y) - (y * (y - 1) / 2) + x - y
                ];
            }
        }

        return kernel;
    }

    // Kernel<N>(x, y, ix, iy), with ix and iy already offset by 2.
    private static int KernelIndex(int n, int x, int y, int ix, int iy)
    {
        int a,
            b,
            c,
            d;
        if (n == 2)
        {
            (a, b, c, d) = (0, 0, y % 2 != 0 ? 4 - iy : iy, x % 2 != 0 ? 4 - ix : ix);
        }
        else if (n == 4)
        {
            a = y % 4 < 2 ? y % 2 : 1 - (y % 2);
            b = x % 4 < 2 ? x % 2 : 1 - (x % 2);
            c = y % 4 < 2 ? iy : 4 - iy;
            d = x % 4 < 2 ? ix : 4 - ix;
        }
        else
        {
            a = y % 8 < 4 ? y % 4 : 3 - (y % 4);
            b = x % 8 < 4 ? x % 4 : 3 - (x % 4);
            c = y % 8 < 4 ? iy : 4 - iy;
            d = x % 8 < 4 ? ix : 4 - ix;
        }

        return (((a * 4) + b) * 25) + (c * 5) + d;
    }
}
