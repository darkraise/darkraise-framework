using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class NoiseReductionTextureTests
{
    private const int Size = 96;

    private static SpatialSettings Texture(
        float texture,
        float luminance = 0,
        float color = 0,
        float amount = 0,
        float radius = 1
    ) => new(luminance, color, amount, radius, 25, 0, 0, 0, Texture: texture);

    private static (FloatPlane R, FloatPlane G, FloatPlane B) Planes(
        PlanePool pool,
        Func<int, int, float> encodedGrey,
        float tint = 0f
    )
    {
        var r = pool.Rent(Size, Size);
        var g = pool.Rent(Size, Size);
        var b = pool.Rent(Size, Size);
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            float v = encodedGrey(x, y);
            r.Data[y * Size + x] = SrgbTransfer.Decode(v + tint);
            g.Data[y * Size + x] = SrgbTransfer.Decode(v);
            b.Data[y * Size + x] = SrgbTransfer.Decode(v - tint);
        }
        return (r, g, b);
    }

    private static float Luma(FloatPlane r, FloatPlane g, FloatPlane b, int i) =>
        WorkingLuma.Of(SrgbTransfer.Encode(r.Data[i]), SrgbTransfer.Encode(g.Data[i]), SrgbTransfer.Encode(b.Data[i]));

    private static IEnumerable<int> Interior()
    {
        int inset = NoiseReduction.MarginFor(4);
        for (int y = inset; y < Size - inset; y++)
        for (int x = inset; x < Size - inset; x++)
            yield return y * Size + x;
    }

    private static double LumaVariance(FloatPlane r, FloatPlane g, FloatPlane b)
    {
        var v = Interior().Select(i => (double)Luma(r, g, b, i)).ToArray();
        double mean = v.Average();
        return v.Select(x => (x - mean) * (x - mean)).Average();
    }

    // A midtone pattern whose period puts its energy in full-resolution scales 1 to 3 and whose
    // coefficients sit below the knee, so Texture's gain is near its full value there.
    private static float Pattern(int x, int y) => 0.5f + 0.015f * MathF.Sin(x * 0.55f) * MathF.Sin(y * 0.45f);

    private static double VarianceAfter(float texture, Func<int, int, float>? pattern = null)
    {
        var pool = new PlanePool();
        var (r, g, b) = Planes(pool, pattern ?? Pattern);
        NoiseReduction.Apply(r, g, b, Texture(texture), level: 0, pool);
        return LumaVariance(r, g, b);
    }

    [Fact]
    public void PositiveTexture_RaisesMidBandDetail_AndNegativeLowersIt()
    {
        double plain = VarianceAfter(0);
        Assert.True(VarianceAfter(100) > plain * 1.3, $"{VarianceAfter(100):E3} against {plain:E3}");
        Assert.True(VarianceAfter(-100) < plain * 0.7, $"{VarianceAfter(-100):E3} against {plain:E3}");
    }

    // About 8 px between peaks: the energy sits in full-resolution scale 1, whose weight the coarser
    // pattern above barely reaches.
    private static float FinePattern(int x, int y) => 0.5f + 0.015f * MathF.Sin(x * 0.8f) * MathF.Sin(y * 0.8f);

    [Fact]
    public void Texture_ActsOnTheFinestBandItReaches()
    {
        double plain = VarianceAfter(0, FinePattern);
        Assert.True(VarianceAfter(100, FinePattern) > plain * 1.5, $"{VarianceAfter(100, FinePattern):E3} against {plain:E3}");
        Assert.True(VarianceAfter(-100, FinePattern) < plain * 0.6, $"{VarianceAfter(-100, FinePattern):E3} against {plain:E3}");
    }

    [Theory]
    [InlineData(100)]
    [InlineData(-100)]
    public void AStrongEdge_KeepsItsRiseWithinOnePixel(float texture)
    {
        int Rise(float t)
        {
            var pool = new PlanePool();
            var (r, g, b) = Planes(pool, (x, _) => x < Size / 2 ? 0.25f : 0.75f);
            NoiseReduction.Apply(r, g, b, Texture(t), level: 0, pool);
            int row = (Size / 2) * Size,
                count = 0;
            for (int x = 0; x < Size; x++)
            {
                float v = Luma(r, g, b, row + x);
                if (v > 0.30f && v < 0.70f)
                    count++;
            }
            return count;
        }

        Assert.InRange(Rise(texture) - Rise(0), -1, 1);
    }

    [Fact]
    public void AFlatField_IsUnchanged()
    {
        var pool = new PlanePool();
        var (r, g, b) = Planes(pool, (_, _) => 0.4f, tint: 0.05f);
        var before = Interior().Select(i => (r.Data[i], g.Data[i], b.Data[i])).ToArray();

        NoiseReduction.Apply(r, g, b, Texture(100), level: 0, pool);

        int k = 0;
        foreach (int i in Interior())
        {
            Assert.InRange(r.Data[i] - before[k].Item1, -1e-3f, 1e-3f);
            Assert.InRange(g.Data[i] - before[k].Item2, -1e-3f, 1e-3f);
            Assert.InRange(b.Data[i] - before[k].Item3, -1e-3f, 1e-3f);
            k++;
        }
    }

    [Fact]
    public void Texture_LeavesChromaAlone()
    {
        var pool = new PlanePool();
        var (r, g, b) = Planes(pool, Pattern, tint: 0.04f);
        var chromaBefore = Interior().Select(i => SrgbTransfer.Encode(r.Data[i]) - SrgbTransfer.Encode(b.Data[i])).ToArray();

        NoiseReduction.Apply(r, g, b, Texture(100), level: 0, pool);

        var chromaAfter = Interior().Select(i => SrgbTransfer.Encode(r.Data[i]) - SrgbTransfer.Encode(b.Data[i])).ToArray();
        for (int i = 0; i < chromaBefore.Length; i++)
            Assert.InRange(chromaAfter[i] - chromaBefore[i], -1e-3f, 1e-3f);
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(1, 14)]
    [InlineData(2, 6)]
    [InlineData(3, 2)]
    [InlineData(4, 0)]
    public void TextureAlone_TakesItsMargin(int level, int margin) =>
        Assert.Equal(margin, NoiseReduction.MarginAt(Texture(50), level));

    [Fact]
    public void TheWorstMarginAtLevel0_StaysForty() =>
        Assert.Equal(40, SpatialTileRenderer.MarginAt(Texture(50, luminance: 40, color: 40, amount: 80, radius: 3), 0));

    [Fact]
    public void Texture_DoesNothingFromLevel4Up()
    {
        var s = Texture(100);
        Assert.Equal(0, NoiseReduction.LumaScalesAt(s, 4));
        Assert.Equal(0, NoiseReduction.MarginAt(s, 5));
    }

    [Fact]
    public void TextureForcesAFourthLumaScale_WhereLuminanceRunsThree()
    {
        Assert.Equal(3, NoiseReduction.LumaScalesAt(Texture(0, luminance: 40), 0));
        Assert.Equal(4, NoiseReduction.LumaScalesAt(Texture(10, luminance: 40), 0));
    }
}
