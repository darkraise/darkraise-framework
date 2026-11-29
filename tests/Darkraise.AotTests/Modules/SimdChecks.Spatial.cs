using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Pixels;

namespace Darkraise.AotTests.Modules;

internal static partial class SimdChecks
{
    private const string SpatialModule = "Imaging/Develop/Pipeline/Spatial";

    // The 256-bit bodies consume eight pixels of a row per iteration.
    private const int SpatialStep = 8;
    private const int LargePlaneWidth = 101;
    private const int LargePlaneHeight = 100;

    private static readonly int[] SpatialHeights = [1, 2, 3, 7];
    private static readonly int[] SpatialHoles = [1, 2, 4];
    private static readonly float[] SpatialSigmas = [0.5f, 1.4f, 3.1f];
    private static readonly float[] RangePalette = [-0f, 0f, 0.25f, -0.25f, 0.5f, 1f, 1.5f];

    private static readonly (int W, int H, int Hole)[] B3Cases =
    [
        (1, 1, 1),
        (5, 3, 2),
        (8, 8, 1),
        (17, 9, 4),
        (40, 23, 2),
        (70, 5, 8),
    ];

    private static readonly (int W, int H, float Sigma)[] GaussianCases =
    [
        (1, 1, 0.5f),
        (5, 3, 0.5f),
        (8, 8, 0.8f),
        (17, 9, 2.2f),
        (40, 23, 1.4f),
        (70, 5, 3.1f),
    ];

    private static readonly (int W, int H)[] RangeCases =
    [
        (1, 1),
        (3, 3),
        (9, 4),
        (10, 5),
        (11, 3),
        (18, 6),
        (19, 1),
        (40, 23),
        (70, 5),
    ];

    private delegate void PlaneKernel(float[] src, float[] first, float[] second, int w, int h, SimdWidth width);

    private static void RegisterSpatial(List<Check> checks)
    {
        checks.Add(new(SpatialModule, "simd SpatialKernels.B3Smooth", SpatialB3Smooth));
        checks.Add(new(SpatialModule, "simd SpatialKernels.Gaussian", SpatialGaussian));
        checks.Add(new(SpatialModule, "simd SpatialKernels.Range3x3", SpatialRange));
    }

    private static void SpatialB3Smooth(CheckContext context)
    {
        const string label = "SpatialKernels.B3Smooth";
        foreach ((int w, int h, int hole) in B3Cases)
            SpatialAtEveryWidth(context, label, SpatialNoise(context, w * h, 7), w, h, B3(hole), moveOrSelect: false);

        var sweep = context.Random(73);
        foreach (int hole in SpatialHoles)
            SpatialSweep(context, label, sweep, B3(hole), 2 * hole, moveOrSelect: false);
        float[] large = SimdHarness.Floats(sweep, LargePlaneWidth * LargePlaneHeight, mixed: true);
        SpatialAtEveryWidth(context, label, large, LargePlaneWidth, LargePlaneHeight, B3(2), moveOrSelect: false);
    }

    private static void SpatialGaussian(CheckContext context)
    {
        const string label = "SpatialKernels.Gaussian";
        foreach ((int w, int h, float sigma) in GaussianCases)
        {
            float[] src = SpatialNoise(context, w * h, 11);
            SpatialAtEveryWidth(context, label, src, w, h, Gaussian(sigma), moveOrSelect: false);
        }

        var sweep = context.Random(79);
        foreach (float sigma in SpatialSigmas)
            SpatialSweep(
                context,
                label,
                sweep,
                Gaussian(sigma),
                SpatialKernels.GaussianWeights(sigma).Length / 2,
                moveOrSelect: false
            );
        float[] large = SimdHarness.Floats(sweep, LargePlaneWidth * LargePlaneHeight, mixed: true);
        SpatialAtEveryWidth(context, label, large, LargePlaneWidth, LargePlaneHeight, Gaussian(1.4f), moveOrSelect: false);
    }

