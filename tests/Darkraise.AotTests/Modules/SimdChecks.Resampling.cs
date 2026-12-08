using Darkraise.AotTests.Simd;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Resampling;

namespace Darkraise.AotTests.Modules;

// The resampler's two convolution passes: the 128-bit and 256-bit forms and the dispatcher against the scalar body,
// on rows that hold signed zeros, infinities and NaNs.
internal static partial class SimdChecks
{
    private const string ResamplingModule = "Imaging/Resampling";

    private static void RegisterResampling(List<Check> checks)
    {
        checks.Add(new(ResamplingModule, "simd ResamplePasses.Horizontal", ResampleHorizontal));
        checks.Add(new(ResamplingModule, "simd ResamplePasses.Vertical", ResampleVertical));
    }

    // Path 0 is the scalar body, 1 and 2 the vector forms, 3 the dispatcher.
    private static readonly SimdWidth[] ResamplePaths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256, SimdSupport.Detected];

    private static void ResampleHorizontal(CheckContext context)
    {
        const string label = "ResamplePasses.Horizontal";
        (ResampleFilter Filter, int Source, int Target)[] shapes =
        [
            (ResampleFilter.Box, 1, 5),
            (ResampleFilter.Box, 35, 5),
            (ResampleFilter.Bilinear, 19, 9),
            (ResampleFilter.Bicubic, 7, 16),
            (ResampleFilter.Mitchell, 33, 8),
            (ResampleFilter.Lanczos3, 9, 31),
            (ResampleFilter.Lanczos3, 64, 27),
            (ResampleFilter.Lanczos3, 15, 1),
        ];
        var random = new Random(1601);
        for (int channels = 1; channels <= 5; channels++)
            foreach (var (filter, sourceLength, targetLength) in shapes)
            {
                byte[] storage = new byte[ResampleWeights.StorageLength(filter, sourceLength, targetLength)];
                ResampleWeights weights = ResampleWeights.Build(filter, 0, sourceLength, targetLength, storage);
                foreach (bool mixed in (bool[])[false, true])
                {
                    float[] source = SimdHarness.Floats(random, sourceLength * channels, mixed);
                    NaNRule rule = SimdHarness.RuleFor(source, moveOrSelect: false);
                    float[][] results = new float[ResamplePaths.Length][];
                    for (int path = 0; path < ResamplePaths.Length; path++)
                    {
                        Guarded<float> target = Guarded<float>.Zeroed(targetLength * channels);
                        switch (path)
                        {
                            case 0:
                                ResamplePasses.HorizontalScalar(source, target.Body, channels, weights);
                                break;
                            case 1:
                                ResamplePasses.HorizontalV128(source, target.Body, channels, weights);
                                break;
                            case 2:
                                ResamplePasses.HorizontalV256(source, target.Body, channels, weights);
                                break;
                            default:
                                ResamplePasses.Horizontal(source, target.Body, channels, weights);
                                break;
                        }

                        SimdHarness.Intact(context, label, ResamplePaths[path], target);
                        results[path] = target.Body.ToArray();
                    }

                    string shape = $"{label} ({channels} channels, {filter} {sourceLength} to {targetLength})";
                    for (int path = 1; path < ResamplePaths.Length; path++)
                        SimdHarness.Agree<float>(context, shape, ResamplePaths[path], results[0], results[path], rule);
                }
            }
    }

    private static void ResampleVertical(CheckContext context)
    {
        const string label = "ResamplePasses.Vertical";
        var random = new Random(1602);
        float[] taps = [1f, -0.0703125f, 0.8671875f, 0f, -0f];
        foreach (int length in SimdHarness.Lengths(8))
        foreach (float weight in taps)
        foreach (bool mixed in (bool[])[false, true])
        {
            float[] source = SimdHarness.Floats(random, length, mixed);
            float[] start = SimdHarness.Floats(random, length, mixed);
            NaNRule rule = SimdHarness.RuleFor([.. source, .. start], moveOrSelect: false);
            float[][] results = new float[ResamplePaths.Length][];
            for (int path = 0; path < ResamplePaths.Length; path++)
            {
                Guarded<float> sums = Guarded<float>.Copy(start);
                switch (path)
                {
                    case 0:
                        ResamplePasses.VerticalScalar(source, sums.Body, weight);
                        break;
                    case 1:
                        ResamplePasses.VerticalV128(source, sums.Body, weight);
                        break;
                    case 2:
                        ResamplePasses.VerticalV256(source, sums.Body, weight);
                        break;
                    default:
                        ResamplePasses.Vertical(source, sums.Body, weight);
                        break;
                }

                SimdHarness.Intact(context, label, ResamplePaths[path], sums);
                results[path] = sums.Body.ToArray();
            }

            for (int path = 1; path < ResamplePaths.Length; path++)
                SimdHarness.Agree<float>(
                    context,
                    $"{label} ({length} samples)",
                    ResamplePaths[path],
                    results[0],
                    results[path],
                    rule
                );
        }
    }
}
