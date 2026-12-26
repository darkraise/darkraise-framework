using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// A9 and D15: the README's AVIF decoding sample is this test's code and runs.
public sealed class ReadmeAvifDecodeTests
{
    [Fact]
    public void Decoding_sample()
    {
        ReadmeResamplingColourTests.AssertTheReadmeShows(
            "### AVIF decoding",
            "avif-decode",
            "Codecs/Avif/ReadmeAvifDecodeTests.cs"
        );
        byte[] avif = Encoded(40, 24);
        // README:avif-decode
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using var sink = new BufferSink();
        ImageInfo info = registry.Decode(ByteSource.FromMemory(avif), new DecodeRequest { ApplyFilmGrain = false }, sink);
        using PixelBuffer image = sink.TakeBuffer();
        // README:end

        Assert.Equal("avif", info.FormatId);
        Assert.Equal((40, 24, PixelFormat.Rgb8), (image.Width, image.Height, image.Format));
    }

    private static byte[] Encoded(int width, int height)
    {
        using PixelBuffer image = PixelBuffer.Allocate(width, height, PixelFormat.Rgb8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = image.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                row[(x * 3) + 0] = (byte)(x * 255 / width);
                row[(x * 3) + 1] = (byte)(y * 255 / height);
                row[(x * 3) + 2] = (byte)((x + y) & 0xFF);
            }
        }

        using var stream = new MemoryStream();
        new AvifCodec().Encode([new EncodeFrame(image)], stream, new AvifEncoderOptions { Speed = 9 }, CancellationToken.None);
        return stream.ToArray();
    }
}
