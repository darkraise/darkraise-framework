using Darkraise.Imaging.Benchmarks.Kernels;
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks.Kernels;

public sealed class TileBlendTests
{
    [Fact]
    public void FullOpacity_YieldsSource()
    {
        byte[] src = [10, 20, 30, 255],
            dst = [200, 200, 200, 200],
            outp = new byte[4];
        TileBlend.Normal(src, dst, outp, opacity: 255);
        Assert.Equal(src, outp);
    }

    [Fact]
    public void HalfOpacity_IsRoundedMidpoint()
    {
        byte[] src = [100, 100, 100, 100],
            dst = [200, 200, 200, 200],
            outp = new byte[4];
        TileBlend.Normal(src, dst, outp, opacity: 128);
        // round((100*128 + 200*127)/255) = round(38200/255) = round(149.8) = 150
        Assert.Equal(new byte[] { 150, 150, 150, 150 }, outp);
    }

    [Fact]
    public void ScalarAndVector_AreByteIdentical_OverAFullTile()
    {
        const int n = 256 * 256 * 4;
        var rng = new Random(1234);
        byte[] src = new byte[n],
            dst = new byte[n],
            a = new byte[n],
            b = new byte[n];
        rng.NextBytes(src);
        rng.NextBytes(dst);
        TileBlend.NormalScalar(src, dst, a, opacity: 73);
        TileBlend.NormalVector(src, dst, b, opacity: 73);
        Assert.Equal(a, b);
    }

    [Fact]
    public void ScalarAndVector_AreByteIdentical_OverNon32MultipleTails()
    {
        var rng = new Random(4321);
        foreach (int n in new[] { 33, 100, 1000, 262144 + 5 })
        {
            byte[] src = new byte[n],
                dst = new byte[n],
                a = new byte[n],
                b = new byte[n];
            rng.NextBytes(src);
            rng.NextBytes(dst);
            byte opacity = (byte)(n % 256);
            TileBlend.NormalScalar(src, dst, a, opacity);
            TileBlend.NormalVector(src, dst, b, opacity);
            Assert.Equal(a, b);
        }
    }
}
