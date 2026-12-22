// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_upsampling.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// UpsamplingStage: a plane enlarged 2, 4 or 8 times, each output sample a 5x5 kernel over the input around its source
// sample (border 2, mirrored), clamped to that neighbourhood's range; 8, 4 or 1 source samples of a row at a time
// (JxlSimd.Width). Highway's MulAdd is fused, as in JxlDct.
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
        float[] input = JxlStageBorders.Padded(plane, width, height, 2, budget);
        budget.Release(plane);
        float[] output = budget.Allocate<float>((long)outWidth * outHeight, "upsampled plane");
        Upsample(input, width, height, 1 << shift, kernel, output, outWidth, outHeight, cancellationToken);
        budget.Release(input);
        return output;
    }

    // input is width x height with a two-sample border; kernel is Kernel's for the factor n.
    public static void Upsample(
        float[] input,
        int width,
        int height,
        int n,
        float[] kernel,
        float[] output,
        int outWidth,
        int outHeight,
        CancellationToken cancellationToken
    )
    {
        SimdWidth simd = JxlSimd.Width;
        for (int y = 0; y < height; y++)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Upsampling, y, cancellationToken);
            int x = 0;
            if (simd == SimdWidth.V256)
            {
                x = Row<JxlLane256>(input, width, y, x, n, kernel, output, outWidth, outHeight);
            }

            if (simd != SimdWidth.Scalar)
            {
                x = Row<JxlLane128>(input, width, y, x, n, kernel, output, outWidth, outHeight);
            }

            Row<JxlScalarLane>(input, width, y, x, n, kernel, output, outWidth, outHeight);
        }
    }

    // The row's source samples from x while a whole lane fits; returns where it stopped.
    private static int Row<T>(
        float[] input,
        int width,
        int y,
        int x,
        int n,
        float[] kernel,
        float[] output,
        int outWidth,
        int outHeight
    )
        where T : unmanaged, IJxlLane<T>
    {
        int stride = width + 4;
        Span<T> window = stackalloc T[25];
        Span<float> results = stackalloc float[JxlSimd.MaxLanes];
        for (; x + T.Count <= width; x += T.Count)
        {
            T min = T.Load(input.AsSpan(((y + 2) * stride) + x + 2));
            T max = min;
            for (int iy = 0; iy < 5; iy++)
            {
                int row = ((y + iy) * stride) + x;
                for (int ix = 0; ix < 5; ix++)
                {
                    T v = T.Load(input.AsSpan(row + ix));
                    window[(iy * 5) + ix] = v;
                    min = T.Min(v, min);
                    max = T.Max(v, max);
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
                    if ((x * n) + ox >= outWidth)
                    {
                        break;
                    }

                    T result = T.Splat(0);
                    for (int iy = 0; iy < 5; iy++)
                    {
                        for (int ix = 0; ix < 5; ix++)
                        {
                            result = T.MulAdd(T.Splat(kernel[KernelIndex(n, ox, oy, ix, iy)]), window[(iy * 5) + ix], result);
                        }
                    }

                    // Avoid overshooting: Math.Clamp's order, value < min, then value > max.
                    T.Store(T.IfLess(result, min, min, T.IfLess(max, result, max, result)), results);
                    for (int lane = 0; lane < T.Count; lane++)
                    {
                        int tx = ((x + lane) * n) + ox;
                        if (tx < outWidth)
                        {
                            output[((long)ty * outWidth) + tx] = results[lane];
                        }
                    }
                }
            }
        }

        return x;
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
