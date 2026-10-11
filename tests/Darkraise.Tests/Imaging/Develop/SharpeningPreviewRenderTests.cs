using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class SharpeningPreviewRenderTests
{
    private const int Size = 48;

    private static SpatialSettings Settings(SharpeningPreview preview, float amount = 0, float masking = 0, float radius = 1) =>
        new(0, 0, amount, radius, 25, masking, 0, 0, Preview: preview);

    private static (FloatPlane R, FloatPlane G, FloatPlane B) Planes(PlanePool pool, Func<int, int, float> encoded)
    {
        var r = pool.Rent(Size, Size);
        var g = pool.Rent(Size, Size);
        var b = pool.Rent(Size, Size);
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            float v = encoded(x, y);
            r.Data[y * Size + x] = SrgbTransfer.Decode(Math.Clamp(v + 0.05f, 0f, 1f));
            g.Data[y * Size + x] = SrgbTransfer.Decode(v);
            b.Data[y * Size + x] = SrgbTransfer.Decode(Math.Clamp(v - 0.05f, 0f, 1f));
        }
        return (r, g, b);
    }

    private static float[] Analyse(SpatialSettings s, Func<int, int, float> encoded, int level = 0)
    {
        var pool = new PlanePool();
        var (r, g, b) = Planes(pool, encoded);
        Sharpening.Analyse(r, g, b, s, level, pool);
        for (int i = 0; i < Size * Size; i++)
        {
            Assert.Equal(r.Data[i], g.Data[i]);
            Assert.Equal(g.Data[i], b.Data[i]);
        }
        var result = r.Data[..(Size * Size)];
        r.Dispose();
        g.Dispose();
        b.Dispose();
        Assert.Equal(0, pool.Outstanding);
        return result;
    }

    private static float Edge(int x, int y) => x < Size / 2 ? 0.3f : 0.7f;

    [Fact]
    public void Masking_WithMaskingAtZero_IsWhite() =>
        Assert.All(Analyse(Settings(SharpeningPreview.Masking), Edge), v => Assert.Equal(1f, v));

    [Fact]
    public void Masking_AtAmountZero_StillShowsTheMask()
    {
        var grey = Analyse(Settings(SharpeningPreview.Masking, masking: 60), Edge);
        int mid = Size / 2 * Size;

        Assert.True(grey[mid + Size / 2] > 0.9f, "the edge is not white");
        Assert.True(grey[mid + 4] < 0.1f, "the flat area is not black");
    }

    [Fact]
    public void Radius_OnAFlatField_IsMidGrey() =>
        Assert.All(Analyse(Settings(SharpeningPreview.Radius, amount: 80), (_, _) => 0.4f), v => Assert.Equal(0.5f, v, 1e-5f));

    [Fact]
    public void Detail_AtAmountZero_IsMidGrey() =>
        Assert.All(Analyse(Settings(SharpeningPreview.Detail), Edge), v => Assert.Equal(0.5f, v, 1e-5f));

    [Fact]
    public void Amount_AtAmountZero_IsTheEncodedLuma()
    {
        var grey = Analyse(Settings(SharpeningPreview.Amount), Edge);
        float expected = WorkingLuma.Of(0.35f, 0.3f, 0.25f);

        Assert.Equal(expected, grey[Size / 2 * Size + 4], 1e-3f);
    }

    [Fact]
    public void Radius_AtAnEdge_IsHalfPlusFourTimesTheDetail()
    {
        var pool = new PlanePool();
        var (r, g, b) = Planes(pool, Edge);
        var s = Settings(SharpeningPreview.Radius, amount: 50);
        int n = Size * Size;
        var luma = new float[n];
        for (int i = 0; i < n; i++)
            luma[i] = WorkingLuma.Of(
                SrgbTransfer.Encode(r.Data[i]),
                SrgbTransfer.Encode(g.Data[i]),
                SrgbTransfer.Encode(b.Data[i])
            );
        var blur = new float[n];
        SpatialKernels.Gaussian(luma, blur, new float[n], Size, Size, SpatialKernels.GaussianWeights(Sharpening.SigmaAt(s, 0)));

        Sharpening.Analyse(r, g, b, s, 0, pool);

        int at = Size / 2 * Size + Size / 2;
        Assert.Equal(Math.Clamp(0.5f + 4f * (luma[at] - blur[at]), 0f, 1f), Math.Clamp(r.Data[at], 0f, 1f), 1e-5f);
    }

    [Theory]
    [InlineData(SharpeningPreview.Amount)]
    [InlineData(SharpeningPreview.Detail)]
    public void AmountAndDetail_AtAnEdge_MatchTheirFormulas(SharpeningPreview mode)
    {
        var pool = new PlanePool();
        var (r, g, b) = Planes(pool, Edge);
        var s = new SpatialSettings(0, 0, 80, 1, 60, 0, 0, 0, Preview: mode);
        int n = Size * Size;
        var luma = new float[n];
        for (int i = 0; i < n; i++)
            luma[i] = WorkingLuma.Of(
                SrgbTransfer.Encode(r.Data[i]),
                SrgbTransfer.Encode(g.Data[i]),
                SrgbTransfer.Encode(b.Data[i])
            );
        var blur = new float[n];
        SpatialKernels.Gaussian(luma, blur, new float[n], Size, Size, SpatialKernels.GaussianWeights(Sharpening.SigmaAt(s, 0)));
        var lo = new float[n];
        var hi = new float[n];
        SpatialKernels.Range3x3(luma, Size, Size, lo, hi);

        Sharpening.Analyse(r, g, b, s, 0, pool);

        foreach (int at in new[] { Size / 2 * Size + Size / 2 - 1, Size / 2 * Size + Size / 2 })
        {
            float v = luma[at];
            float sharpened = v + 0.8f * (v - blur[at]);
            float limited = Math.Clamp(sharpened, lo[at], hi[at]);
            float shaped = limited + (sharpened - limited) * 0.6f;
            float expected = mode == SharpeningPreview.Amount ? sharpened : 0.5f + 4f * (shaped - v);
            Assert.True(
                MathF.Abs(expected - (mode == SharpeningPreview.Amount ? v : 0.5f)) > 1e-3f,
                "the fixture does not exercise this mode's formula"
            );
            Assert.Equal(expected, r.Data[at], 1e-5f);
        }
    }

    [Fact]
    public void AtLevel3_TheAnalysisRunsAtTheFlooredSigma()
    {
        var grey = Analyse(Settings(SharpeningPreview.Radius, radius: 1), Edge, level: 3);
        var atFloor = Analyse(Settings(SharpeningPreview.Radius, radius: 0.25f), Edge, level: 0);

        Assert.Contains(grey, v => MathF.Abs(v - 0.5f) > 1e-4f);
        Assert.Equal(atFloor, grey);
    }
}
