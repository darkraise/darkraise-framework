using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class PixelPackTests
{
    private static readonly float[] Specials =
    [
        0f,
        -0f,
        1f,
        0.5f,
        -1e-30f,
        1e-30f,
        float.NaN,
        float.PositiveInfinity,
        float.NegativeInfinity,
        1e9f,
        -1e9f,
        float.MaxValue,
        float.MinValue,
        0.5f / 255f,
        1.5f / 255f,
        254.5f / 255f,
        1.0001f,
        -0.0001f,
    ];

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(16)]
    [InlineData(31)]
    [InlineData(64)]
    [InlineData(67)]
    public void Bgra8_VectorsAgreeWithScalarsAndDepth8(int count)
    {
        var rng = new Random(count);
        var r = new float[count];
        var g = new float[count];
        var b = new float[count];
        var source = new byte[count * 4];
        rng.NextBytes(source);
        for (int i = 0; i < count; i++)
        {
            r[i] = Pick(rng, i);
            g[i] = Pick(rng, i + 5);
            b[i] = Pick(rng, i + 11);
        }
        var scalar = new byte[count * 4];
        var vector = new byte[count * 4];

        PixelPack.Bgra8(r, g, b, source, scalar, count, vectorize: false);
        PixelPack.Bgra8(r, g, b, source, vector, count, vectorize: true);

        Assert.Equal(scalar, vector);
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(Depth8.FromUnit(b[i]), scalar[i * 4]);
            Assert.Equal(Depth8.FromUnit(g[i]), scalar[i * 4 + 1]);
            Assert.Equal(Depth8.FromUnit(r[i]), scalar[i * 4 + 2]);
            Assert.Equal(source[i * 4 + 3], scalar[i * 4 + 3]);
        }
    }

    private static float Pick(Random rng, int i) =>
        i % 3 == 0 ? Specials[rng.Next(Specials.Length)] : (float)(rng.NextDouble() * 1.4 - 0.2);
}
