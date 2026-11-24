using System.IO.Compression;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Png;

public sealed class PngDecoderTests
{
    private const int W = 23;
    private const int H = 19;

    private static MemoryRasterSink Decode(byte[] file)
    {
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(file, sink, CancellationToken.None);
        return sink;
    }

    private static void AssertMalformed(byte[] file) =>
        Assert.Throws<MalformedFileException>(() => PngDecoder.Decode(file, new MemoryRasterSink(), CancellationToken.None));

    // What the samples mean as straight BGRA, worked out from the PNG specification rather than through
    // the engine's row converter.
    internal static byte[] Expected(
        int width,
        int height,
        int depth,
        int colorType,
        int[] samples,
        byte[]? palette,
        byte[]? transparency
    )
    {
        bool wide = depth == 16;
        int max = (1 << depth) - 1;
        int channels = PngFixture.Channels(colorType);
        var pixels = new byte[width * height * (wide ? 8 : 4)];
        for (int i = 0; i < width * height; i++)
        {
            int r,
                g,
                b,
                a = max;
            int s = i * channels;
            switch (colorType)
            {
                case 0:
                    r = g = b = samples[s];
                    if (transparency is not null && samples[s] == ((transparency[0] << 8) | transparency[1]))
                    {
                        a = 0;
                        if (!wide)
                            r = g = b = 0;
                    }
                    break;
                case 2:
                    (r, g, b) = (samples[s], samples[s + 1], samples[s + 2]);
                    if (
                        transparency is not null
                        && r == ((transparency[0] << 8) | transparency[1])
                        && g == ((transparency[2] << 8) | transparency[3])
                        && b == ((transparency[4] << 8) | transparency[5])
                    )
                        a = 0;
                    break;
                case 3:
                    int index = samples[s];
                    bool known = (index * 3) + 2 < palette!.Length;
                    (r, g, b) = known ? (palette[index * 3], palette[(index * 3) + 1], palette[(index * 3) + 2]) : (0, 0, 0);
                    a = known && transparency is not null && index < transparency.Length ? transparency[index] : 255;
                    max = 255;
                    break;
                case 4:
                    r = g = b = samples[s];
                    a = samples[s + 1];
                    break;
                default:
                    (r, g, b, a) = (samples[s], samples[s + 1], samples[s + 2], samples[s + 3]);
                    break;
            }

            int[] bgra = [b, g, r, a];
            for (int c = 0; c < 4; c++)
            {
                if (wide)
                {
                    pixels[(i * 8) + (c * 2)] = (byte)bgra[c];
                    pixels[(i * 8) + (c * 2) + 1] = (byte)(bgra[c] >> 8);
                }
                else
                {
                    pixels[(i * 4) + c] = (byte)(bgra[c] * 255 / max);
                }
            }
        }
        return pixels;
    }

