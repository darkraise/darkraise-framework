using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class NoiseReductionTests
{
    private const int Size = 64;

    private static void Near(float expected, float actual, float tolerance) =>
        Assert.True(
            MathF.Abs(expected - actual) <= tolerance,
            $"{actual} is not within {tolerance} of {expected}"
        );

    private static SpatialSettings Settings(float luminance, float color) =>
        new(luminance, color, 0, 1, 25, 0, 0, 0);

    private static double Gaussian(Random rng) =>
        Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());

    /// <summary>Planes holding LINEAR values whose sRGB encoding is what <paramref name="encoded"/> gives.</summary>
    private static (FloatPlane R, FloatPlane G, FloatPlane B) Planes(
        PlanePool pool,
        Func<int, int, (float R, float G, float B)> encoded
    )
    {
        var r = pool.Rent(Size, Size);
        var g = pool.Rent(Size, Size);
        var b = pool.Rent(Size, Size);
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            var (er, eg, eb) = encoded(x, y);
            r.Data[y * Size + x] = SrgbTransfer.Decode(er);
            g.Data[y * Size + x] = SrgbTransfer.Decode(eg);
            b.Data[y * Size + x] = SrgbTransfer.Decode(eb);
        }
        return (r, g, b);
    }

    private static float EncodedLuma(FloatPlane r, FloatPlane g, FloatPlane b, int i) =>
        WorkingLuma.Of(
            SrgbTransfer.Encode(r.Data[i]),
            SrgbTransfer.Encode(g.Data[i]),
            SrgbTransfer.Encode(b.Data[i])
        );

    private static (double Mean, double Variance) Stats(IEnumerable<float> values)
    {
        var v = values.Select(x => (double)x).ToArray();
        double mean = v.Average();
        return (mean, v.Select(x => (x - mean) * (x - mean)).Average());
    }

    private static IEnumerable<int> Interior(int inset)
    {
        for (int y = inset; y < Size - inset; y++)
        for (int x = inset; x < Size - inset; x++)
            yield return y * Size + x;
    }

    [Fact]
    public void Luminance50_HalvesTheNoiseOfAFlatPatch_AndKeepsItsMean()
    {
        var pool = new PlanePool();
        var rng = new Random(11);
        var (r, g, b) = Planes(
            pool,
            (_, _) =>
            {
                float v = 0.5f + (float)(0.02 * Gaussian(rng));
                return (v, v, v);
            }
        );
        int inset = NoiseReduction.MarginFor(3);
        var before = Stats(Interior(inset).Select(i => EncodedLuma(r, g, b, i)));

        NoiseReduction.Apply(r, g, b, Settings(50, 0), level: 0, pool);

        var after = Stats(Interior(inset).Select(i => EncodedLuma(r, g, b, i)));
        Assert.True(
            after.Variance <= before.Variance / 2,
            $"variance {before.Variance:E3} -> {after.Variance:E3}"
        );
        Assert.InRange(after.Mean, before.Mean * 0.99, before.Mean * 1.01);
        r.Dispose();
        g.Dispose();
        b.Dispose();
        Assert.Equal(0, pool.Outstanding);
    }

    [Fact]
    public void Luminance50_KeepsAStepEdgeSharp()
    {
        var pool = new PlanePool();
        var (r, g, b) = Planes(
            pool,
            (x, _) =>
            {
                float v = x < Size / 2 ? 0.2f : 0.8f;
                return (v, v, v);
            }
        );

        NoiseReduction.Apply(r, g, b, Settings(50, 0), level: 0, pool);

        int row = (Size / 2) * Size;
        int inBand = 0;
        for (int x = 0; x < Size; x++)
        {
            float v = EncodedLuma(r, g, b, row + x);
            if (v > 0.26f && v < 0.74f)
                inBand++;
        }
        Assert.True(inBand <= 1, $"{inBand} samples sit inside the 10-90% band");
    }

    [Fact]
    public void Color50_LowersChromaNoise_AndLeavesLumaAlone()
    {
        var pool = new PlanePool();
        var rng = new Random(12);
        var (r, g, b) = Planes(
            pool,
            (_, _) =>
                (0.5f + (float)(0.03 * Gaussian(rng)), 0.5f, 0.5f + (float)(0.03 * Gaussian(rng)))
        );
        int inset = NoiseReduction.MarginFor(4);
        var lumaBefore = Interior(inset).Select(i => EncodedLuma(r, g, b, i)).ToArray();
        var chromaBefore = Stats(
            Interior(inset).Select(i => SrgbTransfer.Encode(r.Data[i]) - EncodedLuma(r, g, b, i))
        );

        NoiseReduction.Apply(r, g, b, Settings(0, 50), level: 0, pool);

        var lumaAfter = Interior(inset).Select(i => EncodedLuma(r, g, b, i)).ToArray();
        var chromaAfter = Stats(
            Interior(inset).Select(i => SrgbTransfer.Encode(r.Data[i]) - EncodedLuma(r, g, b, i))
        );
        Assert.True(chromaAfter.Variance < chromaBefore.Variance);
        for (int i = 0; i < lumaBefore.Length; i++)
            Near(lumaBefore[i], lumaAfter[i], 1e-3f);
    }

    [Theory]
    [InlineData(0, 3, 4)]
    [InlineData(1, 2, 3)]
    [InlineData(2, 1, 2)]
    [InlineData(3, 0, 1)]
    [InlineData(4, 0, 0)]
    public void TheScalesThatRun_FollowTheLevel(int level, int luminance, int color)
    {
        Assert.Equal(luminance, NoiseReduction.ScalesAt(NoiseReduction.LuminanceThresholds, level));
        Assert.Equal(color, NoiseReduction.ScalesAt(NoiseReduction.ColorThresholds, level));
    }

    [Theory]
    [InlineData(50, 0, 0, 14)]
    [InlineData(0, 50, 0, 30)]
    [InlineData(50, 50, 0, 30)]
    [InlineData(50, 0, 1, 6)]
    [InlineData(0, 50, 1, 14)]
    [InlineData(50, 0, 3, 0)]
    [InlineData(0, 0, 0, 0)]
    public void TheMargin_IsTwiceTheHolesOfTheScalesThatRun(
        float luminance,
        float color,
        int level,
        int margin
    ) => Assert.Equal(margin, NoiseReduction.MarginAt(Settings(luminance, color), level));
}
