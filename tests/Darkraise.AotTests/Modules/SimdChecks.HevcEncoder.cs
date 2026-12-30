using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;

namespace Darkraise.AotTests.Modules;

// The HEVC encoder's kernels, as the decoder's in SimdChecks.Hevc.cs: every width must give the scalar result, whole
// output buffers included, at every block size and at 8 and 10 bits.
internal static partial class SimdChecks
{
    private static readonly int[] HevcBlockSizes = [4, 8, 16, 32];

    private static void RegisterHevcEncoder(List<Check> checks)
    {
        checks.Add(new(HevcModule, "simd HevcEncoderSimd.Satd", HevcSatd));
        checks.Add(new(HevcModule, "simd HevcEncoderSimd.Ssd", HevcSsd));
        checks.Add(new(HevcModule, "simd HevcEncoderSimd.Subtract", HevcSubtract));
        checks.Add(new(HevcModule, "simd HevcEncoderSimd.Forward", HevcForward));
        checks.Add(new(HevcModule, "simd HevcEncoderSimd.Quantize4x4", HevcQuantize4x4));
        checks.Add(new(HevcModule, "simd HevcEncoderSimd.GroupsAbove", HevcGroupsAbove));
        checks.Add(new(HevcModule, "simd HevcEncoderSimd.ScaleGroup", HevcScaleGroup));
        checks.Add(new(HevcModule, "simd HevcEncoderSimd.Dequantize", HevcDequantize));
        checks.Add(new(HevcModule, "simd HevcEncoderSimd.Add", HevcAdd));
        checks.Add(new(HevcModule, "simd HevcTransformSimd.InverseSine", HevcInverseSine));
    }

    private static void HevcSatd(CheckContext context) =>
        HevcPairs(context, 3611, "satd", (a, aStride, b, bStride, size) => [HevcEncoderSimd.Satd(a, aStride, b, bStride, size)]);

    private static void HevcSsd(CheckContext context) =>
        HevcPairs(context, 3612, "ssd", (a, aStride, b, bStride, size) => [HevcEncoderSimd.Ssd(a, aStride, b, bStride, size)]);

    private static void HevcSubtract(CheckContext context) =>
        HevcPairs(
            context,
            3613,
            "subtraction",
            (a, aStride, b, bStride, size) =>
            {
                short[] target = HevcFilled((size * size) + 8);
                HevcEncoderSimd.Subtract(a, aStride, b, bStride, target, size);
                return Fingerprint(target);
            }
        );

    // The largest residuals of either sign, small ones, whose columns are folded, and random ones.
    private static void HevcForward(CheckContext context)
    {
        Random random = context.Random(3614);
        foreach (int depth in (int[])[8, 10])
        {
            int largest = (1 << depth) - 1;
            foreach (int size in HevcBlockSizes)
            {
                for (int trial = 0; trial < 8; trial++)
                {
                    short[] residual = new short[size * size];
                    int phase = random.Next(size);
                    for (int i = 0; i < residual.Length; i++)
                    {
                        residual[i] = (short)(
                            trial switch
                            {
                                0 => largest,
                                1 => (i & 1) == 0 ? largest : -largest,
                                2 => (((i % size) + phase) & 4) == 0 ? largest : -largest,
                                3 or 4 => random.Next(-6, 7),
                                _ => random.Next(-largest, largest + 1),
                            }
                        );
                    }

                    foreach (bool sine in (bool[])[false, true])
                    {
                        if (sine && size > 4)
                            continue;
                        int log2Size = int.Log2(size);
                        HevcAgree(
                            context,
                            $"forward {size} sine {sine} trial {trial} at {depth} bits",
                            () =>
                            {
                                short[] target = HevcFilled((size * size) + 8);
                                HevcEncoderSimd.Forward(residual, target, size, sine, log2Size + depth - 9, log2Size + 6);
                                return Fingerprint(target);
                            }
                        );
                    }
                }
            }
        }
    }

    // The scale and the shift of a 4x4 block at 8 bits, QP 0 and 51.
    private static void HevcQuantize4x4(CheckContext context)
    {
        Random random = context.Random(3615);
        foreach ((int scale, int shift) in ((int, int)[])[(26214, 19), (18396, 27)])
        {
            for (int trial = 0; trial < 8; trial++)
            {
                short[] coefficients = HevcCoefficients(random, 16, trial);
                HevcAgree(
                    context,
                    $"quantisation by {scale} trial {trial}",
                    () =>
                    {
                        short[] levels = HevcFilled(24);
                        int[] remainders = new int[24];
                        int sum = HevcEncoderSimd.Quantize4x4(coefficients, levels, remainders, scale, 171 << (shift - 9), shift);
                        return [sum, .. Fingerprint(levels), .. Fingerprint(remainders)];
                    }
                );
            }
        }
    }

    private static void HevcGroupsAbove(CheckContext context)
    {
        Random random = context.Random(3616);
        foreach (int size in (int[])[8, 16, 32])
        {
            for (int trial = 0; trial < 8; trial++)
            {
                short[] coefficients = HevcCoefficients(random, size * size, trial);
                foreach (int limit in (int[])[1, 40, 12000, 32766])
                {
                    HevcAgree(
                        context,
                        $"groups of {size} above {limit} trial {trial}",
                        () => [(long)HevcEncoderSimd.GroupsAbove(coefficients, size, limit)]
                    );
                }
            }
        }
    }

