using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class SharpeningTests
{
    private const int W = 48,
        H = 32;

    private static void Near(float expected, float actual, float tolerance) =>
        Assert.True(MathF.Abs(expected - actual) <= tolerance, $"{actual} is not within {tolerance} of {expected}");

    private static SpatialSettings Settings(float amount, float radius = 1f, float detail = 25, float masking = 0) =>
        new(0, 0, amount, radius, detail, masking, 0, 0);

    private static (FloatPlane R, FloatPlane G, FloatPlane B) Grey(PlanePool pool, Func<int, int, float> encoded)
    {
        var r = pool.Rent(W, H);
        var g = pool.Rent(W, H);
        var b = pool.Rent(W, H);
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            float v = SrgbTransfer.Decode(encoded(x, y));
            r.Data[y * W + x] = v;
            g.Data[y * W + x] = v;
            b.Data[y * W + x] = v;
        }
        return (r, g, b);
    }

    private static float[] EncodedLuma(FloatPlane r, FloatPlane g, FloatPlane b)
    {
        var y = new float[W * H];
        for (int i = 0; i < y.Length; i++)
            y[i] = WorkingLuma.Of(SrgbTransfer.Encode(r.Data[i]), SrgbTransfer.Encode(g.Data[i]), SrgbTransfer.Encode(b.Data[i]));
        return y;
    }

    // A soft step from 0.3 to 0.7, shaped like a blurred edge so an unsharp mask can steepen it.
    private static float SoftStep(int x, int _) => 0.3f + 0.4f / (1f + MathF.Exp(-(x - 23.5f) / 1.2f));

    private static int InsideTheBand(float[] luma)
    {
        int row = (H / 2) * W,
            count = 0;
        for (int x = 0; x < W; x++)
        {
            float v = luma[row + x];
            if (v > 0.34f && v < 0.66f)
                count++;
        }
        return count;
    }

    [Fact]
    public void Amount100_ShortensTheRiseOfASoftStep()
    {
        var pool = new PlanePool();
        var (r, g, b) = Grey(pool, SoftStep);
        int before = InsideTheBand(EncodedLuma(r, g, b));

        Sharpening.Apply(r, g, b, Settings(100, detail: 100), level: 0, pool);

        int after = InsideTheBand(EncodedLuma(r, g, b));
        Assert.True(after < before, $"{before} samples inside the 10-90% band before, {after} after");
    }

    // An all-NaN neighbourhood has no range: its bounds cross. The patch reaches the last columns, which the scalar loop
    // takes.
    [Theory]
    [InlineData(SharpeningPreview.None)]
    [InlineData(SharpeningPreview.Detail)]
    public void NaN_samples_stay_where_they_are(SharpeningPreview preview)
    {
        var pool = new PlanePool();
        var (r, g, b) = Grey(pool, (x, y) => x >= W - 6 && y < 6 ? float.NaN : SoftStep(x, y));
        SpatialSettings settings = Settings(100) with { Preview = preview };

        if (preview == SharpeningPreview.None)
            Sharpening.Apply(r, g, b, settings, level: 0, pool);
        else
            Sharpening.Analyse(r, g, b, settings, level: 0, pool);

        Assert.True(float.IsNaN(r.Data[W - 1]));
        for (int y = 16; y < H; y++)
        for (int x = 0; x < W; x++)
            Assert.True(float.IsFinite(r.Data[(y * W) + x]), $"({x}, {y})");
    }

    [Fact]
    public void Detail0_NeverLeavesTheNeighbourhoodRange()
    {
        var pool = new PlanePool();
        var (r, g, b) = Grey(pool, SoftStep);
        var input = EncodedLuma(r, g, b);
        var lo = new float[W * H];
        var hi = new float[W * H];
        SpatialKernels.Range3x3(input, W, H, lo, hi);

        Sharpening.Apply(r, g, b, Settings(150, detail: 0), level: 0, pool);

        var output = EncodedLuma(r, g, b);
        for (int i = 0; i < output.Length; i++)
            Assert.InRange(output[i], lo[i] - 1e-3f, hi[i] + 1e-3f);
    }

    [Fact]
    public void Detail0_ClampsTheOvershootOfAHardStep()
    {
        // A soft step never overshoots its 3x3 range, so only a hard one shows the clamp at work.
        static float Hard(int x, int _) => x < W / 2 ? 0.3f : 0.7f;
        var pool = new PlanePool();
        var (r, g, b) = Grey(pool, Hard);
        var input = EncodedLuma(r, g, b);
        var lo = new float[W * H];
        var hi = new float[W * H];
        SpatialKernels.Range3x3(input, W, H, lo, hi);
        var (r2, g2, b2) = Grey(pool, Hard);

        Sharpening.Apply(r, g, b, Settings(150, detail: 0), level: 0, pool);
        Sharpening.Apply(r2, g2, b2, Settings(150, detail: 100), level: 0, pool);

        var clamped = EncodedLuma(r, g, b);
        var plain = EncodedLuma(r2, g2, b2);
        int edge = (H / 2) * W + W / 2;
        Assert.True(plain[edge] > hi[edge] + 0.01f, $"Detail 100 gave {plain[edge]}, range top {hi[edge]}");
        for (int i = 0; i < clamped.Length; i++)
            Assert.InRange(clamped[i], lo[i] - 1e-3f, hi[i] + 1e-3f);
    }

    [Fact]
    public void Detail100_IsAPlainUnsharpMask()
    {
        var pool = new PlanePool();
        var (r, g, b) = Grey(pool, SoftStep);
        var input = EncodedLuma(r, g, b);
        var blur = new float[W * H];
        SpatialKernels.Gaussian(input, blur, new float[W * H], W, H, SpatialKernels.GaussianWeights(1.5f));

        Sharpening.Apply(r, g, b, Settings(80, radius: 1.5f, detail: 100), level: 0, pool);

        var output = EncodedLuma(r, g, b);
        for (int i = 0; i < output.Length; i++)
            Near(input[i] + 0.8f * (input[i] - blur[i]), output[i], 2e-3f);
    }

    [Fact]
    public void Masking100_SparesAFlatNoisyPatch_ButSharpensAStep()
    {
        var pool = new PlanePool();
        var rng = new Random(21);
        var noise = new float[W * H];
        for (int i = 0; i < noise.Length; i++)
            noise[i] = 0.017f * (float)(rng.NextDouble() * 2 - 1);
        var (r, g, b) = Grey(pool, (x, y) => x < W / 2 ? 0.5f + noise[y * W + x] : (y < H / 2 ? 0.25f : 0.75f));
        var before = (float[])r.Data.Clone();
        var input = EncodedLuma(r, g, b);

        Sharpening.Apply(r, g, b, Settings(150, detail: 100, masking: 100), level: 0, pool);

        var output = EncodedLuma(r, g, b);
        for (int y = 4; y < H - 4; y++)
        for (int x = 4; x < W / 2 - 4; x++)
            Near(before[y * W + x], r.Data[y * W + x], 1e-4f);
        int edge = (H / 2) * W + (W * 3 / 4);
        Assert.True(MathF.Abs(output[edge] - input[edge]) > 0.01f);
    }

    [Theory]
    [InlineData(1f, 0, true, 4)]
    [InlineData(3f, 0, true, 10)]
    [InlineData(1f, 1, true, 3)]
    [InlineData(1f, 2, true, 2)]
    [InlineData(1f, 3, false, 0)]
    [InlineData(0.5f, 2, false, 0)]
    public void TheStepRunsAndReadsAMargin_ByLevel(float radius, int level, bool runs, int margin)
    {
        var s = Settings(100, radius);
        Assert.Equal(runs, Sharpening.RunsAt(s, level));
        Assert.Equal(margin, Sharpening.MarginAt(s, level));
    }

    [Fact]
    public void AmountZero_NeverRuns()
    {
        Assert.False(Sharpening.RunsAt(Settings(0, 3f), 0));
        Assert.Equal(0, Sharpening.MarginAt(Settings(0, 3f), 0));
    }
}
