namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

public class BlockEncodeTests
{
    [Fact]
    public void PerBlockEncoders_MatchTheWholeImageEncoders()
    {
        byte[] rgba = KtexFileTests.Noise(10, 6, 3);
        byte[] bc1 = BlockCompression.EncodeBc1(rgba, 10, 6),
            bc3 = BlockCompression.EncodeBc3(rgba, 10, 6);
        Span<byte> b8 = stackalloc byte[8],
            b16 = stackalloc byte[16];
        for (int gy = 0; gy < 2; gy++)
        for (int gx = 0; gx < 3; gx++)
        {
            int i = gy * 3 + gx;
            BlockCompression.EncodeBc1Block(rgba, 10, 6, gx, gy, b8);
            Assert.True(b8.SequenceEqual(bc1.AsSpan(i * 8, 8)));
            BlockCompression.EncodeBc3Block(rgba, 10, 6, gx, gy, b16);
            Assert.True(b16.SequenceEqual(bc3.AsSpan(i * 16, 16)));
        }
    }

    [Fact]
    public void Halve_AveragesTwoByTwoAndClampsOddEdges()
    {
        byte[] src = [0, 0, 0, 0, 4, 8, 12, 16, 8, 16, 24, 32, 12, 24, 36, 48];
        var (rgba, w, h) = PremultipliedHalving.Halve(src, 2, 2);
        Assert.Equal((1, 1), (w, h));
        Assert.Equal(new byte[] { 6, 12, 18, 24 }, rgba);
        var (_, w3, h3) = PremultipliedHalving.Halve(new byte[3 * 4], 3, 1);
        Assert.Equal((1, 1), (w3, h3));
    }
}
