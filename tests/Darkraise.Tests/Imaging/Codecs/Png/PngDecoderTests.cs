using System.IO.Compression;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class PngDecoderTests
{
    private const int W = 23;
    private const int H = 19;

    private static readonly PngCodec Codec = new();

    private static ImageInfo Decode(byte[] file, IPixelSink sink, CancellationToken ct, DecodeRequest? request = null) =>
        Codec.Decode(ByteSource.FromMemory(file), request ?? new DecodeRequest(), sink, ct);

    private static MemoryPixelSink Decode(byte[] file)
    {
        var sink = new MemoryPixelSink();
        Decode(file, TestPng.ToBgra(sink), CancellationToken.None);
        return sink;
    }

    private static ushort[] Pixel16At(MemoryPixelSink sink, int x, int y) =>
        MemoryMarshal.Cast<byte, ushort>(sink.Pixels.AsSpan(((y * sink.Header!.Size.Width) + x) * 8, 8)).ToArray();

    private static void AssertMalformed(byte[] file) =>
        Assert.Throws<MalformedFileException>(() => Decode(file, TestPng.ToBgra(new MemoryPixelSink()), CancellationToken.None));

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
                        a = 0;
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

        Assert.Equal(new SizeI(W, H), sink.Header!.Size);
        Assert.Equal(depth == 16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8, sink.Header.Format);
        Assert.Equal(1, sink.Header.Orientation);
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
            i => expected[(i * sink.Header!.Format.BytesPerPixel(0)) + sink.Header.Format.BytesPerPixel(0) - 1] == 0
        );
    }

    // Ruling: every 16-bit PNG opens deep, plain 16-bit grey included (WIC alone reduced that one to 8 bits).
    [Fact]
    public void Decode_SixteenBitGrey_KeepsSixteenBits()
    {
        var sink = Decode(PngFixture.Encode(2, 1, 16, 0, false, [0x1234, 0xFFFE]));

        Assert.Equal(PixelFormat.Bgra16, sink.Header!.Format);
        Assert.Equal(new ushort[] { 0x1234, 0x1234, 0x1234, 0xFFFF }, Pixel16At(sink, 0, 0));
        Assert.Equal(new ushort[] { 0xFFFE, 0xFFFE, 0xFFFE, 0xFFFF }, Pixel16At(sink, 1, 0));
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
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        MemoryPixelSink sink;
        try
        {
            sink = Decode(file);
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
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

        Assert.Equal(PixelFormat.Bgra8, sink8.Header!.Format);
        Assert.Equal(pixels8, sink8.Pixels);
        Assert.Equal(PixelFormat.Bgra16, sink16.Header!.Format);
        Assert.Equal(pixels16, sink16.Pixels);
    }

    [Fact]
    public void Decode_ReturnsTheProfileAndTheMetadataBlocks()
    {
        byte[] profile = [.. Enumerable.Range(0, 300).Select(i => (byte)i)];
        byte[] exif = [0x4D, 0x4D, 0, 42, 0, 0, 0, 8];
        byte[] xmp = [.. "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"/>"u8];
        byte[][] extra = [PngFixture.Iccp(profile), PngFixture.Chunk("eXIf", exif), PngFixture.ItxtXmp(xmp)];
        var sink = new MemoryPixelSink();

        var result = Decode(
            PngFixture.Encode(3, 2, 8, 6, false, PngFixture.Samples(3, 2, 8, 6), extra: extra),
            TestPng.ToBgra(sink),
            CancellationToken.None
        );

        Assert.Equal(profile, result.IccProfile);
        Assert.Equal(exif, result.Exif);
        Assert.Equal(xmp, result.Xmp);
        Assert.Equal(1, sink.Header!.Orientation);
    }

    [Fact]
    public void Decode_WithoutMetadata_ReturnsNone()
    {
        var result = Decode(
            PngFixture.Encode(3, 2, 8, 6, false, PngFixture.Samples(3, 2, 8, 6)),
            TestPng.ToBgra(new MemoryPixelSink()),
            CancellationToken.None
        );

        Assert.Null(result.IccProfile);
        Assert.Null(result.Exif);
        Assert.Null(result.Xmp);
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

    // The declared size reaches the sink before a single row is read, and the engine's sink refuses it; the codec's
    // own limits are lifted so that the sink, not the codec, is what refuses. One row 40,000 wide is over the
    // document's axis limit, and incompressible image data keeps it past the codec's too-small-data check.
    [Fact]
    public void Decode_ADeclaredSizeOverTheLimits_IsRefusedByTheSinkBeforeAnyRowIsRead()
    {
        var noise = new byte[4096];
        new Random(3).NextBytes(noise);
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(40_000, 1, 8, 6),
            PngFixture.Chunk("IDAT", PngFixture.Zlib(noise)),
            PngFixture.Iend()
        );
        using var sink = new TileRasterSink(TileStore.CreateForTests(64L * 1024 * 1024));

        var lifted = new DecodeRequest
        {
            Limits = DecodeLimits.Default with
            {
                MaxWidth = int.MaxValue,
                MaxHeight = int.MaxValue,
                MaxPixels = long.MaxValue,
                MaxDecompressedBytes = long.MaxValue,
            },
        };

        var ex = Assert.Throws<MalformedFileException>(() => Decode(file, sink.AsCodecSink(), CancellationToken.None, lifted));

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
        var sink = new DiscardingPixelSink();

        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<MalformedFileException>(() => Decode(file, sink, CancellationToken.None));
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
        var sink = new DiscardingPixelSink();

        Decode(file, sink, CancellationToken.None);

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
            Decode(file, TestPng.ToBgra(new MemoryPixelSink()), new CancellationToken(canceled: true))
        );
    }

    [Fact]
    public void Decode_ThroughTheEnginesSink_FillsATileSurface()
    {
        var size = new SizeI(300, 270);
        byte[] pixels = SyntheticImage.BgraWithAlpha(size.Width, size.Height);
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        using var sink = new TileRasterSink(store);

        Decode(PngBuilder.FromBgra8(pixels, size), sink.AsCodecSink(), CancellationToken.None);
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

    private sealed class DiscardingPixelSink : IPixelSink
    {
        public int RowsWritten { get; private set; }

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) => RowsWritten += rowCount;
    }

    // 256 rows of this width are exactly the 2 GiB no buffer holds. The first band is all the test needs, so the sink
    // stops the decode there and the rest of the image data is filler that is never inflated.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rows_too_wide_for_a_full_band_arrive_in_smaller_ones(bool interlaced)
    {
        const int Width = 1 << 20;
        int height = interlaced ? 2 : 256;
        long rowBytes = (Width * 8L) + 1;
        byte[] compressed;
        using (var packed = new MemoryStream())
        {
            using (var zlib = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Fastest, true))
            {
                byte[] row = new byte[rowBytes];
                for (int i = 0; i < 20; i++)
                    zlib.Write(row);
            }
            packed.Write(new byte[rowBytes * height / 1000]);
            compressed = packed.ToArray();
        }
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(Width, height, 16, 6, interlaced),
            PngFixture.Chunk("IDAT", compressed),
            PngFixture.Iend()
        );
        var limits = new DecodeLimits { MaxWidth = Width, MaxDecompressedBytes = 1L << 33 };
        var sink = new StoppingSink();

        Assert.Throws<OperationCanceledException>(() =>
            Decode(file, sink, CancellationToken.None, new DecodeRequest { Limits = limits })
        );

        Assert.InRange(sink.Rows, 1, interlaced ? 2 : 255);
    }

    private sealed class StoppingSink : IPixelSink
    {
        public int Rows { get; private set; }

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Rows = rowCount;
            throw new OperationCanceledException();
        }
    }
}
