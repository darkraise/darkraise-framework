using System.Runtime.InteropServices;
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
        checks.Add(new(ResamplingModule, "simd ResamplePasses.VerticalFour", ResampleVerticalFour));
        foreach (string step in (string[])["FromBytes", "FromWords", "Premultiply", "Unpremultiply", "ToBytes", "ToWords"])
            checks.Add(new(ResamplingModule, "simd ResampleRows." + step, context => ResampleRow(context, step)));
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

    private static void ResampleVerticalFour(CheckContext context)
    {
        var random = new Random(1603);
        foreach (int length in SimdHarness.Lengths(8))
        {
            float[][] rows = [.. Enumerable.Range(0, 4).Select(_ => SimdHarness.Floats(random, length, false))];
            float[] start = SimdHarness.Floats(random, length, false);
            float[] taps = [0.25f, -0.0703125f, 0.8671875f, 0.1f];
            float[] expected = [.. start];
            for (int k = 0; k < 4; k++)
                ResamplePasses.VerticalScalar(rows[k], expected, taps[k]);
            ResampleAtEachWidth(
                context,
                $"ResamplePasses.VerticalFour ({length} samples)",
                expected,
                () => Guarded<float>.Copy(start),
                sums => ResamplePasses.VerticalFour(rows[0], rows[1], rows[2], rows[3], sums, taps)
            );
        }
    }

    // A step between stored samples and floats, on rows that hold every special value; the scalar width is the oracle,
    // and the arithmetic of each step is checked against plain code once.
    private static void ResampleRow(CheckContext context, string step)
    {
        var random = new Random(1604);
        string label = "ResampleRows." + step;
        foreach (int length in SimdHarness.Lengths(16).Append(260))
        {
            byte[] bytes = new byte[length];
            random.NextBytes(bytes);
            ushort[] words = [.. bytes.Select(b => (ushort)((b * 257) ^ random.Next(256)))];
            float[] values = SimdHarness.Floats(random, length, mixed: true);
            for (int i = 0; i < length; i++)
                values[i] = (i % 3) switch
                {
                    0 => values[i],
                    1 => random.NextSingle(),
                    _ => (bytes[i] + 0.5f) / 255f,
                };
            string shape = $"{label} ({length} samples)";
            switch (step)
            {
                case "FromBytes":
                    float[] ofBytes = [.. bytes.Select(b => b / 255f)];
                    ResampleAtEachWidth(
                        context,
                        shape,
                        ofBytes,
                        () => Guarded<float>.Zeroed(length),
                        t => ResampleRows.FromBytes(bytes, t)
                    );
                    break;
                case "FromWords":
                    float[] ofWords = [.. words.Select(w => w / 65535f)];
                    ResampleAtEachWidth(
                        context,
                        shape,
                        ofWords,
                        () => Guarded<float>.Zeroed(length),
                        t => ResampleRows.FromWords(words, t)
                    );
                    break;
                case "ToBytes":
                    byte[] toBytes =
                    [
                        .. values.Select(v =>
                            (byte)
                                MathF.Round(
                                    v >= 1f ? 255f
                                    : v > 0f ? v * 255f
                                    : 0f
                                )
                        ),
                    ];
                    ResampleAtEachWidth(
                        context,
                        shape,
                        toBytes,
                        () => Guarded<byte>.Zeroed(length),
                        t => ResampleRows.ToBytes(values, t)
                    );
                    break;
                case "ToWords":
                    ushort[] toWords =
                    [
                        .. values.Select(v =>
                            (ushort)
                                MathF.Round(
                                    v >= 1f ? 65535f
                                    : v > 0f ? v * 65535f
                                    : 0f
                                )
                        ),
                    ];
                    ResampleAtEachWidth(
                        context,
                        shape,
                        toWords,
                        () => Guarded<ushort>.Zeroed(length),
                        t => ResampleRows.ToWords(values, t)
                    );
                    break;
                default:
                    ResampleAlpha(context, shape, step == "Premultiply", random, length);
                    break;
            }
        }
    }

    private static void ResampleAlpha(CheckContext context, string shape, bool premultiply, Random random, int length)
    {
        foreach (var (channels, alpha) in ((int, int)[])[(4, 3), (4, 0), (2, 1), (5, 4)])
        {
            float[] pixels = [.. Enumerable.Range(0, length / channels * channels).Select(_ => (random.NextSingle() * 3f) - 1f)];
            for (int i = alpha; i < pixels.Length; i += channels * 3)
                pixels[i] = 0f;
            float[] expected = [.. pixels];
            for (int i = 0; i < expected.Length; i++)
            {
                float a = pixels[i - (i % channels) + alpha];
                if (i % channels != alpha)
                    expected[i] =
                        premultiply ? expected[i] * a
                        : a != 0f ? expected[i] / a
                        : 0f;
            }

            ResampleAtEachWidth(
                context,
                $"{shape} {channels} channels, alpha {alpha}",
                expected,
                () => Guarded<float>.Copy(pixels),
                target =>
                {
                    if (premultiply)
                        ResampleRows.Premultiply(target, channels, alpha);
                    else
                        ResampleRows.Unpremultiply(target, channels, alpha);
                }
            );
        }
    }

    private delegate void ResampleStep<T>(Span<T> target);

    private static void ResampleAtEachWidth<T>(
        CheckContext context,
        string label,
        T[] expected,
        Func<Guarded<T>> target,
        ResampleStep<T> run
    )
        where T : unmanaged
    {
        try
        {
            foreach (SimdWidth width in SimdHarness.Widths)
            {
                ResamplePasses.ForcedWidth = width;
                Guarded<T> output = target();
                run(output.Body);
                SimdHarness.Intact(context, label, width, output);
                context.Require(
                    MemoryMarshal.AsBytes(output.Body).SequenceEqual(MemoryMarshal.AsBytes(expected.AsSpan())),
                    $"{label}: the {width} path differs from plain arithmetic."
                );
            }
        }
        finally
        {
            ResamplePasses.ForcedWidth = null;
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
