using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

public sealed class PngEncoderTests
{
    private static MemoryRasterSink Decode(byte[] file)
    {
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(file, sink, CancellationToken.None);
        return sink;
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

        var sink = Decode(PngEncoder.Encode(pixels, new SizeI(width, height), TileFormat.Bgra8));

        Assert.Equal(new SizeI(width, height), sink.Size);
        Assert.Equal(TileFormat.Bgra8, sink.Format);
        Assert.Equal(pixels, sink.Pixels);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(37, 29)]
    [InlineData(300, 270)]
    public void Encode_Bgra16_DecodesBackToTheSamePixels(int width, int height)
    {
        byte[] pixels = SyntheticImage.Bgra16(width, height, seed: 11);

        var sink = Decode(PngEncoder.Encode(pixels, new SizeI(width, height), TileFormat.Bgra16));

        Assert.Equal(new SizeI(width, height), sink.Size);
        Assert.Equal(TileFormat.Bgra16, sink.Format);
        Assert.Equal(pixels, sink.Pixels);
    }

    [Theory]
    [InlineData(false, 8)]
    [InlineData(true, 16)]
    public void Encode_WritesAnRgbaImageWithNoAncillaryChunks(bool wide, int depth)
    {
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        byte[] file = PngEncoder.Encode(new byte[5 * 3 * format.BytesPerPixel], new SizeI(5, 3), format);

        var png = PngChunkReader.Read(ByteSource.FromMemory(file), readImageData: true);

        Assert.Equal(new PngHeader(5, 3, depth, PngColorType.Rgba, Interlaced: false), png.Header);
        Assert.Equal(new[] { "IHDR", "IDAT", "IEND" }, PngFixture.ChunkTypes(file));
    }

    [Fact]
    public void Encode_IsDeterministic()
    {
        byte[] pixels = SyntheticImage.BgraWithAlpha(64, 48);

        Assert.Equal(
            PngEncoder.Encode(pixels, new SizeI(64, 48), TileFormat.Bgra8),
            PngEncoder.Encode(pixels, new SizeI(64, 48), TileFormat.Bgra8)
        );
    }

    [Fact]
    public void Encode_SplitsLargeImageDataIntoOneMebibyteChunks()
    {
        var size = new SizeI(700, 700);
        byte[] pixels = Noise(size.Width * size.Height * 4);

        byte[] file = PngEncoder.Encode(pixels, size, TileFormat.Bgra8);

        var segments = PngChunkReader.Read(ByteSource.FromMemory(file), readImageData: true).ImageData;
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

        Assert.Equal(pixels, Decode(PngEncoder.Encode(padded, new SizeI(6, 4), TileFormat.Bgra8)).Pixels);
    }

    [Fact]
    public void Encode_AnAlphaOnlyFormat_IsRefused() =>
        Assert.Equal(
            "format",
            Assert.Throws<ArgumentException>(() => PngEncoder.Encode(new byte[4], new SizeI(2, 2), TileFormat.Alpha8)).ParamName
        );

    [Theory]
    [InlineData(0, 4)]
    [InlineData(4, 0)]
    [InlineData(-1, 4)]
    public void Encode_AnEmptySize_IsRefused(int width, int height) =>
        Assert.Equal(
            "size",
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                    PngEncoder.Encode(new byte[64], new SizeI(width, height), TileFormat.Bgra8)
                )
                .ParamName
        );

    [Fact]
    public void Encode_ABufferShorterThanTheImage_IsRefused() =>
        Assert.Equal(
            "pixels",
            Assert.Throws<ArgumentException>(() =>
                    PngEncoder.Encode(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4), TileFormat.Bgra8)
                )
                .ParamName
        );
}