    private static void SpatialRange(CheckContext context)
    {
        const string label = "SpatialKernels.Range3x3";
        PlaneKernel range = (src, lo, hi, w, h, width) => SpatialKernels.Range3x3(src, w, h, lo, hi, width);
        foreach ((int w, int h) in RangeCases)
        {
            var random = context.Random((w * 31) + h);
            float[] src = new float[w * h];
            for (int i = 0; i < src.Length; i++)
                src[i] = RangePalette[random.Next(RangePalette.Length)];
            SpatialAtEveryWidth(context, label, src, w, h, range, moveOrSelect: true);
        }

        var sweep = context.Random(83);
        SpatialSweep(context, label, sweep, range, 1, moveOrSelect: true);
        float[] large = SimdHarness.Floats(sweep, LargePlaneWidth * LargePlaneHeight, mixed: true);
        SpatialAtEveryWidth(context, label, large, LargePlaneWidth, LargePlaneHeight, range, moveOrSelect: true);
    }

    private static PlaneKernel B3(int hole) =>
        (src, dst, scratch, w, h, width) => SpatialKernels.B3Smooth(src, dst, scratch, w, h, hole, width);

    private static PlaneKernel Gaussian(float sigma)
    {
        float[] weights = SpatialKernels.GaussianWeights(sigma);
        return (src, dst, scratch, w, h, width) => SpatialKernels.Gaussian(src, dst, scratch, w, h, weights, width);
    }

    private static float[] SpatialNoise(CheckContext context, int n, int seed)
    {
        var random = context.Random(seed);
        float[] values = new float[n];
        for (int i = 0; i < n; i++)
            values[i] = (float)random.NextDouble();
        return values;
    }

    // A stencil's vector loops run between its margins, so a full iteration of each width needs the margins on top of
    // the harness's lengths.
    private static IEnumerable<int> SpatialWidths(int margin) => Enumerable.Range(0, (2 * margin) + (2 * SpatialStep) + 2);

    private static void SpatialSweep(
        CheckContext context,
        string label,
        Random random,
        PlaneKernel kernel,
        int margin,
        bool moveOrSelect
    )
    {
        foreach (int w in SpatialWidths(margin))
        {
            foreach (int h in SpatialHeights)
            {
                foreach (bool mixed in new[] { false, true })
                    SpatialAtEveryWidth(context, label, SimdHarness.Floats(random, w * h, mixed), w, h, kernel, moveOrSelect);
            }
        }
    }

    // Both outputs are compared: the second is the scratch plane of the separable kernels, which holds the
    // horizontal pass, or the maximum plane of Range3x3.
    private static void SpatialAtEveryWidth(
        CheckContext context,
        string label,
        float[] src,
        int w,
        int h,
        PlaneKernel kernel,
        bool moveOrSelect
    )
    {
        string where = $"{label} {w}x{h}";
        NaNRule rule = SimdHarness.RuleFor(src, moveOrSelect);
        float[][] first = new float[3][];
        float[][] second = new float[3][];
        foreach (SimdWidth width in SimdHarness.Widths)
        {
            Guarded<float> source = Guarded<float>.Trailing(src);
            Guarded<float> a = Guarded<float>.Trailing(new float[w * h]);
            Guarded<float> b = Guarded<float>.Trailing(new float[w * h]);
            kernel(source.Array, a.Array, b.Array, w, h, width);
            SimdHarness.Intact(context, where, width, a);
            SimdHarness.Intact(context, where, width, b);
            SimdHarness.Unchanged(context, where, width, source, src);
            first[(int)width] = a.Body.ToArray();
            second[(int)width] = b.Body.ToArray();
        }

        SimdHarness.Agree<float>(context, where, SimdWidth.V128, first[0], first[1], rule);
        SimdHarness.Agree<float>(context, where, SimdWidth.V256, first[0], first[2], rule);
        SimdHarness.Agree<float>(context, where + " (second plane)", SimdWidth.V128, second[0], second[1], rule);
        SimdHarness.Agree<float>(context, where + " (second plane)", SimdWidth.V256, second[0], second[2], rule);
    }
}
