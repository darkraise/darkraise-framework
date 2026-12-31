using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

// The HEVC decoder's kernels: each runs its dispatcher forced to the scalar, 128-bit and 256-bit paths on seeded inputs
// at every block size and must give the scalar result, whole output buffers included (nothing written outside the
// block). Sample depths run from 8 to 16 bits, so the SAO kernels' scalar fallback above 14 bits is crossed too.
internal static partial class SimdChecks
{
    private const string HevcModule = "Imaging/Codecs/Heic/Hevc/Simd";
    private static readonly SimdWidth[] HevcWidths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256];
    private static readonly int[] HevcAngles = [-32, -26, -21, -17, -13, -9, -5, -2, 0, 2, 5, 9, 13, 17, 21, 26, 32];

    private static void RegisterHevc(List<Check> checks)
    {
        checks.Add(new(HevcModule, "simd HevcTransformSimd.Pass", HevcTransformPass));
        checks.Add(new(HevcModule, "simd HevcIntraSimd.Planar", HevcPlanar));
        checks.Add(new(HevcModule, "simd HevcIntraSimd.Angular", HevcAngular));
        checks.Add(new(HevcModule, "simd HevcSaoSimd.Band", HevcSaoBand));
        checks.Add(new(HevcModule, "simd HevcSaoSimd.Edge", HevcSaoEdge));
        checks.Add(new(HevcModule, "simd HevcMotionSimd.Filter", HevcMotionFilter));
        checks.Add(new(HevcModule, "simd HevcMotionSimd.Widen", HevcMotionWiden));
        checks.Add(new(HevcModule, "simd HevcMotionSimd.Store", HevcMotionStore));
        checks.Add(new(HevcModule, "simd HevcMotionSimd.Average", HevcMotionAverage));
        checks.Add(new(HevcModule, "simd HevcMotionSimd.Weigh", HevcMotionWeigh));
    }

    private static void HevcAgree(CheckContext context, string label, Func<long[]> run)
    {
        long[]? scalar = null;
        foreach (SimdWidth width in HevcWidths)
        {
            long[] result;
            using (HevcSimd.Force(width))
                result = run();
            scalar ??= result;
            context.Require(result.AsSpan().SequenceEqual(scalar), $"{label}: the {width} path differs from the scalar one.");
        }
    }

    // Both passes' shifts and clips at depths 8 and 10, on sparse, dense and saturated 16-bit inputs.
    private static void HevcTransformPass(CheckContext context)
    {
        Random random = context.Random(3601);
        foreach (int size in (int[])[4, 8, 16, 32])
        {
            for (int trial = 0; trial < 6; trial++)
            {
                int[] source = new int[size * size];
                for (int i = 0; i < source.Length; i++)
                {
                    source[i] = trial switch
                    {
                        0 => i == 0 ? short.MaxValue : 0,
                        1 => random.Next(4) == 0 ? random.Next(short.MinValue, short.MaxValue + 1) : 0,
                        2 => (i & 1) == 0 ? short.MinValue : short.MaxValue,
                        _ => random.Next(short.MinValue, short.MaxValue + 1),
                    };
                }

                (int shift, int minimum, int maximum) = (trial % 3) switch
                {
                    0 => (7, -32768, 32767),
                    1 => (12, short.MinValue, short.MaxValue),
                    _ => (10, short.MinValue, short.MaxValue),
                };
                HevcAgree(
                    context,
                    $"transform pass {size} trial {trial}",
                    () =>
                    {
                        int[] target = new int[(size * size) + 8];
                        target.AsSpan().Fill(0x5A5A);
                        HevcTransformSimd.Pass(source, target, size, shift, minimum, maximum);
                        return Fingerprint(target);
                    }
                );
            }
        }
    }

    private static void HevcPlanar(CheckContext context)
    {
        Random random = context.Random(3602);
        foreach (int depth in (int[])[8, 10, 12, 16])
        {
            for (int log2Size = 2; log2Size <= 5; log2Size++)
            {
                int size = 1 << log2Size;
                ushort[] line = HevcSamples(random, (4 * size) + 1, depth);
                int stride = size + 3;
                HevcAgree(
                    context,
                    $"planar {size} at {depth} bits",
                    () =>
                    {
                        ushort[] target = new ushort[stride * size];
                        HevcIntraSimd.Planar(line, target, stride, log2Size);
                        return Fingerprint(target);
                    }
                );
            }
        }
    }

    // Every angle of Table 8-4 with both signs, so whole-sample rows (0 and 32) and the projected negative side are read.
    private static void HevcAngular(CheckContext context)
    {
        Random random = context.Random(3603);
        foreach (int depth in (int[])[8, 10, 16])
        {
            foreach (int size in (int[])[4, 8, 16, 32])
            {
                int[] main = new int[(3 * size) + 1];
                for (int i = 0; i < main.Length; i++)
                    main[i] = random.Next(1 << depth);
                int stride = size + 3;
                foreach (int angle in HevcAngles)
                {
                    HevcAgree(
                        context,
                        $"angular {size} angle {angle} at {depth} bits",
                        () =>
                        {
                            ushort[] target = new ushort[stride * size];
                            HevcIntraSimd.Angular(main, target, stride, size, angle);
                            return Fingerprint(target);
                        }
                    );
                }
            }
        }
    }

    // HM's four bands at any position, and a table with every band set; row lengths cross each vector width.
    private static void HevcSaoBand(CheckContext context)
    {
        Random random = context.Random(3604);
        foreach (int depth in (int[])[8, 10, 12, 14, 16])
        {
            int limit = (1 << (Math.Min(depth, 10) - 5)) - 1;
            foreach (int count in (int[])[1, 7, 8, 15, 16, 17, 33, 64])
            {
                for (int trial = 0; trial < 3; trial++)
                {
                    int[] offsets = new int[32];
                    if (trial == 2)
                    {
                        for (int b = 0; b < 32; b++)
                            offsets[b] = random.Next(-limit, limit + 1) << Math.Max(depth - 10, 0);
                    }
                    else
                    {
                        int position = random.Next(32);
                        for (int k = 0; k < 4; k++)
                            offsets[(position + k) & 31] = random.Next(-limit, limit + 1) << Math.Max(depth - 10, 0);
                    }

                    ushort[] source = HevcSamples(random, count + 4, depth);
                    HevcAgree(
                        context,
                        $"band {count} samples at {depth} bits trial {trial}",
                        () =>
                        {
                            ushort[] result = new ushort[count + 4];
                            result.AsSpan().Fill(0xA5A5);
                            HevcSaoSimd.Band(source, 2, result, 2, count, offsets, depth);
                            return Fingerprint(result);
                        }
                    );
                }
            }
        }
    }

    // The four edge classes' neighbour pairs over a block with a one-sample border; samples drawn from a narrow range
    // make equal neighbours, and so every class, common.
    private static void HevcSaoEdge(CheckContext context)
    {
        Random random = context.Random(3605);
        foreach (int depth in (int[])[8, 10, 12, 14, 16])
        {
            int limit = (1 << (Math.Min(depth, 10) - 5)) - 1;
            foreach (int count in (int[])[1, 7, 8, 15, 16, 17, 33, 64])
            {
                int stride = count + 2;
                ushort[] source = new ushort[stride * 3];
                int baseValue = random.Next((1 << depth) - 4);
                for (int i = 0; i < source.Length; i++)
                    source[i] = (ushort)(random.Next(3) == 0 ? random.Next(1 << depth) : baseValue + random.Next(3));
                int[] offsets = new int[5];
                for (int e = 0; e < 5; e++)
                    offsets[e] = e == 2 ? 0 : random.Next(-limit, limit + 1) << Math.Max(depth - 10, 0);
                foreach (
                    (int first, int second) in (ReadOnlySpan<(int, int)>)
                        [(-1, 1), (-stride, stride), (-stride - 1, stride + 1), (-stride + 1, stride - 1)]
                )
                {
                    HevcAgree(
                        context,
                        $"edge {count} samples ({first}, {second}) at {depth} bits",
                        () =>
                        {
                            ushort[] result = new ushort[source.Length];
                            result.AsSpan().Fill(0xA5A5);
                            HevcSaoSimd.Edge(source, stride + 1, first, second, result, stride + 1, count, offsets, depth);
                            return Fingerprint(result);
                        }
                    );
                }
            }
        }
    }

    // Both filters across and down over samples, and the second one over the numbers between them, some of them at the ends
    // of their range.
    private static void HevcMotionFilter(CheckContext context)
    {
        const int Stride = 80;
        const int Height = 9;
        short[][] tapSets =
        [
            [-1, 4, -11, 40, 40, -11, 4, -1],
            [0, 1, -5, 17, 58, -10, 4, -1],
            [-4, 36, 36, -4],
            [-2, 10, 58, -2],
        ];
        Random random = context.Random(3606);
        foreach (int depth in (int[])[8, 10])
        {
            foreach (int width in (int[])[2, 4, 6, 8, 12, 16, 24, 32, 48, 64])
            {
                foreach (short[] taps in tapSets)
                {
                    ushort[] samples = HevcSamples(random, Stride * (Height + 8), depth);
                    for (int i = 0; i < samples.Length; i++)
                    {
                        if (random.Next(4) == 0)
                            samples[i] = (ushort)(random.Next(2) * ((1 << depth) - 1));
                    }

                    short[] numbers = [.. samples.Select(sample => (short)((sample << (14 - depth)) - random.Next(4000)))];
                    foreach (int step in (int[])[1, Stride])
                    {
                        HevcMotionAgree(
                            context,
                            $"{taps.Length} taps, step {step}, {width} samples at {depth} bits",
                            width,
                            Height,
                            Stride,
                            to => HevcMotionSimd.Filter(samples, Stride, step, to, Stride, width, Height, taps, depth - 8)
                        );
                    }

                    HevcMotionAgree(
                        context,
                        $"{taps.Length} taps on numbers, {width} wide at {depth} bits",
                        width,
                        Height,
                        Stride,
                        to => HevcMotionSimd.Filter(numbers, Stride, to, Stride, width, Height, taps)
                    );
                }
            }
        }
    }

    private static void HevcMotionWiden(CheckContext context)
    {
        const int Stride = 80;
        const int Height = 5;
        Random random = context.Random(3607);
        foreach (int depth in (int[])[8, 10])
        {
            foreach (int width in (int[])[2, 4, 6, 8, 12, 16, 24, 64])
            {
                ushort[] samples = HevcSamples(random, Stride * Height, depth);
                HevcMotionAgree(
                    context,
                    $"{width} samples at {depth} bits",
                    width,
                    Height,
                    Stride,
                    to => HevcMotionSimd.Widen(samples, Stride, to, Stride, width, Height, 14 - depth)
                );
            }
        }
    }

    private static void HevcMotionStore(CheckContext context) =>
        HevcMotionPut(
            context,
            3608,
            (first, _, to, stride, width, height, depth, _) =>
                HevcMotionSimd.Store(first, stride, to, stride, width, height, depth)
        );

    private static void HevcMotionAverage(CheckContext context) =>
        HevcMotionPut(
            context,
            3609,
            (first, second, to, stride, width, height, depth, _) =>
                HevcMotionSimd.Average(first, second, stride, to, stride, width, height, depth)
        );

    private static void HevcMotionWeigh(CheckContext context) =>
        HevcMotionPut(
            context,
            3610,
            (first, second, to, stride, width, height, depth, seed) =>
            {
                var random = new Random(seed);
                int shift = random.Next(4, 14);
                var weighting = new HevcWeighting(
                    random.Next(-128, 256),
                    random.Next(-128, 256),
                    random.Next(-255, 256) << shift,
                    shift,
                    random.Next(-128, 128) << (depth - 8),
                    depth
                );
                HevcMotionSimd.Weigh(first, second, stride, to, stride, width, height, weighting);
            }
        );

    // Numbers of the whole range that the filters give, put into a picture whose other samples stay.
    private static void HevcMotionPut(
        CheckContext context,
        int seed,
        Action<short[], short[], ushort[], int, int, int, int, int> put
    )
    {
        const int Stride = 80;
        const int Height = 5;
        Random random = context.Random(seed);
        foreach (int depth in (int[])[8, 10])
        {
            foreach (int width in (int[])[2, 4, 6, 8, 12, 16, 24, 64])
            {
                for (int trial = 0; trial < 8; trial++)
                {
                    short[] first = Numbers();
                    short[] second = Numbers();
                    int own = random.Next();
                    HevcAgree(
                        context,
                        $"{width} numbers to {depth} bits, trial {trial}",
                        () =>
                        {
                            ushort[] result = new ushort[Stride * Height];
                            result.AsSpan().Fill(0xA5A5);
                            put(first, second, result, Stride, width, Height, depth, own);
                            return Fingerprint(result);
                        }
                    );
                }
            }
        }

        short[] Numbers() => [.. Enumerable.Range(0, Stride * Height).Select(_ => (short)random.Next(-10_000, 31_000))];
    }

    // A kernel that writes numbers may write more than the block has.
    private static void HevcMotionAgree(
        CheckContext context,
        string label,
        int width,
        int height,
        int stride,
        Action<short[]> filter
    ) =>
        HevcAgree(
            context,
            label,
            () =>
            {
                short[] result = new short[stride * height];
                filter(result);
                return
                [
                    .. Enumerable
                        .Range(0, height)
                        .SelectMany(y => result.AsSpan(y * stride, width).ToArray())
                        .Select(v => (long)v),
                ];
            }
        );

    private static ushort[] HevcSamples(Random random, int length, int depth)
    {
        ushort[] samples = new ushort[length];
        for (int i = 0; i < length; i++)
            samples[i] = (ushort)random.Next(1 << depth);
        return samples;
    }
}
