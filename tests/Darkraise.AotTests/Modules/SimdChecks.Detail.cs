using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    private const int DetailLevels = 4;

    private static readonly SpatialSettings NoiseV036 = new(30, 25, 0, 1, 25, 0, 0, 0);

    private static readonly SpatialSettings NoiseRefined = NoiseV036 with
    {
        LuminanceDetail = 25,
        LuminanceContrast = 40,
        ColorDetail = 25,
        ColorSmoothness = 75,
    };

    private static readonly (string Name, SpatialSettings Look)[] SharpeningLooks =
    [
        ("unmasked", new(0, 0, 150, 3, 100, 0, 0, 0)),
        ("limited", new(0, 0, 120, 2, 0, 0, 0, 0)),
        ("half", new(0, 0, 90, 3, 40, 25, 0, 0)),
        ("masked", new(0, 0, 200, 4, 70, 80, 0, 0)),
    ];

    private static readonly (string Name, SpatialSettings Look)[] NoiseLooks =
    [
        ("v036", NoiseV036),
        ("refined", NoiseRefined),
        ("texture", NoiseRefined with { Texture = 50 }),
        ("texture-only", new(0, 0, 0, 1, 25, 0, 0, 0, Texture: -40)),
    ];

    private static readonly (int W, int H)[] SharpeningSizes =
    [
        (1, 9),
        (3, 3),
        (9, 4),
        (10, 5),
        (11, 6),
        (17, 4),
        (19, 3),
        (23, 7),
        (67, 2),
        (9, 1),
    ];

    private static readonly (int W, int H)[] NoiseSizes = [(8, 8), (13, 5), (11, 6), (67, 1), (17, 4), (23, 3), (10, 7), (71, 1)];

    private delegate void DetailStage(
        FloatPlane r,
        FloatPlane g,
        FloatPlane b,
        SpatialSettings s,
        int level,
        PlanePool pool,
        SimdWidth width
    );

    private static void RegisterDetail(List<Check> checks)
    {
        checks.Add(new(SpatialModule, "simd Sharpening.Apply", DetailSharpening));
        checks.Add(new(SpatialModule, "simd NoiseReduction.Apply", DetailNoiseReduction));
    }

    private static void DetailSharpening(CheckContext context) =>
        DetailStageChecks(
            context,
            "Sharpening.Apply",
            Sharpening.Apply,
            SharpeningLooks,
            SharpeningSizes,
            17,
            89,
            false,
            nanFree: true
        );

    private static void DetailNoiseReduction(CheckContext context) =>
        DetailStageChecks(
            context,
            "NoiseReduction.Apply",
            NoiseReduction.Apply,
            NoiseLooks,
            NoiseSizes,
            31,
            97,
            true,
            nanFree: false
        );

    private static void DetailStageChecks(
        CheckContext context,
        string label,
        DetailStage stage,
        (string Name, SpatialSettings Look)[] looks,
        (int W, int H)[] sizes,
        int sizeSeed,
        int sweepSeed,
        bool carriedMustChange,
        bool nanFree
    )
    {
        foreach ((string name, SpatialSettings look) in looks)
        {
            foreach ((int w, int h) in sizes)
            {
                for (int level = 0; level < DetailLevels; level++)
                {
                    var planes = DetailPlanes(context, w * h, (sizeSeed * w) + h);
                    DetailAtEveryWidth(context, $"{label} {name}", planes, w, h, look, level, stage, carriedMustChange);
                }
            }
        }

        var sweep = context.Random(sweepSeed);
        foreach ((string name, SpatialSettings look) in looks)
        {
            foreach (int w in SimdHarness.Lengths(SpatialStep))
            {
                foreach (int h in SpatialHeights)
                {
                    foreach (bool mixed in new[] { false, true })
                    {
                        for (int level = 0; level < DetailLevels; level++)
                        {
                            var planes = DetailFloats(sweep, w * h, mixed, nanFree);
                            DetailAtEveryWidth(context, $"{label} {name}", planes, w, h, look, level, stage, false);
                        }
                    }
                }
            }
        }

        var large = DetailFloats(sweep, LargePlaneWidth * LargePlaneHeight, mixed: true, nanFree);
        (string largeName, SpatialSettings largeLook) = looks[^1];
        DetailAtEveryWidth(context, $"{label} {largeName}", large, LargePlaneWidth, LargePlaneHeight, largeLook, 0, stage, false);
    }

    private static float[][] DetailPlanes(CheckContext context, int n, int seed)
    {
        var random = context.Random(seed);
        float[][] planes = [new float[n], new float[n], new float[n]];
        for (int i = 0; i < n; i++)
        {
            foreach (float[] plane in planes)
                plane[i] = (float)((random.NextDouble() * 1.2) - 0.1);
        }
        return planes;
    }

    // Sharpening's scalar Math.Clamp throws when a pixel's whole 3x3 luma neighbourhood is NaN, because
    // Range3x3 then leaves its minimum above its maximum; its sweep keeps the infinities and replaces NaN.
    private static float[][] DetailFloats(Random random, int n, bool mixed, bool nanFree)
    {
        float[][] planes =
        [
            SimdHarness.Floats(random, n, mixed),
            SimdHarness.Floats(random, n, mixed),
            SimdHarness.Floats(random, n, mixed),
        ];
        if (nanFree)
        {
            foreach (float[] plane in planes)
            {
                for (int i = 0; i < plane.Length; i++)
                    plane[i] = float.IsNaN(plane[i]) ? 0.5f : plane[i];
            }
        }
        return planes;
    }

    // The planes wrap guarded arrays the pool never rented, so they are not disposed: Dispose would hand
    // a foreign array to the shared array pool. The pool then counts only the stage's own planes.
    private static void DetailAtEveryWidth(
        CheckContext context,
        string label,
        float[][] input,
        int w,
        int h,
        SpatialSettings look,
        int level,
        DetailStage stage,
        bool mustChange
    )
    {
        string where = $"{label} {w}x{h} level {level}";
        NaNRule rule = SimdHarness.RuleFor([.. input[0], .. input[1], .. input[2]], moveOrSelect: false);
        float[][][] results = new float[3][][];
        foreach (SimdWidth width in SimdHarness.Widths)
        {
            var pool = new PlanePool();
            Guarded<float>[] guarded = [.. input.Select(plane => Guarded<float>.Trailing(plane))];
            stage(
                new FloatPlane(pool, w, h, guarded[0].Array),
                new FloatPlane(pool, w, h, guarded[1].Array),
                new FloatPlane(pool, w, h, guarded[2].Array),
                look,
                level,
                pool,
                width
            );
            context.Require(pool.Outstanding == 0, $"{where}: {width} left {pool.Outstanding} planes rented");
            results[(int)width] = new float[3][];
            for (int c = 0; c < 3; c++)
            {
                SimdHarness.Intact(context, where, width, guarded[c]);
                results[(int)width][c] = guarded[c].Body.ToArray();
            }
        }

        for (int c = 0; c < 3; c++)
        {
            string plane = $"{where} plane {c}";
            SimdHarness.Agree<float>(context, plane, SimdWidth.V128, results[0][c], results[1][c], rule);
            SimdHarness.Agree<float>(context, plane, SimdWidth.V256, results[0][c], results[2][c], rule);
        }

        if (mustChange)
        {
            bool changed = false;
            for (int c = 0; c < 3 && !changed; c++)
            {
                for (int i = 0; i < input[c].Length && !changed; i++)
                    changed = BitConverter.SingleToInt32Bits(results[0][c][i]) != BitConverter.SingleToInt32Bits(input[c][i]);
            }
            context.Require(changed, $"{where}: the stage left every pixel as it was, so the comparison proves nothing");
        }
    }
}
