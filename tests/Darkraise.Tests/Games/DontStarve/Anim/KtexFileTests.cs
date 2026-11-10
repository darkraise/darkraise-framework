namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;

public class KtexFileTests
{
    internal static byte[] Noise(int w, int h, int seed)
    {
        var rgba = new byte[w * h * 4];
        new Random(seed).NextBytes(rgba);
        return rgba;
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt5, 4, "A6DF1330FD8AE507AEAB77E4401775D641BF96EB058B32595B44D56D0CBA884C")]
    [InlineData(KtexPixelFormat.Dxt1, 3, "F5C55E531DA15EA6499521360C8BB5278C53B98A86D210FDB5C23F76151C5CCD")]
    [InlineData(KtexPixelFormat.Rgba, 2, "EF0E6BAA9257F9860091C59D2E06CB873616D948FA74B373F59037A9D26077C5")]
    public void Encode_OutputBytesAreUnchanged(KtexPixelFormat format, int mips, string sha256) =>
        Assert.Equal(
            sha256,
            Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(KtexEncoder.Encode(Noise(16, 12, 11), 16, 12, format, mips))
            )
        );

    [Theory]
    [InlineData(KtexPixelFormat.Dxt5, 3)]
    [InlineData(KtexPixelFormat.Dxt1, 1)]
    [InlineData(KtexPixelFormat.Rgba, 2)]
    public void Parse_ThenToBytes_IsByteIdentical(KtexPixelFormat format, int mips)
    {
        byte[] bytes = KtexEncoder.Encode(Noise(16, 8, 1), 16, 8, format, mips);
        var file = KtexFile.Parse(bytes);
        Assert.Equal(mips, file.Mips.Count);
        Assert.Equal(bytes, file.ToBytes());
    }

    [Fact]
    public void Decode_PremultipliedReturnsStoredPixels_StraightMatchesTryDecode()
    {
        byte[] premultiplied = [200, 100, 50, 255, 60, 30, 10, 128, 0, 0, 0, 0, 255, 255, 255, 255];
        var file = KtexFile.FromLevels(KtexPixelFormat.Rgba, [new KtexLevel(2, 2, premultiplied)]);
        Assert.Equal(premultiplied, file.Decode(0, KtexAlpha.Premultiplied));
        Assert.True(KtexDecoder.TryDecode(file.ToBytes(), out var image));
        Assert.Equal(image!.Rgba, file.Decode(0, KtexAlpha.Straight));
    }

    [Fact]
    public void Rgb_DecodesWithOpaqueAlpha()
    {
        byte[] px = [10, 20, 30, 255, 40, 50, 60, 255];
        var file = KtexFile.FromLevels(KtexPixelFormat.Rgb, [new KtexLevel(2, 1, px)]);
        Assert.Equal(6, file.Mips[0].Data.Length);
        Assert.Equal(px, file.Decode(0, KtexAlpha.Straight));
        Assert.True(KtexDecoder.TryDecode(file.ToBytes(), out var image));
        Assert.Equal(px, image!.Rgba);
    }

    [Fact]
    public void Rgb_StoresRedFirst()
    {
        // Klei's colour cubes only read as dusk-red and night-blue when the first stored byte is red.
        byte[] px = [200, 100, 50, 255];
        var file = KtexFile.FromLevels(KtexPixelFormat.Rgb, [new KtexLevel(1, 1, px)]);
        Assert.Equal([200, 100, 50], file.Mips[0].Data);
        Assert.Equal(px, file.Decode(0, KtexAlpha.Straight));
    }

    [Fact]
    public void Parse_IsStrict_TryDecode_StaysTolerant()
    {
        byte[] bytes = KtexEncoder.Encode(Noise(8, 8, 2), 8, 8, KtexPixelFormat.Dxt5, 2);
        for (int n = 0; n < bytes.Length; n++)
            Assert.Throws<DstFormatException>(() => KtexFile.Parse(bytes[..n]));
        Assert.Throws<DstFormatException>(() => KtexFile.Parse([.. bytes, 1]));
        Assert.True(KtexDecoder.TryDecode(bytes.AsSpan(..^10), out _));
        // A17: a cut inside level 0 itself still decodes (TryDecode clamps level 0's size).
        byte[] single = KtexEncoder.Encode(Noise(8, 8, 2), 8, 8, KtexPixelFormat.Dxt5, 1);
        Assert.True(KtexDecoder.TryDecode(single.AsSpan(..^10), out var partial));
        Assert.Equal((8, 8), (partial!.Width, partial.Height));
        Assert.True(KtexDecoder.TryDecode([.. bytes, 1], out _));
    }
}
