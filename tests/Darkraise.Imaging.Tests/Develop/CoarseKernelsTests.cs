using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CoarseKernelsTests
{
    private static void Near(float expected, float actual, float tolerance) =>
        Assert.True(
            MathF.Abs(expected - actual) <= tolerance,
            $"{actual} is not within {tolerance} of {expected}"
        );

    private static float[] Noise(int n, int seed)
    {
        var rng = new Random(seed);
        var a = new float[n];
        for (int i = 0; i < n; i++)
            a[i] = (float)rng.NextDouble();
        return a;
    }

    private static float Brute(
        float[] src,
        int w,
        int h,
        int x,
        int y,
        int r,
        Func<IEnumerable<float>, float> reduce
    )
    {
        var window = new List<float>();
        for (int j = Math.Max(0, y - r); j <= Math.Min(h - 1, y + r); j++)
        for (int i = Math.Max(0, x - r); i <= Math.Min(w - 1, x + r); i++)
            window.Add(src[j * w + i]);
        return reduce(window);
    }

    [Theory]
    [InlineData(17, 11, 0)]
    [InlineData(17, 11, 3)]
    [InlineData(9, 23, 6)]
    public void BoxMean_IsTheTruncatedWindowMean(int w, int h, int r)
    {
        var src = Noise(w * h, 1);
        var dst = new float[w * h];
        CoarseKernels.BoxMean(src, dst, new float[w * h], w, h, r);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            Near(Brute(src, w, h, x, y, r, v => v.Average()), dst[y * w + x], 1e-4f);
    }

    [Theory]
    [InlineData(23, 19, 0)]
    [InlineData(23, 19, 1)]
    [InlineData(23, 19, 4)]
    [InlineData(7, 30, 5)]
    public void MinFilter_IsTheTruncatedWindowMinimum(int w, int h, int r)
    {
        var src = Noise(w * h, 2);
        var dst = new float[w * h];
        CoarseKernels.MinFilter(src, dst, new float[w * h], w, h, r);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            Assert.Equal(Brute(src, w, h, x, y, r, v => v.Min()), dst[y * w + x]);
    }

    [Fact]
    public void BrightestMean_AveragesTheBrightestPixels()
    {
        const int n = 1000;
        var dark = new float[n];
        var r = new float[n];
        var g = new float[n];
        var b = new float[n];
        Array.Fill(dark, 0.1f);
        Array.Fill(r, 0.2f);
        Array.Fill(g, 0.2f);
        Array.Fill(b, 0.2f);
        dark[500] = 0.9f;
        r[500] = 0.8f;
        g[500] = 0.7f;
        b[500] = 0.6f;

        var a = CoarseKernels.BrightestMean(dark, r, g, b, n, 0.001f);

        Near(0.8f, a.R, 1e-5f);
        Near(0.7f, a.G, 1e-5f);
        Near(0.6f, a.B, 1e-5f);
    }

    [Fact]
    public void BrightestMean_OfABlackImage_IsItsMean()
    {
        const int n = 100;
        var zero = new float[n];
        var r = Noise(n, 6);
        var a = CoarseKernels.BrightestMean(zero, r, r, r, n, 0.001f);
        Near(r.Average(), a.R, 1e-5f);
    }

    [Fact]
    public void GuidedCoefficients_WithTinyEpsilon_ReproduceTheGuide()
    {
        const int w = 40,
            h = 30;
        var guide = Noise(w * h, 3);
        var a = new float[w * h];
        var b = new float[w * h];
        CoarseKernels.GuidedCoefficients(guide, guide, w, h, 2, 1e-8f, a, b, new PlanePool());
        for (int i = 0; i < w * h; i++)
            Near(guide[i], a[i] * guide[i] + b[i], 1e-3f);
    }

    [Fact]
    public void GuidedCoefficients_WithHugeEpsilon_GiveTheSmoothedInput()
    {
        const int w = 40,
            h = 30;
        var guide = Noise(w * h, 4);
        var input = Noise(w * h, 5);
        var a = new float[w * h];
        var b = new float[w * h];
        CoarseKernels.GuidedCoefficients(guide, input, w, h, 3, 1e6f, a, b, new PlanePool());
        var mean = new float[w * h];
        var twice = new float[w * h];
        CoarseKernels.BoxMean(input, mean, new float[w * h], w, h, 3);
        CoarseKernels.BoxMean(mean, twice, new float[w * h], w, h, 3);
        for (int i = 0; i < w * h; i++)
        {
            Near(0f, a[i], 1e-4f);
            Near(twice[i], b[i], 1e-4f);
        }
    }

    [Fact]
    public void GuidedCoefficients_SelfGuided_KeepAStep()
    {
        const int w = 40,
            h = 10;
        var step = new float[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            step[y * w + x] = x < w / 2 ? -3f : 1f;
        var a = new float[w * h];
        var b = new float[w * h];
        CoarseKernels.GuidedCoefficients(step, step, w, h, 4, 0.1f, a, b, new PlanePool());
        for (int i = 0; i < w * h; i++)
            Near(step[i], a[i] * step[i] + b[i], 0.3f);
    }
}
