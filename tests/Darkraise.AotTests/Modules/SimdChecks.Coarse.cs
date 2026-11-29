using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    // The 256-bit bodies consume eight pixels per iteration.
    private const int CoarseStep = 8;
    private const int CoarseLargeCount = 10_000;
    private const int CoarseMapLevel = 3;
    private const int CoarseLevels = 4;
    private const int DehazeStart = 3;

    private static readonly (float R, float G, float B) DehazeHaze = (0.82f, 0.9f, 0.77f);

    private static readonly float[] PackSpecials =
    [
        0f,
        -0f,
        1f,
        0.5f,
        -1e-30f,
        1e-30f,
        float.NaN,
        float.PositiveInfinity,
        float.NegativeInfinity,
        1e9f,
        -1e9f,
        float.MaxValue,
        float.MinValue,
        0.5f / 255f,
        1.5f / 255f,
        254.5f / 255f,
        1.0001f,
        -0.0001f,
    ];

    private static readonly int[] PackCounts = [1, 7, 8, 9, 16, 31, 64, 67];

    private static readonly (int W, int H)[] CoarseMapSizes = [(1, 1), (2, 5), (9, 4), (23, 7), (40, 13)];

    private static readonly (int W, int H)[] CoarseSweepSizes = [(1, 1), (9, 4), (23, 7)];

    private static readonly (int X, int Y, int Count)[] CoarseRuns =
    [
        (0, 0, 8),
        (-13, -5, 40),
        (3, 2, 17),
        (30, 9, 33),
        (-2, 40, 1),
        (5, 6, 9),
    ];

    private static readonly (int Count, bool Positive)[] DehazeCases =
    [
        (1, true),
        (7, true),
        (8, true),
        (9, false),
        (23, true),
        (40, false),
        (67, true),
    ];

    private static void RegisterCoarse(List<Check> checks)
    {
        checks.Add(new(SpatialModule, "simd PixelPack.Bgra8", PackBgra8));
        checks.Add(new(SpatialModule, "simd CoefficientMap.SampleRow", CoarseSampleRow));
        checks.Add(new(SpatialModule, "simd DehazeOp.ApplyRow", CoarseDehazeRow));
    }

    private static void PackBgra8(CheckContext context)
    {
        const string label = "PixelPack.Bgra8";
        foreach (int count in PackCounts)
        {
            var random = context.Random(count);
            byte[] source = new byte[count * 4];
            random.NextBytes(source);
            float[] r = new float[count];
            float[] g = new float[count];
            float[] b = new float[count];
            for (int i = 0; i < count; i++)
            {
                r[i] = PackPick(random, i);
                g[i] = PackPick(random, i + 5);
                b[i] = PackPick(random, i + 11);
            }

            string where = $"{label} {count}";
            byte[] scalar = PackAtEveryWidth(context, where, r, g, b, source, count);
            for (int i = 0; i < count; i++)
            {
                int at = i * 4;
                context.Require(
                    scalar[at] == Depth8.FromUnit(b[i])
                        && scalar[at + 1] == Depth8.FromUnit(g[i])
                        && scalar[at + 2] == Depth8.FromUnit(r[i])
                        && scalar[at + 3] == source[at + 3],
                    $"{where}: the scalar pixel {i} differs from Depth8.FromUnit and the source alpha"
                );
            }
        }

        var sweep = context.Random(89);
        foreach (int count in SimdHarness.Lengths(CoarseStep))
        {
            foreach (bool mixed in new[] { false, true })
                PackSweepRun(context, label, sweep, count, mixed);
        }
        PackSweepRun(context, label, sweep, CoarseLargeCount, mixed: true);
    }

    private static float PackPick(Random random, int i) =>
        i % 3 == 0 ? PackSpecials[random.Next(PackSpecials.Length)] : (float)((random.NextDouble() * 1.4) - 0.2);

    private static void PackSweepRun(CheckContext context, string label, Random random, int count, bool mixed)
    {
        float[] r = SimdHarness.Floats(random, count, mixed);
        float[] g = SimdHarness.Floats(random, count, mixed);
        float[] b = SimdHarness.Floats(random, count, mixed);
        byte[] source = new byte[count * 4];
        random.NextBytes(source);
        PackAtEveryWidth(context, $"{label} {count} {(mixed ? "mixed" : "plain")}", r, g, b, source, count);
    }

    private static byte[] PackAtEveryWidth(
        CheckContext context,
        string where,
        float[] r,
        float[] g,
        float[] b,
        byte[] source,
        int count
    )
    {
        NaNRule rule = SimdHarness.RuleFor([.. r, .. g, .. b], moveOrSelect: true);
        byte[][] outputs = new byte[3][];
        foreach (SimdWidth width in SimdHarness.Widths)
        {
            Guarded<float> gr = Guarded<float>.Copy(r);
            Guarded<float> gg = Guarded<float>.Copy(g);
            Guarded<float> gb = Guarded<float>.Copy(b);
            Guarded<byte> gs = Guarded<byte>.Copy(source);
            Guarded<byte> destination = Guarded<byte>.Zeroed(count * 4);
            PixelPack.Bgra8(gr.Body, gg.Body, gb.Body, gs.Body, destination.Body, count, width);
            SimdHarness.Intact(context, where, width, destination);
            SimdHarness.Unchanged(context, where + " (r)", width, gr, r);
            SimdHarness.Unchanged(context, where + " (g)", width, gg, g);
            SimdHarness.Unchanged(context, where + " (b)", width, gb, b);
            SimdHarness.Unchanged(context, where + " (source)", width, gs, source);
            outputs[(int)width] = destination.Body.ToArray();
        }

        SimdHarness.Agree<byte>(context, where, SimdWidth.V128, outputs[0], outputs[1], rule);
        SimdHarness.Agree<byte>(context, where, SimdWidth.V256, outputs[0], outputs[2], rule);
        return outputs[0];
    }

    private static void CoarseSampleRow(CheckContext context)
    {
        const string label = "CoefficientMap.SampleRow";
        foreach ((int w, int h) in CoarseMapSizes)
        {
            (float[] a, float[] b) = CoarseCoefficients(context.Random((7 * w) + h), w * h);
            var map = new CoefficientMap(CoarseMapLevel, w, h, a, b);
            for (int level = 0; level < CoarseLevels; level++)
            {
                foreach ((int x, int y, int count) in CoarseRuns)
                {
                    string where = $"{label} {w}x{h} level {level} at ({x}, {y}) count {count}";
                    (float[] sa, float[] sb) = CoarseAtEveryWidth(context, where, a, b, w, h, level, x, y, count);
                    for (int i = 0; i < count; i++)
                    {
                        map.Sample(level, x + i, y, out float ea, out float eb);
                        context.Require(
                            CoarseBits(ea) == CoarseBits(sa[i]) && CoarseBits(eb) == CoarseBits(sb[i]),
                            $"{where}: the scalar row differs from Sample at {i}"
                        );
                    }
                }
            }
        }

        var sweep = context.Random(97);
        foreach ((int w, int h) in CoarseSweepSizes)
        {
            foreach (bool mixed in new[] { false, true })
            {
                float[] a = SimdHarness.Floats(sweep, w * h, mixed);
                float[] b = SimdHarness.Floats(sweep, w * h, mixed);
                for (int level = 0; level < CoarseLevels; level++)
                {
                    foreach (int count in SimdHarness.Lengths(CoarseStep))
                    {
                        int x = sweep.Next(-9, 9);
                        int y = sweep.Next(-2, h + 2);
                        string where = $"{label} {w}x{h} {(mixed ? "mixed" : "plain")} level {level} at ({x}, {y}) count {count}";
                        CoarseAtEveryWidth(context, where, a, b, w, h, level, x, y, count);
                    }
                }
            }
        }

        const int largeW = LargePlaneWidth,
            largeH = LargePlaneHeight;
        float[] largeA = SimdHarness.Floats(sweep, largeW * largeH, mixed: true);
        float[] largeB = SimdHarness.Floats(sweep, largeW * largeH, mixed: true);
        foreach (int level in new[] { 0, CoarseMapLevel })
            CoarseAtEveryWidth(
                context,
                $"{label} large level {level}",
                largeA,
                largeB,
                largeW,
                largeH,
                level,
                -13,
                50,
                CoarseLargeCount
            );
    }

    private static (float[] A, float[] B) CoarseCoefficients(Random random, int n)
    {
        float[] a = new float[n];
        float[] b = new float[n];
        for (int i = 0; i < n; i++)
        {
            a[i] = (float)((random.NextDouble() * 3) - 1);
            b[i] = (float)((random.NextDouble() * 2) - 0.5);
        }
        return (a, b);
    }

    private static (float[] A, float[] B) CoarseAtEveryWidth(
        CheckContext context,
        string where,
        float[] a,
        float[] b,
        int w,
        int h,
        int level,
        int x,
        int y,
        int count
    )
    {
        NaNRule rule = SimdHarness.RuleFor([.. a, .. b], moveOrSelect: false);
        float[][] outA = new float[3][];
        float[][] outB = new float[3][];
        foreach (SimdWidth width in SimdHarness.Widths)
        {
            Guarded<float> ga = Guarded<float>.Trailing(a);
            Guarded<float> gb = Guarded<float>.Trailing(b);
            Guarded<float> oa = Guarded<float>.Trailing(new float[count]);
            Guarded<float> ob = Guarded<float>.Trailing(new float[count]);
            var map = new CoefficientMap(CoarseMapLevel, w, h, ga.Array, gb.Array);
            map.SampleRow(level, x, y, count, oa.Array, ob.Array, width);
            SimdHarness.Intact(context, where + " (a)", width, oa);
            SimdHarness.Intact(context, where + " (b)", width, ob);
            SimdHarness.Unchanged(context, where + " (map a)", width, ga, a);
            SimdHarness.Unchanged(context, where + " (map b)", width, gb, b);
            outA[(int)width] = oa.Body.ToArray();
            outB[(int)width] = ob.Body.ToArray();
        }

        SimdHarness.Agree<float>(context, where + " (a)", SimdWidth.V128, outA[0], outA[1], rule);
        SimdHarness.Agree<float>(context, where + " (a)", SimdWidth.V256, outA[0], outA[2], rule);
        SimdHarness.Agree<float>(context, where + " (b)", SimdWidth.V128, outB[0], outB[1], rule);
        SimdHarness.Agree<float>(context, where + " (b)", SimdWidth.V256, outB[0], outB[2], rule);
        return (outA[0], outB[0]);
    }

    private static void CoarseDehazeRow(CheckContext context)
    {
        const string label = "DehazeOp.ApplyRow";
        foreach ((int count, bool positive) in DehazeCases)
        {
            var random = context.Random(count);
            int n = DehazeStart + count + 2;
            float[] r = new float[n];
            float[] g = new float[n];
            float[] b = new float[n];
            float[] a = new float[count];
            float[] b0 = new float[count];
            for (int i = 0; i < n; i++)
            {
                r[i] = (float)((random.NextDouble() * 1.4) - 0.2);
                g[i] = (float)((random.NextDouble() * 1.4) - 0.2);
                b[i] = (float)((random.NextDouble() * 1.4) - 0.2);
            }
            for (int i = 0; i < count; i++)
            {
                a[i] = (float)((random.NextDouble() * 3) - 1);
                b0[i] = (float)((random.NextDouble() * 2) - 0.5);
            }

            string where = $"{label} {count} {(positive ? "positive" : "negative")}";
            float[][] scalar = DehazeAtEveryWidth(context, where, [r, g, b], a, b0, count, positive, requireChange: count >= 8);
            for (int i = 0; i < count; i++)
            {
                int at = DehazeStart + i;
                float er = r[at],
                    eg = g[at],
                    eb = b[at];
                DehazeOp.Apply(ref er, ref eg, ref eb, a[i], b0[i], DehazeHaze, positive);
                context.Require(
                    CoarseBits(er) == CoarseBits(scalar[0][at])
                        && CoarseBits(eg) == CoarseBits(scalar[1][at])
                        && CoarseBits(eb) == CoarseBits(scalar[2][at]),
                    $"{where}: the scalar row differs from Apply at {i}"
                );
            }
        }

        var sweep = context.Random(101);
        foreach (int count in SimdHarness.Lengths(CoarseStep))
        {
            foreach (bool mixed in new[] { false, true })
            {
                foreach (bool positive in new[] { true, false })
                    DehazeSweepRun(context, label, sweep, count, mixed, positive);
            }
        }
        DehazeSweepRun(context, label, sweep, CoarseLargeCount, mixed: true, positive: true);
        DehazeSweepRun(context, label, sweep, CoarseLargeCount, mixed: true, positive: false);
    }

    private static void DehazeSweepRun(CheckContext context, string label, Random random, int count, bool mixed, bool positive)
    {
        int n = DehazeStart + count + 2;
        float[][] planes =
        [
            SimdHarness.Floats(random, n, mixed),
            SimdHarness.Floats(random, n, mixed),
            SimdHarness.Floats(random, n, mixed),
        ];
        float[] a = SimdHarness.Floats(random, count, mixed);
        float[] b0 = SimdHarness.Floats(random, count, mixed);
        string where = $"{label} {count} {(mixed ? "mixed" : "plain")} {(positive ? "positive" : "negative")}";
        DehazeAtEveryWidth(context, where, planes, a, b0, count, positive, requireChange: false);
    }

    private static float[][] DehazeAtEveryWidth(
        CheckContext context,
        string where,
        float[][] planes,
        float[] a,
        float[] b0,
        int count,
        bool positive,
        bool requireChange
    )
    {
        string[] names = ["r", "g", "b"];
        float[] inputs =
        [
            .. planes[0].AsSpan(DehazeStart, count),
            .. planes[1].AsSpan(DehazeStart, count),
            .. planes[2].AsSpan(DehazeStart, count),
            .. a,
            .. b0,
        ];
        NaNRule rule = SimdHarness.RuleFor(inputs, moveOrSelect: false);
        float[][][] outputs = new float[3][][];
        foreach (SimdWidth width in SimdHarness.Widths)
        {
            Guarded<float>[] guarded = [.. planes.Select(p => Guarded<float>.Trailing(p))];
            Guarded<float> ga = Guarded<float>.Trailing(a);
            Guarded<float> gb0 = Guarded<float>.Trailing(b0);
            DehazeOp.ApplyRow(
                guarded[0].Array,
                guarded[1].Array,
                guarded[2].Array,
                DehazeStart,
                count,
                ga.Array,
                gb0.Array,
                DehazeHaze,
                positive,
                width
            );
            SimdHarness.Unchanged(context, where + " (a)", width, ga, a);
            SimdHarness.Unchanged(context, where + " (b0)", width, gb0, b0);
            bool changed = false;
            for (int c = 0; c < 3; c++)
            {
                SimdHarness.Intact(context, $"{where} ({names[c]})", width, guarded[c]);
                Span<float> body = guarded[c].Body;
                for (int i = 0; i < body.Length; i++)
                {
                    bool inRun = i >= DehazeStart && i < DehazeStart + count;
                    bool same = CoarseBits(body[i]) == CoarseBits(planes[c][i]);
                    context.Require(inRun || same, $"{where} ({names[c]}): {width} changed element {i} outside its run");
                    changed |= inRun && !same;
                }
            }
            if (requireChange && width != SimdWidth.Scalar)
                context.Require(changed, $"{where}: {width} left every pixel of the run unchanged");
            outputs[(int)width] = [.. guarded.Select(p => p.Body.ToArray())];
        }

        for (int c = 0; c < 3; c++)
        {
            string channel = $"{where} ({names[c]})";
            SimdHarness.Agree<float>(context, channel, SimdWidth.V128, outputs[0][c], outputs[1][c], rule);
            SimdHarness.Agree<float>(context, channel, SimdWidth.V256, outputs[0][c], outputs[2][c], rule);
        }
        return outputs[0];
    }

    private static int CoarseBits(float value) => BitConverter.SingleToInt32Bits(value);
}
