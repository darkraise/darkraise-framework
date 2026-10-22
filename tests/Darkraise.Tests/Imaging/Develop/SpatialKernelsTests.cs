using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class SpatialKernelsTests
{
    private static void Near(float expected, float actual, float tolerance) =>
        Assert.True(MathF.Abs(expected - actual) <= tolerance, $"{actual} is not within {tolerance} of {expected}");

    private static float[] Filled(int n, float v)
    {
        var a = new float[n];
        Array.Fill(a, v);
        return a;
    }

    [Fact]
    public void ThePool_CountsWhatIsOutstanding()
    {
        var pool = new PlanePool();
        var a = pool.Rent(10, 7);
        var b = pool.Rent(3, 3);
        Assert.Equal(2, pool.Outstanding);
        Assert.True(a.Data.Length >= 70);
        a.Dispose();
        a.Dispose();
        Assert.Equal(1, pool.Outstanding);
        b.Dispose();
        Assert.Equal(0, pool.Outstanding);
    }

    [Fact]
    public void B3Smooth_OfAConstant_IsTheConstant()
    {
        const int w = 13,
            h = 9;
        var dst = new float[w * h];
        SpatialKernels.B3Smooth(Filled(w * h, 0.4f), dst, new float[w * h], w, h, hole: 2);
        Assert.All(dst, v => Near(0.4f, v, 1e-6f));
    }

    [Fact]
    public void B3Smooth_SpreadsAnImpulseOverItsHoles()
    {
        const int w = 21,
            h = 21;
        var src = new float[w * h];
        src[10 * w + 10] = 1f;
        var dst = new float[w * h];
        SpatialKernels.B3Smooth(src, dst, new float[w * h], w, h, hole: 2);
        Near(36f / 256f, dst[10 * w + 10], 1e-6f);
        Near(24f / 256f, dst[10 * w + 12], 1e-6f);
        Near(6f / 256f, dst[10 * w + 14], 1e-6f);
        Near(16f / 256f, dst[12 * w + 12], 1e-6f);
        Assert.Equal(0f, dst[10 * w + 11]);
    }

    [Theory]
    [InlineData(0.25f, 1)]
    [InlineData(1f, 3)]
    [InlineData(3f, 9)]
    public void GaussianWeights_SumToOne_OverThreeSigma(float sigma, int radius)
    {
        var weights = SpatialKernels.GaussianWeights(sigma);
        Assert.Equal(2 * radius + 1, weights.Length);
        Near(1f, weights.Sum(), 1e-5f);
        Assert.Equal(weights[0], weights[^1]);
    }

    [Fact]
    public void Gaussian_OfAConstant_IsTheConstant()
    {
        const int w = 8,
            h = 6;
        var dst = new float[w * h];
        SpatialKernels.Gaussian(Filled(w * h, 0.7f), dst, new float[w * h], w, h, SpatialKernels.GaussianWeights(1.5f));
        Assert.All(dst, v => Near(0.7f, v, 1e-5f));
    }

    [Fact]
    public void Range3x3_IsTheNeighbourhoodMinimumAndMaximum_ClampedAtTheEdges()
    {
        const int w = 4,
            h = 3;
        float[] src = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
        var lo = new float[w * h];
        var hi = new float[w * h];
        SpatialKernels.Range3x3(src, w, h, lo, hi);
        Assert.Equal(0f, lo[0]);
        Assert.Equal(5f, hi[0]);
        Assert.Equal(0f, lo[5]);
        Assert.Equal(10f, hi[5]);
        Assert.Equal(6f, lo[11]);
        Assert.Equal(11f, hi[11]);
    }

    [Fact]
    public void TheWorkingLumaWeights_SumToOne()
    {
        Near(1f, WorkingLuma.R + WorkingLuma.G + WorkingLuma.B, 1e-4f);
        Assert.InRange(WorkingLuma.G, 0.70f, 0.73f);
    }

    [Fact]
    public void LumaChroma_RoundTripsToATableStep()
    {
        var rng = new Random(3);
        const int n = 2000;
        var r = new float[n];
        var g = new float[n];
        var b = new float[n];
        for (int i = 0; i < n; i++)
        {
            r[i] = (float)rng.NextDouble();
            g[i] = (float)rng.NextDouble();
            b[i] = (float)rng.NextDouble();
        }
        var r0 = (float[])r.Clone();
        var g0 = (float[])g.Clone();
        var b0 = (float[])b.Clone();

        SpatialKernels.ToLumaChroma(r, g, b, n);
        for (int i = 0; i < n; i++)
            Near(WorkingLuma.Of(SrgbTransfer.Encode(r0[i]), SrgbTransfer.Encode(g0[i]), SrgbTransfer.Encode(b0[i])), r[i], 1e-6f);
        SpatialKernels.FromLumaChroma(r, g, b, n);

        for (int i = 0; i < n; i++)
        {
            Near(r0[i], r[i], 1e-3f);
            Near(g0[i], g[i], 1e-3f);
            Near(b0[i], b[i], 1e-3f);
        }
    }

    private static float[] Noise(int n, int seed)
    {
        var rng = new Random(seed);
        var a = new float[n];
        for (int i = 0; i < n; i++)
            a[i] = (float)rng.NextDouble();
        return a;
    }

    private static void SameBits(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(
                BitConverter.SingleToInt32Bits(expected[i]) == BitConverter.SingleToInt32Bits(actual[i]),
                $"index {i}: {actual[i]} differs from {expected[i]}"
            );
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(5, 3, 2)]
    [InlineData(8, 8, 1)]
    [InlineData(17, 9, 4)]
    [InlineData(40, 23, 2)]
    [InlineData(70, 5, 8)]
    public void B3Smooth_VectorsAgreeWithScalarsBitForBit(int w, int h, int hole)
    {
        var src = Noise(w * h, 7);
        var scalar = new float[w * h];
        var vector = new float[w * h];
        SpatialKernels.B3Smooth(src, scalar, new float[w * h], w, h, hole, vectorize: false);
        SpatialKernels.B3Smooth(src, vector, new float[w * h], w, h, hole, vectorize: true);
        SameBits(scalar, vector);
    }

    [Theory]
    [InlineData(1, 1, 0.5f)]
    [InlineData(5, 3, 0.5f)]
    [InlineData(8, 8, 0.8f)]
    [InlineData(17, 9, 2.2f)]
    [InlineData(40, 23, 1.4f)]
    [InlineData(70, 5, 3.1f)]
    public void Gaussian_VectorsAgreeWithScalarsBitForBit(int w, int h, float sigma)
    {
        var src = Noise(w * h, 11);
        var weights = SpatialKernels.GaussianWeights(sigma);
        var scalar = new float[w * h];
        var vector = new float[w * h];
        SpatialKernels.Gaussian(src, scalar, new float[w * h], w, h, weights, vectorize: false);
        SpatialKernels.Gaussian(src, vector, new float[w * h], w, h, weights, vectorize: true);
        SameBits(scalar, vector);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(9, 4)]
    [InlineData(10, 5)]
    [InlineData(11, 3)]
    [InlineData(18, 6)]
    [InlineData(19, 1)]
    [InlineData(40, 23)]
    [InlineData(70, 5)]
    public void Range3x3_VectorsAgreeWithScalarsBitForBit(int w, int h)
    {
        var rng = new Random(w * 31 + h);
        float[] palette = [-0f, 0f, 0.25f, -0.25f, 0.5f, 1f, 1.5f];
        var src = new float[w * h];
        for (int i = 0; i < src.Length; i++)
            src[i] = palette[rng.Next(palette.Length)];
        var loScalar = new float[w * h];
        var hiScalar = new float[w * h];
        var loVector = new float[w * h];
        var hiVector = new float[w * h];
        SpatialKernels.Range3x3(src, w, h, loScalar, hiScalar, vectorize: false);
        SpatialKernels.Range3x3(src, w, h, loVector, hiVector, vectorize: true);
        SameBits(loScalar, loVector);
        SameBits(hiScalar, hiVector);
    }
}