    [Theory]
    [MemberData(nameof(PngFixture.EveryTypeDepthAndInterlace), MemberType = typeof(PngFixture))]
    public void Decode_EveryColourTypeAndDepth_GivesTheSpecifiedPixels(int colorType, int depth, bool interlaced)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);

        var sink = Decode(PngFixture.Encode(W, H, depth, colorType, interlaced, samples, palette: palette));

        Assert.Equal(new SizeI(W, H), sink.Size);
        Assert.Equal(depth == 16 ? TileFormat.Bgra16 : TileFormat.Bgra8, sink.Format);
        Assert.Equal(1, sink.ExifOrientation);
        Assert.Equal(H, sink.RowsWritten);
        Assert.Equal(Expected(W, H, depth, colorType, samples, palette, null), sink.Pixels);
    }

    [Theory]
    [MemberData(nameof(PngFixture.TransparencyVariants), MemberType = typeof(PngFixture))]
    public void Decode_WithTransparency_GivesTheSpecifiedAlpha(int colorType, int depth, bool interlaced, string kind)
    {
        int[] samples = PngFixture.Samples(W, H, depth, colorType);
        byte[]? palette = PngFixture.PaletteFor(colorType, depth);
        byte[] transparency = PngFixture.Transparency(colorType, kind, samples, palette);

        var sink = Decode(
            PngFixture.Encode(W, H, depth, colorType, interlaced, samples, palette: palette, transparency: transparency)
        );

        byte[] expected = Expected(W, H, depth, colorType, samples, palette, transparency);
        Assert.Equal(expected, sink.Pixels);
        Assert.Contains(
            Enumerable.Range(0, W * H),
            i => expected[(i * sink.Format.BytesPerPixel) + sink.Format.BytesPerPixel - 1] == 0
        );
    }

    // Ruling: every 16-bit PNG opens deep, plain 16-bit grey included (WIC alone reduced that one to 8 bits).
    [Fact]
    public void Decode_SixteenBitGrey_KeepsSixteenBits()
    {
        var sink = Decode(PngFixture.Encode(2, 1, 16, 0, false, [0x1234, 0xFFFE]));

        Assert.Equal(TileFormat.Bgra16, sink.Format);
        Assert.Equal(new ushort[] { 0x1234, 0x1234, 0x1234, 0xFFFF }, sink.Pixel16At(0, 0));
        Assert.Equal(new ushort[] { 0xFFFE, 0xFFFE, 0xFFFE, 0xFFFF }, sink.Pixel16At(1, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Decode_EachFilterType_GivesTheSamePixels(int filter)
    {
        int[] samples = PngFixture.Samples(W, H, 8, 6);

        var sink = Decode(PngFixture.Encode(W, H, 8, 6, false, samples, filter));

        Assert.Equal(Expected(W, H, 8, 6, samples, null, null), sink.Pixels);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_ImageDataSplitAcrossChunks_ReadsAsOneStream(bool interlaced)
    {
        int[] samples = PngFixture.Samples(W, H, 16, 6);
        byte[] file = PngFixture.Encode(W, H, 16, 6, interlaced, samples, idatChunks: 7);

        Assert.Equal(7, PngFixture.ChunkTypes(file).Count(type => type == "IDAT"));
        Assert.Equal(Expected(W, H, 16, 6, samples, null, null), Decode(file).Pixels);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 9)]
    [InlineData(9, 1)]
    [InlineData(2, 3)]
    [InlineData(4, 4)]
    [InlineData(8, 8)]
    [InlineData(9, 9)]
    public void Decode_SmallInterlacedImages_SkipTheEmptyPasses(int width, int height)
    {
        int[] samples = PngFixture.Samples(width, height, 8, 2);

        var sink = Decode(PngFixture.Encode(width, height, 8, 2, true, samples));

        Assert.Equal(Expected(width, height, 8, 2, samples, null, null), sink.Pixels);
    }

    // 600 rows is three 256-row bands, the last one partial.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_ATallImage_CrossesBands(bool interlaced)
    {
        int[] samples = PngFixture.Samples(5, 600, 8, 6);

        var sink = Decode(PngFixture.Encode(5, 600, 8, 6, interlaced, samples));

        Assert.Equal(600, sink.RowsWritten);
        Assert.Equal(Expected(5, 600, 8, 6, samples, null, null), sink.Pixels);
    }

    // Tall enough that a pooled 256-row band, which the pool may round up to twice its size, stays well
    // under the bound, so the even-row buffer (601 of 1,201 rows) is the largest buffer the decoder holds.
    [Fact]
    public void Decode_ATallInterlacedImage_ArrivesInBands_AndNoDecoderBufferHoldsMoreThanSixtyPercentOfIt()
    {
        const int TallW = 40;
        const int TallH = 1201;
        int[] samples = PngFixture.Samples(TallW, TallH, 16, 6);
        byte[] file = PngFixture.Encode(TallW, TallH, 16, 6, interlaced: true, samples);
        long imageBytes = (long)TallW * TallH * TileFormat.Bgra16.BytesPerPixel;
        int largest = 0;
        PngDecoder.BufferAcquiredForTests = length => largest = Math.Max(largest, length);
        MemoryRasterSink sink;
        try
        {
            sink = Decode(file);
        }
        finally
        {
            PngDecoder.BufferAcquiredForTests = null;
        }

        Assert.Equal(TallH, sink.RowsWritten);
        Assert.Equal(Expected(TallW, TallH, 16, 6, samples, null, null), sink.Pixels);
        Assert.True(largest > 0, "the decoder reported no buffer");
        Assert.True(largest < imageBytes * 0.6, $"the largest buffer is {largest} bytes of a {imageBytes}-byte image");
        Assert.True(sink.LargestWrite <= TileFormat.TileSize, $"one write carried {sink.LargestWrite} rows");
    }

    [Fact]
    public void Decode_TheTestBuildersPngs_RoundTrips()
    {
        var size = new SizeI(300, 270);
        byte[] pixels8 = SyntheticImage.BgraWithAlpha(size.Width, size.Height);
        byte[] pixels16 = SyntheticImage.Bgra16(size.Width, size.Height, seed: 11);

        var sink8 = Decode(PngBuilder.FromBgra8(pixels8, size));
        var sink16 = Decode(PngBuilder.FromBgra16(pixels16, size));

        Assert.Equal(TileFormat.Bgra8, sink8.Format);
        Assert.Equal(pixels8, sink8.Pixels);
        Assert.Equal(TileFormat.Bgra16, sink16.Format);
        Assert.Equal(pixels16, sink16.Pixels);
    }

    [Fact]
    public void Decode_ReturnsTheProfileAndTheMetadataBlocks()
    {
        byte[] profile = [.. Enumerable.Range(0, 300).Select(i => (byte)i)];
        byte[] exif = [0x4D, 0x4D, 0, 42, 0, 0, 0, 8];
        byte[] xmp = [.. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8];
        byte[][] extra = [PngFixture.Iccp(profile), PngFixture.Chunk("eXIf", exif), PngFixture.ItxtXmp(xmp)];
        var sink = new MemoryRasterSink();

        var result = PngDecoder.Decode(
            PngFixture.Encode(3, 2, 8, 6, false, PngFixture.Samples(3, 2, 8, 6), extra: extra),
            sink,
            CancellationToken.None
        );

        Assert.Equal(profile, result.IccProfile);
        Assert.Equal(exif, result.Blocks.Exif);
        Assert.Equal(xmp, result.Blocks.Xmp);
        Assert.Equal(1, sink.ExifOrientation);
    }

    [Fact]
    public void Decode_WithoutMetadata_ReturnsNone()
    {
        var result = PngDecoder.Decode(
            PngFixture.Encode(3, 2, 8, 6, false, PngFixture.Samples(3, 2, 8, 6)),
            new MemoryRasterSink(),
            CancellationToken.None
        );

        Assert.Null(result.IccProfile);
        Assert.True(result.Blocks.IsEmpty);
    }

    [Fact]
    public void Decode_AnAnimatedPng_GivesItsDefaultImage()
    {
        int[] samples = PngFixture.Samples(4, 3, 8, 6);
        byte[][] animation = [PngFixture.Chunk("acTL", new byte[8]), PngFixture.Chunk("fcTL", new byte[26])];
        byte[] still = PngFixture.Encode(4, 3, 8, 6, false, samples, extra: animation);
        byte[] file = [.. still[..^12], .. PngFixture.Chunk("fdAT", [0, 0, 0, 1, 9, 9, 9, 9]), .. PngFixture.Iend()];

        Assert.Equal(Expected(4, 3, 8, 6, samples, null, null), Decode(file).Pixels);
    }

    [Fact]
    public void Decode_TruncatedImageData_IsMalformed()
    {
        byte[] scanlines = PngFixture.Scanlines(W, H, 8, 6, false, PngFixture.Samples(W, H, 8, 6));
        byte[] compressed = PngFixture.Zlib(scanlines);

        AssertMalformed(
            PngFixture.File(
                PngFixture.Ihdr(W, H, 8, 6),
                PngFixture.Chunk("IDAT", compressed[..(compressed.Length / 2)]),
                PngFixture.Iend()
            )
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_FewerRowsThanDeclared_IsMalformed(bool interlaced)
    {
        byte[] scanlines = PngFixture.Scanlines(W, H - 1, 8, 6, interlaced, PngFixture.Samples(W, H - 1, 8, 6));

        AssertMalformed(
            PngFixture.File(
                PngFixture.Ihdr(W, H, 8, 6, interlaced),
                PngFixture.Chunk("IDAT", PngFixture.Zlib(scanlines)),
                PngFixture.Iend()
            )
        );
    }

    [Fact]
    public void Decode_ImageDataThatIsNotZlib_IsMalformed() =>
        AssertMalformed(
            PngFixture.File(
                PngFixture.Ihdr(W, H, 8, 6),
                PngFixture.Chunk("IDAT", [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]),
                PngFixture.Iend()
            )
        );

    [Fact]
    public void Decode_AnUnknownFilterType_IsMalformed()
    {
        byte[] scanlines = PngFixture.Scanlines(3, 2, 8, 6, false, PngFixture.Samples(3, 2, 8, 6), filter: 0);
        scanlines[13] = 9; // the second row's filter byte

        AssertMalformed(
            PngFixture.File(PngFixture.Ihdr(3, 2, 8, 6), PngFixture.Chunk("IDAT", PngFixture.Zlib(scanlines)), PngFixture.Iend())
        );
    }

    // The declared size reaches the sink before a single row is read, and the engine's sink refuses it.
    [Fact]
    public void Decode_ADeclaredSizeOverTheLimits_IsRefusedByTheSinkBeforeAnyRowIsRead()
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(100_000, 100_000, 8, 6),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(new byte[16])),
            PngFixture.Iend()
        );
        using var sink = new TileRasterSink(TileStore.CreateForTests(64L * 1024 * 1024));

        var ex = Assert.Throws<MalformedFileException>(() => PngDecoder.Decode(file, sink, CancellationToken.None));

        Assert.Contains("exceed limits", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_AnInterlacedHeaderFarBeyondItsImageData_IsRefusedBeforeAllocatingTheImage()
    {
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(8000, 8000, 8, 6, interlaced: true),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(new byte[16])),
            PngFixture.Iend()
        );
        var sink = new DiscardingRasterSink();

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<MalformedFileException>(() => PngDecoder.Decode(file, sink, CancellationToken.None));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 8 * 1024 * 1024, $"Decoding allocated {allocated} bytes.");
    }

    [Fact]
    public void Decode_AnInterlacedImageThatCompressesAlmostAsFarAsDeflateAllows_StillDecodes()
    {
        const int Size = 4096;
        byte[] raw = PngFixture.Scanlines(Size, Size, 1, 0, interlaced: true, new int[Size * Size]);
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(raw);
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(Size, Size, 1, 0, interlaced: true),
            PngFixture.Chunk("IDAT", packed.ToArray()),
            PngFixture.Iend()
        );
        var sink = new DiscardingRasterSink();

        PngDecoder.Decode(file, sink, CancellationToken.None);

        Assert.True(packed.Length * 100 < raw.Length, $"{raw.Length} bytes compressed to {packed.Length}.");
        Assert.Equal(Size, sink.RowsWritten);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Decode_WhenCancelled_Throws(bool interlaced)
    {
        byte[] file = PngFixture.Encode(W, H, 8, 6, interlaced, PngFixture.Samples(W, H, 8, 6));

        Assert.Throws<OperationCanceledException>(() =>
            PngDecoder.Decode(file, new MemoryRasterSink(), new CancellationToken(canceled: true))
        );
    }

    [Fact]
    public void Decode_ThroughTheEnginesSink_FillsATileSurface()
    {
        var size = new SizeI(300, 270);
        byte[] pixels = SyntheticImage.BgraWithAlpha(size.Width, size.Height);
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        using var sink = new TileRasterSink(store);

        PngDecoder.Decode(PngBuilder.FromBgra8(pixels, size), sink, CancellationToken.None);
        DecodedImage image = sink.Complete(out var delta);
        try
        {
            Assert.Equal(size, image.Surface.Size);
            using var lease = image.Surface.ReadTile(new TileIndex(1, 1));
            int source = ((256 * size.Width) + 256) * 4;
            Assert.True(lease.Pixels[..4].SequenceEqual(pixels.AsSpan(source, 4)));
        }
        finally
        {
            delta.ReleaseAfters();
            delta.Dispose();
        }
    }

    private sealed class DiscardingRasterSink : IRasterSink
    {
        public int RowsWritten { get; private set; }

        public void Begin(SizeI size, TileFormat format, int exifOrientation = 1) { }

        public void WriteRows(int y, int rowCount, ReadOnlySpan<byte> pixels, int stride) => RowsWritten += rowCount;
    }
}
