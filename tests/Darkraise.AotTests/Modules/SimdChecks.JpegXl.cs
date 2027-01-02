using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Render;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// The JPEG XL decoder's kernels (D13): each runs its entry point forced to the scalar, 128-bit and 256-bit paths on
// seeded inputs and must give the scalar result bit for bit, whole buffers included (nothing written outside the
// range, the DCT's overwritten input too). Row lengths cross each lane width, and the filters' and curves' inputs hold
// zeros of both signs, infinities, NaN, subnormals and the values at each curve's branch. NaN is compared as NaN: its
// payload is not a value.
internal static partial class SimdChecks
{
    private const string JxlModule = "Imaging/Codecs/JpegXl/Simd";
    private static readonly SimdWidth[] JxlWidths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256];
    private static readonly int[] JxlLengths = [1, 3, 4, 5, 7, 8, 9, 15, 16, 17, 31, 33];

    private static readonly float[] JxlSpecials =
    [
        0f,
        -0f,
        float.NaN,
        float.PositiveInfinity,
        float.NegativeInfinity,
        float.Epsilon,
        -float.Epsilon,
        1e-38f,
        1e30f,
        -1e30f,
        0.0031308f,
        1e-4f,
        0.018f,
        1e-5f,
        1.0f / 12,
        1f,
        -1f,
    ];

    private static void RegisterJpegXl(List<Check> checks)
    {
        checks.Add(new(JxlModule, "simd JxlDct.ScaledIdct", JxlScaledIdct));
        checks.Add(new(JxlModule, "simd JxlDct.ScaledDct", JxlScaledDct));
        checks.Add(new(JxlModule, "simd JxlGaborishStage.Filter", JxlGaborish));
        checks.Add(new(JxlModule, "simd JxlEpfStage.Filter", JxlEpf));
        checks.Add(new(JxlModule, "simd JxlImageOutput.WriteBytes", JxlWriteBytes));
        checks.Add(new(JxlModule, "simd JxlGroupDecoder.Dequantize", JxlDequantize));
        checks.Add(new(JxlModule, "simd JxlUpsamplingStage.Upsample", JxlUpsampling));
        checks.Add(new(JxlModule, "simd JxlXybStage.Convert", JxlXyb));
        checks.Add(new(JxlModule, "simd JxlYCbCrStage.Convert", JxlYCbCr));
        checks.Add(new(JxlModule, "simd JxlFromLinearStage.Encode", JxlFromLinear));
        checks.Add(new(JxlModule, "simd JxlFromLinearStage.EncodeHlg", JxlFromLinearHlg));
    }

    private static void JxlAgree(CheckContext context, string label, Func<long[]> run)
    {
        long[]? scalar = null;
        foreach (SimdWidth width in JxlWidths)
        {
            long[] result;
            using (JxlSimd.Force(width))
                result = run();
            scalar ??= result;
            context.Require(result.AsSpan().SequenceEqual(scalar), $"{label}: the {width} path differs from the scalar one.");
        }
    }

    private static long[] JxlBits(params float[][] arrays)
    {
        var result = new List<long>();
        foreach (float[] array in arrays)
        {
            foreach (float value in array)
                result.Add(float.IsNaN(value) ? long.MinValue : BitConverter.SingleToInt32Bits(value));
        }

        return [.. result];
    }

    // Uniform in [-scale, scale], with a special value every few samples when asked.
    private static float[] JxlSamples(Random random, int length, float scale, bool specials)
    {
        float[] samples = new float[length];
        for (int i = 0; i < length; i++)
        {
            samples[i] =
                specials && random.Next(5) == 0
                    ? JxlSpecials[random.Next(JxlSpecials.Length)]
                    : (float)((random.NextDouble() * 2) - 1) * scale;
        }

        return samples;
    }

    // Every power-of-two block from 2x2 to 256x256, both orientations, so each column count crosses the lane widths.
    private static void JxlScaledIdct(CheckContext context)
    {
        Random random = context.Random(3701);
        for (int rows = 2; rows <= 256; rows *= 2)
        {
            for (int cols = 2; cols <= 256; cols *= 2)
            {
                float[] coefficients = JxlSamples(random, rows * cols, 4, specials: false);
                int stride = cols + 3;
                JxlAgree(
                    context,
                    $"IDCT {rows}x{cols}",
                    () =>
                    {
                        float[] from = (float[])coefficients.Clone();
                        float[] to = new float[(stride * rows) + 5];
                        to.AsSpan().Fill(-7.5f);
                        float[] scratch = new float[JxlDct.ScratchSize(rows, cols)];
                        JxlDct.ScaledIdct(rows, cols, from, 0, to, 2, stride, scratch);
                        return JxlBits(to, from);
                    }
                );
            }
        }
    }

    private static void JxlScaledDct(CheckContext context)
    {
        Random random = context.Random(3702);
        for (int rows = 2; rows <= 256; rows *= 2)
        {
            for (int cols = 2; cols <= 256; cols *= 2)
            {
                int stride = cols + 3;
                float[] samples = JxlSamples(random, (stride * rows) + 2, 1, specials: false);
                JxlAgree(
                    context,
                    $"DCT {rows}x{cols}",
                    () =>
                    {
                        float[] to = new float[(rows * cols) + 4];
                        to.AsSpan().Fill(-7.5f);
                        float[] scratch = new float[JxlDct.ScratchSize(rows, cols) + 3];
                        JxlDct.ScaledDct(rows, cols, samples, 1, stride, to, 2, scratch, 3);
                        return JxlBits(to);
                    }
                );
            }
        }
    }

    private static void JxlGaborish(CheckContext context)
    {
        Random random = context.Random(3703);
        foreach (int width in JxlLengths)
        {
            foreach (int height in (int[])[1, 3])
            {
                float[] input = JxlSamples(random, (width + 2) * (height + 2), 2, specials: true);
                float w1 = (float)random.NextDouble() * 0.2f;
                float w2 = (float)random.NextDouble() * 0.1f;
                float mul = 1.0f / (1 + (4 * (w1 + w2)));
                JxlAgree(
                    context,
                    $"Gaborish {width}x{height}",
                    () =>
                    {
                        float[] output = new float[(width * height) + 3];
                        output.AsSpan().Fill(-7.5f);
                        JxlGaborishStage.Filter(input, output, width, height, mul, w1 * mul, w2 * mul, default);
                        return JxlBits(output);
                    }
                );
            }
        }
    }

    // Each pass over 2x2 blocks, one of them left as it is (inverse sigma below kMinSigma) and one NaN, so the select,
    // the block-border multiplier and the weight's clamp at zero are all crossed.
    private static void JxlWriteBytes(CheckContext context)
    {
        Random random = context.Random(3710);
        for (int trial = 0; trial < 64; trial++)
        {
            float[] samples = JxlSamples(random, trial, trial % 3 == 0 ? 4 : 1, specials: trial % 2 == 0);
            int channels = 1 + (trial % 4);
            JxlAgree(
                context,
                $"bytes of {trial} samples, {channels} channels",
                () =>
                {
                    byte[] output = new byte[(trial * channels) + 1];
                    output.AsSpan().Fill(99);
                    JxlImageOutput.WriteBytes(samples, output, channels, trial * 5, trial);
                    return Array.ConvertAll(output, value => (long)value);
                }
            );
        }
    }

    private static void JxlDequantize(CheckContext context)
    {
        Random random = context.Random(3711);
        for (int trial = 0; trial < 64; trial++)
        {
            int size = 64 << (trial % 4);
            int[] quantized = new int[3 * size];
            for (int i = 0; i < quantized.Length; i++)
                quantized[i] = random.Next(3) == 0 ? random.Next(int.MinValue, int.MaxValue) : random.Next(-3, 4);
            float[] table = JxlSamples(random, 3 * size, 1, specials: false);
            float[] biases = JxlSamples(random, 4, 1, specials: false);
            JxlAgree(
                context,
                $"dequantised {size}",
                () =>
                {
                    float[] block = new float[3 * size];
                    JxlGroupDecoder.Dequantize(quantized, block, table, size, (0.5f, 1.25f, -3f), (-0.25f, 0.9f), biases);
                    return JxlBits(block);
                }
            );
        }
    }

    private static void JxlEpf(CheckContext context)
    {
        Random random = context.Random(3704);
        foreach (int pass in (int[])[0, 1, 2])
        {
            int border = 3 - pass;
            foreach (int width in (int[])[1, 4, 7, 9, 16, 17, 33])
            {
                const int height = 11;
                int xBlocks = (width + 7) / 8;
                float[] sigma = new float[xBlocks * 2];
                for (int b = 0; b < sigma.Length; b++)
                    sigma[b] = b == 1 ? -4.5f : -(float)random.NextDouble() * 3.5f;
                if (sigma.Length > 2)
                    sigma[2] = float.NaN;
                float[][] input =
                [
                    .. Enumerable
                        .Range(0, 3)
                        .Select(_ => JxlSamples(random, (width + (2 * border)) * (height + (2 * border)), 1, specials: true)),
                ];
                float[] scales = [40f, 5f, 3.5f];
                float sm = (float)(random.NextDouble() * 2);
                float bsm = sm * 2f / 3;
                JxlAgree(
                    context,
                    $"EPF pass {pass} {width}x{height}",
                    () =>
                    {
                        float[][] planes = [new float[width * height], new float[width * height], new float[width * height]];
                        foreach (float[] plane in planes)
                            plane.AsSpan().Fill(-7.5f);
                        JxlEpfStage.Filter(pass, input, planes, width, height, sigma, xBlocks, sm, bsm, scales, default);
                        return JxlBits(planes);
                    }
                );
            }
        }
    }

    // Every factor, with the output cut short of a whole multiple so the per-lane edge test is crossed.
    private static void JxlUpsampling(CheckContext context)
    {
        Random random = context.Random(3705);
        float[] kernel = JxlSamples(random, 4 * 4 * 5 * 5, 0.3f, specials: false);
        foreach (int n in (int[])[2, 4, 8])
        {
            foreach (int width in JxlLengths)
            {
                const int height = 3;
                float[] input = JxlSamples(random, (width + 4) * (height + 4), 1, specials: true);
                foreach (int cut in (int[])[0, 1, n - 1])
                {
                    int outWidth = Math.Max((width * n) - cut, 1);
                    int outHeight = (height * n) - cut;
                    JxlAgree(
                        context,
                        $"upsampling x{n} {width}x{height} cut {cut}",
                        () =>
                        {
                            float[] output = new float[outWidth * outHeight];
                            output.AsSpan().Fill(-7.5f);
                            JxlUpsamplingStage.Upsample(input, width, height, n, kernel, output, outWidth, outHeight, default);
                            return JxlBits(output);
                        }
                    );
                }
            }
        }
    }

    private static void JxlXyb(CheckContext context)
    {
        Random random = context.Random(3706);
        float[] biases = [-0.0037930732552754493f, -0.0037930732552754493f, -0.0037930732552754493f];
        float[] biasesCbrt = [.. biases.Select(MathF.Cbrt)];
        float[] matrix = JxlSamples(random, 9, 12, specials: false);
        foreach (int count in JxlLengths)
        {
            float[][] planes = [.. Enumerable.Range(0, 3).Select(_ => JxlSamples(random, count + 5, 0.6f, specials: true))];
            JxlAgree(
                context,
                $"XYB {count} samples",
                () =>
                {
                    float[][] work = [.. planes.Select(p => (float[])p.Clone())];
                    JxlXybStage.Convert(work[0], work[1], work[2], 2, count + 2, matrix, biases, biasesCbrt);
                    return JxlBits(work);
                }
            );
        }
    }

    private static void JxlYCbCr(CheckContext context)
    {
        Random random = context.Random(3707);
        foreach (int count in JxlLengths)
        {
            float[][] planes = [.. Enumerable.Range(0, 3).Select(_ => JxlSamples(random, count + 5, 0.6f, specials: true))];
            JxlAgree(
                context,
                $"YCbCr {count} samples",
                () =>
                {
                    float[][] work = [.. planes.Select(p => (float[])p.Clone())];
                    JxlYCbCrStage.Convert(work[0], work[1], work[2], 2, count + 2);
                    return JxlBits(work);
                }
            );
        }
    }

    // sRGB, PQ at three intensity targets, BT.709, and gamma and DCI exponents; samples run from below zero past one.
    private static void JxlFromLinear(CheckContext context)
    {
        Random random = context.Random(3708);
        (JxlTransfer Transfer, float ToPq, float Gamma)[] curves =
        [
            (JxlTransfer.Srgb, 0, 0),
            (JxlTransfer.Pq, 255f / 10000, 0),
            (JxlTransfer.Pq, 1, 0),
            (JxlTransfer.Pq, 0.1f, 0),
            (JxlTransfer.Bt709, 0, 0),
            (JxlTransfer.Gamma, 0, 1 / 2.2f),
            (JxlTransfer.Dci, 0, 1 / 2.6f),
        ];
        foreach (var (transfer, toPq, gamma) in curves)
        {
            foreach (int count in JxlLengths)
            {
                float[] samples = JxlSamples(random, count + 5, 1.5f, specials: true);
                JxlAgree(
                    context,
                    $"{transfer} {toPq} {gamma} over {count} samples",
                    () =>
                    {
                        float[] work = (float[])samples.Clone();
                        JxlFromLinearStage.Encode(work, 2, count + 2, transfer, toPq, gamma);
                        return JxlBits(work);
                    }
                );
            }
        }
    }

    // The OOTF off and at both signs of its exponent, so the ratio's cap and FastPowf of zero and NaN are crossed.
    private static void JxlFromLinearHlg(CheckContext context)
    {
        Random random = context.Random(3709);
        float[] luminances = [0.2627f, 0.678f, 0.0593f];
        foreach (var (applyOotf, exponent) in ((bool, float)[])[(false, 0), (true, -0.2f), (true, 0.12f)])
        {
            foreach (int count in JxlLengths)
            {
                float[][] planes = [.. Enumerable.Range(0, 3).Select(_ => JxlSamples(random, count + 5, 1.5f, specials: true))];
                JxlAgree(
                    context,
                    $"HLG {applyOotf} {exponent} over {count} samples",
                    () =>
                    {
                        float[][] work = [.. planes.Select(p => (float[])p.Clone())];
                        JxlFromLinearStage.EncodeHlg(work[0], work[1], work[2], 2, count + 2, applyOotf, exponent, luminances);
                        return JxlBits(work);
                    }
                );
            }
        }
    }
}
