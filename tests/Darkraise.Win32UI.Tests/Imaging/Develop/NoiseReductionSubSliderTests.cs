using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class NoiseReductionSubSliderTests
{
    private const int Size = 64;

    private static SpatialSettings Settings(
        float luminance,
        float color,
        float luminanceDetail = 50,
        float luminanceContrast = 0,
        float colorDetail = 50,
        float colorSmoothness = 50
    ) => new(luminance, color, 0, 1, 25, 0, 0, 0, luminanceDetail, luminanceContrast, colorDetail, colorSmoothness);

    private static double Gaussian(Random rng) =>
        Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());

    /// <summary>Linear planes of seeded encoded noise: luma noise and, independently, chroma noise.</summary>
    private static (FloatPlane R, FloatPlane G, FloatPlane B) Noisy(PlanePool pool, int seed, double luma, double chroma)
    {
        var rng = new Random(seed);
        var r = pool.Rent(Size, Size);
        var g = pool.Rent(Size, Size);
        var b = pool.Rent(Size, Size);
        for (int i = 0; i < Size * Size; i++)
        {
            float v = 0.5f + (float)(luma * Gaussian(rng));
            float c = (float)(chroma * Gaussian(rng));
            r.Data[i] = SrgbTransfer.Decode(v + c);
            g.Data[i] = SrgbTransfer.Decode(v);
            b.Data[i] = SrgbTransfer.Decode(v - c);
        }
        return (r, g, b);
    }

    private static (float[] R, float[] G, float[] B) Run(
        SpatialSettings s,
        int level,
        int seed = 21,
        double luma = 0.03,
        double chroma = 0.03
    )
    {
        var pool = new PlanePool();
        var (r, g, b) = Noisy(pool, seed, luma, chroma);
        NoiseReduction.Apply(r, g, b, s, level, pool);
        var result = (r.Data[..(Size * Size)], g.Data[..(Size * Size)], b.Data[..(Size * Size)]);
        r.Dispose();
        g.Dispose();
        b.Dispose();
        Assert.Equal(0, pool.Outstanding);
        return result;
    }

    private static (float[] R, float[] G, float[] B) RunOracle(SpatialSettings s, int level, int seed = 21)
    {
        var pool = new PlanePool();
        var (r, g, b) = Noisy(pool, seed, 0.03, 0.03);
        V036NoiseReductionOracle.Apply(r, g, b, s, level, pool);
        var result = (r.Data[..(Size * Size)], g.Data[..(Size * Size)], b.Data[..(Size * Size)]);
        r.Dispose();
        g.Dispose();
        b.Dispose();
        return result;
    }

    private static IEnumerable<int> Interior(int inset)
    {
        for (int y = inset; y < Size - inset; y++)
        for (int x = inset; x < Size - inset; x++)
            yield return y * Size + x;
    }

    private static double Variance(IEnumerable<float> values)
    {
        var v = values.Select(x => (double)x).ToArray();
        double mean = v.Average();
        return v.Select(x => (x - mean) * (x - mean)).Average();
    }

    private static double LumaVariance((float[] R, float[] G, float[] B) p) =>
        Variance(
            Interior(NoiseReduction.MarginFor(4))
                .Select(i =>
                    WorkingLuma.Of(SrgbTransfer.Encode(p.R[i]), SrgbTransfer.Encode(p.G[i]), SrgbTransfer.Encode(p.B[i]))
                )
        );

    private static double ChromaVariance((float[] R, float[] G, float[] B) p) =>
        Variance(Interior(NoiseReduction.MarginFor(4)).Select(i => SrgbTransfer.Encode(p.R[i]) - SrgbTransfer.Encode(p.B[i])));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AtTheDefaults_TheStepIsV036_BitForBit(int level)
    {
        foreach (var s in new[] { Settings(40, 30), Settings(60, 0), Settings(0, 45), Settings(0, 0) })
        {
            var expected = RunOracle(s, level);
            var actual = Run(s, level);
            Assert.Equal(expected.R, actual.R);
            Assert.Equal(expected.G, actual.G);
            Assert.Equal(expected.B, actual.B);
        }
    }

    [Fact]
    public void TheDefaults_AreDetectedByExactEquality()
    {
        Assert.True(Settings(40, 30).IsV036Wavelet);
        Assert.False(Settings(40, 30, luminanceDetail: 50.0001f).IsV036Wavelet);
        Assert.False(Settings(40, 30, luminanceContrast: 1).IsV036Wavelet);
        Assert.False(Settings(40, 30, colorDetail: 49).IsV036Wavelet);
        Assert.False(Settings(40, 30, colorSmoothness: 51).IsV036Wavelet);
    }

    [Fact]
    public void LuminanceDetail_ZeroSmoothsMore_AndAHundredKeepsMore()
    {
        double smooth = LumaVariance(Run(Settings(50, 0, luminanceDetail: 0), 0));
        double middle = LumaVariance(Run(Settings(50, 0), 0));
        double kept = LumaVariance(Run(Settings(50, 0, luminanceDetail: 100), 0));

        Assert.True(smooth < middle, $"{smooth:E3} is not below {middle:E3}");
        Assert.True(kept > middle, $"{kept:E3} is not above {middle:E3}");
    }

    [Fact]
    public void LuminanceContrast_GivesBackCoarseContrast()
    {
        double none = LumaVariance(Run(Settings(80, 0), 0));
        double full = LumaVariance(Run(Settings(80, 0, luminanceContrast: 100), 0));

        Assert.True(full > none, $"{full:E3} is not above {none:E3}");
    }

    [Fact]
    public void LuminanceContrast_ReturnsABandThatDenoisingRemoved_AtTheCoarserScalesWeight()
    {
        // About 21 px between peaks, so the energy sits in full-resolution scale 2, where Contrast gives
        // back all of what thresholding took (finer scales return half or none).
        const int size = 96;
        float Pattern(int x, int y) => 0.5f + 0.008f * MathF.Sin(x * 0.3f) * MathF.Sin(y * 0.3f);

        double VarianceAt(float luminance, float contrast)
        {
            var pool = new PlanePool();
            var r = pool.Rent(size, size);
            var g = pool.Rent(size, size);
            var b = pool.Rent(size, size);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float v = SrgbTransfer.Decode(Pattern(x, y));
                r.Data[y * size + x] = v;
                g.Data[y * size + x] = v;
                b.Data[y * size + x] = v;
            }
            NoiseReduction.Apply(r, g, b, Settings(luminance, 0, luminanceContrast: contrast), 0, pool);
            int inset = NoiseReduction.MarginFor(4);
            var values = new List<double>();
            for (int y = inset; y < size - inset; y++)
            for (int x = inset; x < size - inset; x++)
                values.Add(SrgbTransfer.Encode(g.Data[y * size + x]));
            double mean = values.Average();
            return values.Average(v => (v - mean) * (v - mean));
        }

        double plain = VarianceAt(0, 0);
        Assert.True(VarianceAt(100, 0) < plain * 0.05, "Luminance 100 should remove the band");
        Assert.True(VarianceAt(100, 100) > plain * 0.4, $"{VarianceAt(100, 100) / plain:0.000} of the band came back");
    }

    [Fact]
    public void ColorDetail_MovesChromaNoise_AtTheFineScales()
    {
        double smooth = ChromaVariance(Run(Settings(0, 50, colorDetail: 0), 0));
        double middle = ChromaVariance(Run(Settings(0, 50), 0));
        double kept = ChromaVariance(Run(Settings(0, 50, colorDetail: 100), 0));

        Assert.True(smooth < middle && kept > middle, $"{smooth:E3} / {middle:E3} / {kept:E3}");
    }

    [Fact]
    public void ColorDetail_DoesNothingWhereOnlyCoarseScalesRun()
    {
        // At level 2 the two chroma scales are full-resolution scales 2 and 3, which Detail does not touch.
        var low = Run(Settings(0, 50, colorDetail: 0), 2);
        var high = Run(Settings(0, 50, colorDetail: 100), 2);

        Assert.Equal(low.R, high.R);
        Assert.Equal(low.B, high.B);
    }

    [Fact]
    public void ColorSmoothness_RemovesMoreMottling_AsItRises()
    {
        double low = ChromaVariance(Run(Settings(0, 50, colorSmoothness: 0), 0, chroma: 0.05));
        double high = ChromaVariance(Run(Settings(0, 50, colorSmoothness: 100), 0, chroma: 0.05));

        Assert.True(high < low, $"{high:E3} is not below {low:E3}");
    }

    [Fact]
    public void EachSubSlider_DoesNothingWhileItsParentIsZero()
    {
        var lumaOnly = Run(Settings(40, 0), 0);
        var withColorRefinements = Run(Settings(40, 0, colorDetail: 10, colorSmoothness: 90), 0);
        Assert.Equal(lumaOnly.R, withColorRefinements.R);
        Assert.Equal(lumaOnly.G, withColorRefinements.G);

        var colorOnly = Run(Settings(0, 40), 0);
        var withLumaRefinements = Run(Settings(0, 40, luminanceDetail: 5, luminanceContrast: 90), 0);
        Assert.Equal(colorOnly.R, withLumaRefinements.R);
        Assert.Equal(colorOnly.B, withLumaRefinements.B);
    }
}
