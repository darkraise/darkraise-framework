using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Formats.Png.PngDecoderTests;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class PngCodecDecodeTests
{
    private const int W = 23;
    private const int H = 19;

    private static readonly PngCodec Codec = new();

    public static TheoryData<int, int, bool, string> Cases()
    {
        var data = new TheoryData<int, int, bool, string>();
        foreach (var (colorType, depth, interlaced) in PngFixture.EveryTypeDepthAndInterlace())
            data.Add(colorType, depth, interlaced, "none");
        foreach (var (colorType, depth, interlaced, kind) in PngFixture.TransparencyVariants())
            data.Add(colorType, depth, interlaced, kind);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Decode_EmitsTheNativeFormat(int colorType, int depth, bool interlaced, string kind)
    {
        var sink = new MemoryPixelSink();

        ImageInfo info = Codec.Decode(Source(colorType, depth, interlaced, kind), new DecodeRequest(), sink, CancellationToken.None);

        PixelFormat expected = ExpectedFormat(colorType, depth, kind != "none");
        Assert.Equal(expected, sink.Header!.Format);
        Assert.Equal(expected, info.PixelFormat);
        Assert.Equal(depth, info.BitsPerSample);
        Assert.Equal(1, info.Orientation);
        Assert.Equal(1, sink.Header.Orientation);
        Assert.Equal(H, sink.RowsWritten);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Decode_ConvertedToBgra_EqualsTheCurrentDecoder(int colorType, int depth, bool interlaced, string kind)
    {
        var (file, samples, palette, transparency) = Fixture(colorType, depth, interlaced, kind);
        var converted = new MemoryPixelSink();

        Codec.Decode(
            ByteSource.FromMemory(file),
            new DecodeRequest(),
            new ConvertingSink(converted, f => f.SampleType == SampleType.UInt16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8),
            CancellationToken.None
        );

        Assert.Equal(Expected(W, H, depth, colorType, samples, palette, transparency), converted.Pixels);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Decode_NativeThenConverted_EqualsTheCurrentDecoder(int colorType, int depth, bool interlaced, string kind)
    {
        var (file, samples, palette, transparency) = Fixture(colorType, depth, interlaced, kind);
        var native = new MemoryPixelSink();

        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), native, CancellationToken.None);

        PixelFormat from = native.Header!.Format;
        PixelFormat to = from.SampleType == SampleType.UInt16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8;
        int width = native.Header.Extent.Width;
        var converted = new byte[to.MinStride(0, width) * H];
        PixelConverter.ConvertRows(from, native.Pixels, from.MinStride(0, width), to, converted, to.MinStride(0, width), width, H);
        Assert.Equal(Expected(W, H, depth, colorType, samples, palette, transparency), converted);
    }

    [Fact]
    public void Identify_A256MegapixelPng_AllocatesUnderOneMebibyte()
    {
        const int Size = 16_000;
        byte[] icc = [.. Enumerable.Range(0, 20_000).Select(i => (byte)(i * 7))];
        byte[] exif = [.. "MM\0*"u8, .. Enumerable.Range(0, 4_000).Select(i => (byte)i)];
        byte[] xmp = [.. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">"u8, .. Enumerable.Repeat((byte)' ', 10_000), .. "</x:xmpmeta>"u8];
        byte[] scanlines = new byte[Size * (1 + ((Size + 7) / 8))];
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(Size, Size, 1, 0),
            PngFixture.Iccp(icc),
            PngFixture.Chunk("eXIf", exif),
            PngFixture.ItxtXmp(xmp),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(scanlines)),
            PngFixture.Iend()
        );
        using IByteSource source = ByteSource.FromMemory(file);
        Codec.Identify(source, DecodeLimits.Default, CancellationToken.None);

        long before = GC.GetAllocatedBytesForCurrentThread();
        ImageInfo info = Codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 1_048_576, $"Identify allocated {allocated} bytes.");
        Assert.Equal(Size, info.Width);
        Assert.Equal(Size, info.Height);
        Assert.Equal(PixelFormat.Gray8, info.PixelFormat);
        Assert.Equal(1, info.BitsPerSample);
        Assert.Equal(1, info.FrameCount);
        Assert.Equal(1, info.Orientation);
        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(exif, info.Exif);
        Assert.Equal(xmp, info.Xmp);
    }

    [Theory]
    [InlineData(65_536, 1)]
    [InlineData(1, 65_536)]
    [InlineData(20_000, 20_000)]
    public void DeclaredSizeOverTheLimits_FailsBeforeAllocating(int width, int height)
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(width, height, 8, 0),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(new byte[64])),
            PngFixture.Iend()
        );
        int largest = 0;
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        try
        {
            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None)
            );
            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink(), CancellationToken.None)
            );
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.True(largest <= 64 * 1024, $"A buffer of {largest} bytes was acquired.");
    }

    [Fact]
    public void Sniff_IsContentOnly()
    {
        Assert.True(Codec.Sniff(PngFixture.Signature));
        Assert.False(Codec.Sniff(PngFixture.Signature.AsSpan(0, 7)));
        Assert.False(Codec.Sniff([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46]));
    }

    private static PixelFormat ExpectedFormat(int colorType, int depth, bool transparency) =>
        (colorType, depth == 16, transparency) switch
        {
            (0, false, false) => PixelFormat.Gray8,
            (0, true, false) => PixelFormat.Gray16,
            (0, false, true) => PixelFormat.GrayAlpha8,
            (0, true, true) => PixelFormat.GrayAlpha16,
            (2, false, false) => PixelFormat.Rgb8,
            (2, true, false) => PixelFormat.Rgb16,
            (2, false, true) => PixelFormat.Rgba8,
            (2, true, true) => PixelFormat.Rgba16,
            (3, _, false) => PixelFormat.Rgb8,
            (3, _, true) => PixelFormat.Rgba8,
            (4, false, _) => PixelFormat.GrayAlpha8,
            (4, true, _) => PixelFormat.GrayAlpha16,
            (_, false, _) => PixelFormat.Rgba8,
            _ => PixelFormat.Rgba16,
        };

    private static IByteSource Source(int colorType, int depth, bool interlaced, string kind) =>
        ByteSource.FromMemory(Fixture(colorType, depth, interlaced, kind).File);

    private static (byte[] File, int[] Samples, byte[]? Palette, byte[]? Transparency) Fixture(
        int colorType,
        int depth,
        bool interlaced,
        string kind
    )
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);
        byte[]? transparency = kind == "none" ? null : PngFixture.Transparency(colorType, kind, samples, palette);
        byte[] file = PngFixture.Encode(W, H, depth, colorType, interlaced, samples, palette: palette, transparency: transparency);
        return (file, samples, palette, transparency);
    }
}
