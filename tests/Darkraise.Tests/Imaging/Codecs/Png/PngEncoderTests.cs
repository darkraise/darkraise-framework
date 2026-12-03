using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class PngEncoderTests
{
    private static readonly PngCodec Codec = new();

    private static MemoryPixelSink Decode(byte[] file)
    {
        var sink = new MemoryPixelSink();
        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), TestPng.ToBgra(sink), CancellationToken.None);
        return sink;
    }

    private static byte[] Encode(byte[] pixels, SizeI size, PixelFormat format)
    {
        using var buffer = PixelBuffer.Wrap(pixels, size.Width, size.Height, format, format.MinStride(0, size.Width));
        using var output = new MemoryStream();
        Codec.Encode([new EncodeFrame(buffer)], output, new PngEncoderOptions(), CancellationToken.None);
        return output.ToArray();
    }

    // Noise does not compress, so the image data is as large as the pixels.
    private static byte[] Noise(int length)
    {
        var bytes = new byte[length];
        uint state = 2463534242;
        for (int i = 0; i < length; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            bytes[i] = (byte)state;
        }
        return bytes;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(37, 29)]
    [InlineData(300, 270)]
    public void Encode_Bgra8_DecodesBackToTheSamePixels(int width, int height)
    {
        byte[] pixels = SyntheticImage.BgraWithAlpha(width, height);

        var sink = Decode(Encode(pixels, new SizeI(width, height), PixelFormat.Bgra8));

        Assert.Equal(new SizeI(width, height), sink.Header!.Size);
        Assert.Equal(PixelFormat.Bgra8, sink.Header.Format);
        Assert.Equal(pixels, sink.Pixels);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(37, 29)]
    [InlineData(300, 270)]
    public void Encode_Bgra16_DecodesBackToTheSamePixels(int width, int height)
    {
        byte[] pixels = SyntheticImage.Bgra16(width, height, seed: 11);

        var sink = Decode(Encode(pixels, new SizeI(width, height), PixelFormat.Bgra16));

        Assert.Equal(new SizeI(width, height), sink.Header!.Size);
        Assert.Equal(PixelFormat.Bgra16, sink.Header.Format);
        Assert.Equal(pixels, sink.Pixels);
    }

    // All-zero pixels are one transparent colour, so the smallest form is gray 1 whose tRNS key marks black.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Encode_WritesAnRgbaImageWithNoAncillaryChunks(bool wide)
    {
        var format = wide ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        byte[] file = Encode(new byte[5 * 3 * format.BytesPerPixel(0)], new SizeI(5, 3), format);

        var png = PngChunkReader.Read(ByteSource.FromMemory(file));

        Assert.Equal(new PngHeader(5, 3, 1, PngColorType.Gray, Interlaced: false), png.Header);
        Assert.Equal(new[] { "IHDR", "tRNS", "IDAT", "IEND" }, PngFixture.ChunkTypes(file));
    }

    [Fact]
    public void Encode_IsDeterministic()
    {
        byte[] pixels = SyntheticImage.BgraWithAlpha(64, 48);

        Assert.Equal(Encode(pixels, new SizeI(64, 48), PixelFormat.Bgra8), Encode(pixels, new SizeI(64, 48), PixelFormat.Bgra8));
    }

    [Fact]
    public void Encode_SplitsLargeImageDataIntoOneMebibyteChunks()
    {
        var size = new SizeI(700, 700);
        byte[] pixels = Noise(size.Width * size.Height * 4);

        byte[] file = Encode(pixels, size, PixelFormat.Bgra8);

        var segments = PngChunkReader.Read(ByteSource.FromMemory(file)).ReadImageSegments();
        Assert.True(segments.Count >= 2);
        Assert.All(segments.Take(segments.Count - 1), segment => Assert.Equal(1024 * 1024, segment.Length));
        Assert.InRange(segments[^1].Length, 1, 1024 * 1024);
        Assert.Equal(pixels, Decode(file).Pixels);
    }

    [Fact]
    public void Encode_ReadsOnlyTheImageFromALongerBuffer()
    {
        byte[] pixels = SyntheticImage.BgraWithAlpha(6, 4);
        byte[] padded = [.. pixels, 1, 2, 3, 4, 5];

        Assert.Equal(pixels, Decode(Encode(padded, new SizeI(6, 4), PixelFormat.Bgra8)).Pixels);
    }

    [Fact]
    public void Encode_Gray8IsAccepted_AndCmyk8IsRefused()
    {
        byte[] gray = [0, 85, 170, 255];

        var sink = new MemoryPixelSink();
        Codec.Decode(
            ByteSource.FromMemory(Encode(gray, new SizeI(2, 2), PixelFormat.Gray8)),
            new DecodeRequest(),
            sink,
            CancellationToken.None
        );

        Assert.Equal(PixelFormat.Gray8, sink.Header!.Format);
        Assert.Equal(gray, sink.Pixels);
        Assert.Equal(
            "frames",
            Assert.Throws<ArgumentException>(() => Encode(new byte[16], new SizeI(2, 2), PixelFormat.Cmyk8)).ParamName
        );
    }

    [Theory]
    [InlineData(0, 4, "width")]
    [InlineData(4, 0, "height")]
    [InlineData(-1, 4, "width")]
    public void Encode_AnEmptySize_IsRefused(int width, int height, string parameter) =>
        Assert.Equal(
            parameter,
            Assert
                .Throws<ArgumentOutOfRangeException>(() => Encode(new byte[64], new SizeI(width, height), PixelFormat.Bgra8))
                .ParamName
        );

    [Fact]
    public void Encode_ABufferShorterThanTheImage_IsRefused() =>
        Assert.Equal(
            "memory",
            Assert
                .Throws<ArgumentException>(() => Encode(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4), PixelFormat.Bgra8))
                .ParamName
        );
}
