using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Testing;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Resampling;

// Every width runs on every processor: where one is not accelerated the vector types fall back to software and must
// still give the scalar bits.
public sealed class ResampleSimdTests
{
    private static readonly int[] Widths = [1, 7, 8, 9, 31, 64];

    [Fact]
    public void Each_width_equals_scalar_on_seeded_rows()
    {
        var random = new Random(20261209);
        var tapCounts = new HashSet<int>();
        for (int channels = 1; channels <= 5; channels++)
            foreach (int width in Widths)
            {
                foreach (var (filter, sourceLength) in Shapes(width))
                {
                    byte[] storage = new byte[ResampleWeights.StorageLength(filter, sourceLength, width)];
                    ResampleWeights weights = ResampleWeights.Build(filter, 0, sourceLength, width, storage);
                    tapCounts.UnionWith(weights.Counts.ToArray());
                    float[] source = Floats(random, sourceLength * channels);

                    float[] scalar = new float[width * channels];
                    ResamplePasses.HorizontalScalar(source, scalar, channels, weights);
                    float[] v128 = new float[scalar.Length];
                    ResamplePasses.HorizontalV128(source, v128, channels, weights);
                    float[] v256 = new float[scalar.Length];
                    ResamplePasses.HorizontalV256(source, v256, channels, weights);

                    string shape = $"horizontal, {channels} channels, {filter} {sourceLength} to {width}";
                    AssertSameBits(scalar, v128, $"V128 {shape}");
                    AssertSameBits(scalar, v256, $"V256 {shape}");
                }

                float[] row = Floats(random, width * channels);
                float[] start = Floats(random, row.Length);
                float weight = (float)((random.NextDouble() * 2) - 0.5);
                float[] sums = [.. start];
                ResamplePasses.VerticalScalar(row, sums, weight);
                float[] sums128 = [.. start];
                ResamplePasses.VerticalV128(row, sums128, weight);
                float[] sums256 = [.. start];
                ResamplePasses.VerticalV256(row, sums256, weight);
                AssertSameBits(sums, sums128, $"V128 vertical, {row.Length} samples");
                AssertSameBits(sums, sums256, $"V256 vertical, {row.Length} samples");
            }

        Assert.Superset(Enumerable.Range(1, 14).ToHashSet(), tapCounts);
    }

    [Fact]
    [Trait("Category", "Conformance")]
    public void Each_width_equals_scalar_on_the_corpus()
    {
        ResampleCorpus corpus = ResampleCorpus.Load();
        var excluded = corpus.Excluded.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        try
        {
            foreach (ResampleCase row in corpus.Cases.Where(c => !excluded.Contains(c.Id)))
            {
                switch (corpus.Availability(row))
                {
                    case ConformanceVerdict.Skip skip:
                        Assert.Skip(skip.Reason);
                        break;
                    case ConformanceVerdict.Fail fail:
                        Assert.Fail(fail.Message);
                        break;
                }

                using PixelBuffer source = ResampleCorpus.ReadSamples(row);
                byte[] scalar = Resize(source, row, SimdWidth.Scalar);
                Assert.True(scalar.AsSpan().SequenceEqual(Resize(source, row, SimdWidth.V128)), $"{row.Id}: V128 differs");
                Assert.True(scalar.AsSpan().SequenceEqual(Resize(source, row, SimdWidth.V256)), $"{row.Id}: V256 differs");
            }
        }
        finally
        {
            ResamplePasses.ForcedWidth = null;
        }
    }

    private static byte[] Resize(PixelBuffer source, ResampleCase row, SimdWidth width)
    {
        ResamplePasses.ForcedWidth = width;
        using PixelBuffer resized = Resampler.Resize(
            source,
            row.TargetSize,
            new ResampleOptions { Filter = row.Filter, LinearLight = row.LinearLight },
            TestContext.Current.CancellationToken
        );
        return ResamplerTests.Bytes(resized);
    }

    // Box from k times the width has k taps for every k the test asks for; the rest add the other kernels, in both
    // directions, with their taps folded at the edges.
    private static IEnumerable<(ResampleFilter Filter, int SourceLength)> Shapes(int width)
    {
        for (int taps = 1; taps <= 14; taps++)
            yield return (ResampleFilter.Box, width * taps);
        yield return (ResampleFilter.Bilinear, (2 * width) + 1);
        yield return (ResampleFilter.Bicubic, (width * 3 / 2) + 1);
        yield return (ResampleFilter.Mitchell, Math.Max(1, width / 2));
        yield return (ResampleFilter.Lanczos3, (2 * width) + 3);
        yield return (ResampleFilter.Lanczos3, Math.Max(1, width / 3));
    }

    private static float[] Floats(Random random, int count)
    {
        float[] values = new float[count];
        for (int i = 0; i < count; i++)
            values[i] = (float)((random.NextDouble() * 8) - 4);
        return values;
    }

    private static void AssertSameBits(float[] expected, float[] actual, string what) =>
        Assert.True(
            MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(actual.AsSpan())),
            $"{what}: the floats differ from the scalar path's"
        );
}