    // The distortions are compared by their bits: a cost's last bit can turn a decision of the encoder.
    private static void HevcScaleGroup(CheckContext context)
    {
        Random random = context.Random(3617);
        foreach (int stride in (int[])[8, 16, 32])
        {
            for (int trial = 0; trial < 8; trial++)
            {
                short[] coefficients = HevcCoefficients(random, 4 * stride, trial);
                HevcAgree(
                    context,
                    $"a group at stride {stride} trial {trial}",
                    () =>
                    {
                        int[] scaled = new int[20];
                        int[] rounded = new int[20];
                        double[] distortions = new double[20];
                        HevcEncoderSimd.ScaleGroup(coefficients, stride, 26214, 16, 1.0 / 3, scaled, rounded, distortions);
                        return
                        [
                            .. Fingerprint(scaled),
                            .. Fingerprint(rounded),
                            .. distortions.Select(BitConverter.DoubleToInt64Bits),
                        ];
                    }
                );
            }
        }
    }

    // The scales of QP 0 and 63 with their shifts of a 4x4 block at 8 bits and a 32x32 one at 10.
    private static void HevcDequantize(CheckContext context)
    {
        Random random = context.Random(3618);
        foreach (int size in HevcBlockSizes)
        {
            foreach ((int scale, int shift) in ((int, int)[])[(40, 1), (57 << 10, 6)])
            {
                for (int trial = 0; trial < 8; trial++)
                {
                    short[] levels = HevcCoefficients(random, size * size, trial);
                    HevcAgree(
                        context,
                        $"dequantisation of {size} by {scale} trial {trial}",
                        () =>
                        {
                            int[] coefficients = new int[levels.Length + 8];
                            HevcEncoderSimd.Dequantize(levels, coefficients, scale, shift);
                            return Fingerprint(coefficients);
                        }
                    );
                }
            }
        }
    }

    private static void HevcAdd(CheckContext context)
    {
        Random random = context.Random(3619);
        foreach (int depth in (int[])[8, 10])
        {
            foreach (int size in HevcBlockSizes)
            {
                int stride = size + 5;
                ushort[] prediction = HevcSamples(random, stride * size, depth);
                int[] residual = [.. HevcCoefficients(random, size * size, 5).Select(value => (int)value)];
                for (int i = 0; i < residual.Length; i += 2)
                    residual[i] >>= 6;
                HevcAgree(
                    context,
                    $"sum of {size} at {depth} bits",
                    () =>
                    {
                        ushort[] target = [.. prediction];
                        HevcEncoderSimd.Add(target, stride, residual, target, stride, size, (1 << depth) - 1);
                        return Fingerprint(target);
                    }
                );
            }
        }
    }

    private static void HevcInverseSine(CheckContext context)
    {
        Random random = context.Random(3620);
        foreach (int depth in (int[])[8, 10])
        {
            for (int trial = 0; trial < 8; trial++)
            {
                int[] coefficients = [.. HevcCoefficients(random, 16, trial).Select(value => (int)value)];
                HevcAgree(
                    context,
                    $"inverse sine trial {trial} at {depth} bits",
                    () =>
                    {
                        int[] target = new int[24];
                        HevcTransformSimd.InverseSine(coefficients, target, depth);
                        return Fingerprint(target);
                    }
                );
            }
        }
    }

    private delegate long[] HevcPairKernel(ushort[] a, int aStride, ushort[] b, int bStride, int size);

    // Two blocks of samples at different strides: the largest differences of either sign, then random ones.
    private static void HevcPairs(CheckContext context, int seed, string label, HevcPairKernel run)
    {
        Random random = context.Random(seed);
        foreach (int depth in (int[])[8, 10])
        {
            foreach (int size in HevcBlockSizes)
            {
                for (int trial = 0; trial < 5; trial++)
                {
                    int aStride = size + 3;
                    int bStride = size + 9;
                    ushort[] a = HevcSamples(random, aStride * size, depth);
                    ushort[] b = HevcSamples(random, bStride * size, depth);
                    if (trial < 2)
                    {
                        a.AsSpan().Fill((ushort)(trial == 0 ? (1 << depth) - 1 : 0));
                        b.AsSpan().Fill((ushort)(trial == 0 ? 0 : (1 << depth) - 1));
                    }

                    HevcAgree(context, $"{label} {size} trial {trial} at {depth} bits", () => run(a, aStride, b, bStride, size));
                }
            }
        }
    }

    // The ends of 16 bits, sparse, small and dense values.
    private static short[] HevcCoefficients(Random random, int length, int trial)
    {
        short[] values = new short[length];
        for (int i = 0; i < length; i++)
        {
            values[i] = (short)(
                trial switch
                {
                    0 => short.MinValue,
                    1 => (i & 1) == 0 ? short.MinValue : short.MaxValue,
                    2 => i == length - 1 ? short.MinValue : 0,
                    3 => random.Next(8) == 0 ? random.Next(-200, 201) : 0,
                    4 => random.Next(-40, 41),
                    _ => random.Next(short.MinValue, short.MaxValue + 1),
                }
            );
        }

        return values;
    }

    private static short[] HevcFilled(int length)
    {
        short[] values = new short[length];
        values.AsSpan().Fill(0x5A5A);
        return values;
    }

    private static long[] Fingerprint(ReadOnlySpan<short> values)
    {
        long[] result = new long[values.Length];
        for (int i = 0; i < values.Length; i++)
            result[i] = values[i];
        return result;
    }
}
