// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/compressed_dc.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Frames;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// DequantDC and AdaptiveDCSmoothing over the DC image, three planes X, Y, B of width x height blocks; a subsampled
// channel fills the top left of its plane at its own size.
internal static class JxlDcDequant
{
    private const float W1 = 0.20345139757231578f;
    private const float W2 = 0.0334829185968739f;
    private const float W0 = 1.0f - (4.0f * (W1 + W2));

    // DequantDC: the quantised Y, X and B planes of a DC group (modular channels 0, 1 and 2, each groupWidth wide
    // shifted by its channel's subsampling) into the DC image at (x0, y0), with the chroma-from-luma DC factors when no
    // channel is subsampled, and each block's DC context into quantDc.
    public static void Dequantize(
        float[][] dc,
        byte[] quantDc,
        int stride,
        int x0,
        int y0,
        int groupWidth,
        int groupHeight,
        int[] quantY,
        int[] quantX,
        int[] quantB,
        float[] dcFactors,
        float mul,
        float[] cflFactors,
        JxlBlockContextMap blockContext,
        JxlChromaSubsampling subsampling
    )
    {
        if (subsampling.Is444)
        {
            float facX = dcFactors[0] * mul;
            float facY = dcFactors[1] * mul;
            float facB = dcFactors[2] * mul;
            float cflX = cflFactors[0];
            float cflB = cflFactors[2];
            for (int y = 0; y < groupHeight; y++)
            {
                int row = ((y0 + y) * stride) + x0;
                int input = y * groupWidth;
                for (int x = 0; x < groupWidth; x++)
                {
                    float inX = quantX[input + x] * facX;
                    float inY = quantY[input + x] * facY;
                    float inB = quantB[input + x] * facB;
                    dc[1][row + x] = inY;
                    dc[0][row + x] = MathF.FusedMultiplyAdd(inY, cflX, inX);
                    dc[2][row + x] = MathF.FusedMultiplyAdd(inY, cflB, inB);
                }
            }
        }
        else
        {
            int[][] quant = [quantX, quantY, quantB];
            foreach (int c in (ReadOnlySpan<int>)[1, 0, 2])
            {
                int hshift = subsampling.HShift(c);
                int vshift = subsampling.VShift(c);
                int width = groupWidth >> hshift;
                float fac = dcFactors[c] * mul;
                for (int y = 0; y < groupHeight >> vshift; y++)
                {
                    int row = (((y0 >> vshift) + y) * stride) + (x0 >> hshift);
                    for (int x = 0; x < width; x++)
                    {
                        dc[c][row + x] = quant[c][(y * width) + x] * fac;
                    }
                }
            }
        }

        var thresholds = blockContext.DcThresholds;
        int widthX = groupWidth >> subsampling.HShift(0);
        int widthY = groupWidth >> subsampling.HShift(1);
        int widthB = groupWidth >> subsampling.HShift(2);
        for (int y = 0; y < groupHeight; y++)
        {
            int row = ((y0 + y) * stride) + x0;
            int inputX = (y >> subsampling.VShift(0)) * widthX;
            int inputY = (y >> subsampling.VShift(1)) * widthY;
            int inputB = (y >> subsampling.VShift(2)) * widthB;
            for (int x = 0; x < groupWidth; x++)
            {
                if (blockContext.NumDcCtxs <= 1)
                {
                    quantDc[row + x] = 0;
                    continue;
                }

                int bucketX = Bucket(thresholds[0], quantX[inputX + (x >> subsampling.HShift(0))]);
                int bucketY = Bucket(thresholds[1], quantY[inputY + (x >> subsampling.HShift(1))]);
                int bucketB = Bucket(thresholds[2], quantB[inputB + (x >> subsampling.HShift(2))]);
                int bucket = bucketX;
                bucket *= thresholds[2].Length + 1;
                bucket += bucketB;
                bucket *= thresholds[1].Length + 1;
                bucket += bucketY;
                quantDc[row + x] = (byte)bucket;
            }
        }
    }

    // AdaptiveDCSmoothing: each inner DC sample moved toward its neighbours' weighted mean, less where the three
    // channels' mean differs from it by more than a quarter of a quantisation step.
    public static float[][] Smooth(float[] dcFactors, float[][] dc, int width, int height, Func<long, float[]> allocate)
    {
        if (height <= 2 || width <= 2)
        {
            return dc;
        }

        var smoothed = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            smoothed[c] = allocate((long)width * height);
            Array.Copy(dc[c], 0, smoothed[c], 0, width);
            Array.Copy(dc[c], (height - 1) * width, smoothed[c], (height - 1) * width, width);
        }

        Span<float> mc = stackalloc float[3];
        Span<float> sm = stackalloc float[3];
        for (int y = 1; y < height - 1; y++)
        {
            int row = y * width;
            for (int c = 0; c < 3; c++)
            {
                smoothed[c][row] = dc[c][row];
                smoothed[c][row + width - 1] = dc[c][row + width - 1];
            }

            for (int x = 1; x < width - 1; x++)
            {
                float gap = 0.5f;
                for (int c = 0; c < 3; c++)
                {
                    float[] plane = dc[c];
                    int at = row + x;
                    float tl = plane[at - width - 1];
                    float tc = plane[at - width];
                    float tr = plane[at - width + 1];
                    float ml = plane[at - 1];
                    mc[c] = plane[at];
                    float mr = plane[at + 1];
                    float bl = plane[at + width - 1];
                    float bc = plane[at + width];
                    float br = plane[at + width + 1];
                    float corner = (tl + tr) + (bl + br);
                    float side = (ml + mr) + (tc + bc);
                    sm[c] = MathF.FusedMultiplyAdd(corner, W2, MathF.FusedMultiplyAdd(side, W1, mc[c] * W0));
                    gap = MathF.Max(gap, MathF.Abs((mc[c] - sm[c]) / dcFactors[c]));
                }

                float factor = MathF.FusedMultiplyAdd(-4.0f, gap, 3.0f);
                factor = factor < 0 ? 0 : factor;
                for (int c = 0; c < 3; c++)
                {
                    smoothed[c][row + x] = MathF.FusedMultiplyAdd(sm[c] - mc[c], factor, mc[c]);
                }
            }
        }

        return smoothed;
    }

    private static int Bucket(int[] thresholds, int value)
    {
        int bucket = 0;
        foreach (int t in thresholds)
        {
            if (value > t)
            {
                bucket++;
            }
        }

        return bucket;
    }
}
