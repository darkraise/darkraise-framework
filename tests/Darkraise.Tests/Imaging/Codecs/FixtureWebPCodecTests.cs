using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class FixtureWebPCodecTests
{
    [Fact]
    public void RoundTrips_AndRecordsItsOptions()
    {
        const int width = 5;
        const int height = 4;
        byte[] pixels = new byte[width * height * 4];
        new Random(22).NextBytes(pixels);
        var codec = new FixtureWebPCodec();
        using var source = PixelBuffer.Allocate(width, height, PixelFormat.Bgra8);
        for (int y = 0; y < height; y++)
            pixels.AsSpan(y * width * 4, width * 4).CopyTo(source.GetRow(0, y));

        using var output = new MemoryStream();
        codec.Encode(
            [new EncodeFrame(source)],
            output,
            new WebPEncoderOptions { Lossless = true, Quality = 60 },
            CancellationToken.None
        );

        byte[] encoded = output.ToArray();
        Assert.Equal(FixtureWebP.Encode(pixels, new SizeI(width, height)), encoded);
        Assert.Equal([(true, 60)], codec.Calls);

        CodecRegistry registry = CodecRegistry.CreateDefault().ToBuilder().Add(codec, CodecPriority.Default + 1).Build();
        using IByteSource bytes = ByteSource.FromMemory(encoded);
        using PixelBuffer decoded = registry.DecodeToBuffer(bytes);
        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
        Assert.Equal(PixelFormat.Bgra8, decoded.Format);
        for (int y = 0; y < height; y++)
            Assert.Equal(pixels.AsSpan(y * width * 4, width * 4).ToArray(), decoded.GetRow(0, y).ToArray());
    }

    [Fact]
    public void EncodeDisabled_RemovesEncodeFromCapabilities()
    {
        var codec = new FixtureWebPCodec { EncodeEnabled = false };

        Assert.Equal(CodecCapabilities.Decode, codec.Capabilities);
        Assert.Equal(CodecCapabilities.Decode | CodecCapabilities.Encode, new FixtureWebPCodec().Capabilities);
    }
}
