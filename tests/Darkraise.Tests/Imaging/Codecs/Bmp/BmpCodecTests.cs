using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs.Bmp;

// Expected pixels are worked out by hand from the BMP layout and the channel rules the reader pins (a narrow
// channel widens by bit replication, alpha counts for BI_BITFIELDS with an alpha mask in a 56, 108 or 124-byte
// header, an index past the palette is opaque black, a pixel no run-length command paints is transparent). The
// Windows suite compares the same files with WIC. A test name that tools/conformance/bmp_outcome_changes.json
// records changes only together with that list, the probe's table and tools/tests/test_bmp_outcome_changes.py.
public sealed class BmpCodecTests
{
    private const int W = 5;
    private const int H = 3;
    private const int BiRgb = 0;
    private const int BiRle8 = 1;
    private const int BiRle4 = 2;
    private const int BiBitfields = 3;

    private static readonly uint[] Bgra8888 = [0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000];

    private static readonly BmpCodec Codec = new();

    private static MemoryPixelSink Decode(byte[] file, CancellationToken ct = default)
    {
        var sink = new MemoryPixelSink();
        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, ct);
        return sink;
    }

    private static void AssertMalformed(byte[] file) => Assert.Throws<MalformedFileException>(() => Decode(file));

    private static byte[] Patched(byte[] file, int offset, int value)
    {
        byte[] copy = [.. file];
        BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(offset), value);
        return copy;
    }

    // Every pixel from a function of its position; (x, y) with y = 0 at the top.
    private static byte[] Pixels(int width, int height, Func<int, int, (byte B, byte G, byte R, byte A)> at)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var (b, g, r, a) = at(x, y);
            int o = ((y * width) + x) * 4;
            (pixels[o], pixels[o + 1], pixels[o + 2], pixels[o + 3]) = (b, g, r, a);
        }
        return pixels;
    }

    private static uint Colour24(int x, int y) => (uint)((x * 0x0A0B0C) + (y * 0x030507) + 0x102030) & 0xFFFFFF;

    private static uint Colour32(int x, int y) => (uint)((x * 0x01030507) + (y * 0x0B0D1113)) | 0x10000000u;

    private static uint Index(int x, int y, int bits) => (uint)(((x * 7) + (y * 13) + 5) % (1 << bits));

    private static (byte, byte, byte, byte) Opaque24(int x, int y)
    {
        uint v = Colour24(x, y);
        return ((byte)v, (byte)(v >> 8), (byte)(v >> 16), 255);
    }

    private static (byte, byte, byte, byte) FromPalette(byte[] palette, int entrySize, uint index) =>
        (index + 1) * entrySize <= palette.Length
            ? (palette[index * entrySize], palette[(index * entrySize) + 1], palette[(index * entrySize) + 2], (byte)255)
            : ((byte)0, (byte)0, (byte)0, (byte)255);

    [Fact]
    public void Decode_ReportsBgra8_AndNoOrientation()
    {
        byte[] file = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));
        var sink = Decode(file);

        Assert.Equal(new SizeI(W, H), sink.Size);
        Assert.Equal(TileFormat.Bgra8, sink.Format);
        Assert.Equal(1, sink.ExifOrientation);
        Assert.Equal(H, sink.RowsWritten);
        ImageInfo info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);
        Assert.Equal(
            (W, H, PixelFormat.Bgra8, 8, 1, 1),
            (info.Width, info.Height, info.PixelFormat, info.BitsPerSample, info.FrameCount, info.Orientation)
        );
    }

    [Theory]
    [InlineData(40, false)]
    [InlineData(40, true)]
    [InlineData(12, false)]
    [InlineData(108, false)]
    [InlineData(124, true)]
    public void Decode_24Bit_ReadsRowsInEitherOrder(int headerSize, bool topDown)
    {
        byte[] file = BmpFixture.Build(headerSize, W, topDown ? -H : H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24, topDown));

        Assert.Equal(Pixels(W, H, Opaque24), Decode(file).Pixels);
    }

    [Fact]
    public void Decode_24Bit_NeedsNoPaddingAfterTheLastRow()
    {
        byte[] file = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));

        Assert.Equal(Pixels(W, H, Opaque24), Decode(file[..^1]).Pixels);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(108)]
    [InlineData(124)]
    public void Decode_32BitRgb_IgnoresTheFourthByte(int headerSize)
    {
        byte[] file = BmpFixture.Build(
            headerSize,
            W,
            H,
            32,
            BiRgb,
            BmpFixture.Rows(W, H, 32, Colour32),
            masks: headerSize == 40 ? null : Bgra8888
        );

        Assert.Equal(
            Pixels(
                W,
                H,
                (x, y) =>
                {
                    uint v = Colour32(x, y);
                    return ((byte)v, (byte)(v >> 8), (byte)(v >> 16), 255);
                }
            ),
            Decode(file).Pixels
        );
    }

    [Theory]
    [InlineData(108, true)]
    [InlineData(124, true)]
    [InlineData(56, true)]
    [InlineData(52, false)]
    [InlineData(40, false)]
    public void Decode_32BitBitfields_HonoursAlphaOnlyWithAV4OrV5Header(int headerSize, bool alphaCounts)
    {
        byte[] file = BmpFixture.Build(headerSize, W, H, 32, BiBitfields, BmpFixture.Rows(W, H, 32, Colour32), masks: Bgra8888);

        Assert.Equal(
            Pixels(
                W,
                H,
                (x, y) =>
                {
                    uint v = Colour32(x, y);
                    return ((byte)v, (byte)(v >> 8), (byte)(v >> 16), alphaCounts ? (byte)(v >> 24) : (byte)255);
                }
            ),
            Decode(file).Pixels
        );
    }

    // The alpha mask of a 108-byte header counts whatever its layout: beside swapped colours, as seven bits
    // (replicated to eight) and as the two bits above 10-10-10 colours (repeated four times).
    [Fact]
    public void Decode_32BitBitfields_WithOtherMasks_ReadsOpaque()
    {
        byte[] rows = BmpFixture.Rows(W, H, 32, Colour32);

        byte[] swapped = BmpFixture.Build(
            108,
            W,
            H,
            32,
            BiBitfields,
            rows,
            masks: [0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000]
        );
        Assert.Equal(
            Pixels(
                W,
                H,
                (x, y) =>
                {
                    uint v = Colour32(x, y);
                    return ((byte)(v >> 16), (byte)(v >> 8), (byte)v, (byte)(v >> 24));
                }
            ),
            Decode(swapped).Pixels
        );

        byte[] narrowAlpha = Decode(
            BmpFixture.Build(108, W, H, 32, BiBitfields, rows, masks: [0x00FF0000, 0x0000FF00, 0x000000FF, 0x7F000000])
        ).Pixels;
        Assert.All(
            Enumerable.Range(0, W * H),
            i =>
            {
                uint seven = (Colour32(i % W, i / W) >> 24) & 0x7F;
                Assert.Equal((byte)((seven << 1) | (seven >> 6)), narrowAlpha[(i * 4) + 3]);
            }
        );

        byte[] tenBit = BmpFixture.Build(
            108,
            W,
            H,
            32,
            BiBitfields,
            rows,
            masks: [0x3FF00000, 0x000FFC00, 0x000003FF, 0xC0000000]
        );
        Assert.Equal(
            Pixels(
                W,
                H,
                (x, y) =>
                {
                    uint v = Colour32(x, y);
                    return (
                        (byte)((v & 0x3FF) >> 2),
                        (byte)(((v >> 10) & 0x3FF) >> 2),
                        (byte)(((v >> 20) & 0x3FF) >> 2),
                        (byte)((v >> 30) * 85)
                    );
                }
            ),
            Decode(tenBit).Pixels
        );
    }

    [Fact]
    public void Decode_16BitRgb_Is555_WidenedByBitReplication()
    {
        // red 16, green 1, blue 31; then white; then black.
        uint[] words = [(16u << 10) | (1u << 5) | 31u, 0x7FFF, 0x0000];
        byte[] file = BmpFixture.Build(40, 3, 1, 16, BiRgb, BmpFixture.Rows(3, 1, 16, (x, _) => words[x]));

        Assert.Equal(new byte[] { 255, 8, 132, 255, 255, 255, 255, 255, 0, 0, 0, 255 }, Decode(file).Pixels);
    }

    [Fact]
    public void Decode_16BitBitfields_Reads565()
    {
        // red 31, green 32, blue 0; then green 63 alone.
        uint[] words = [(31u << 11) | (32u << 5), 63u << 5];
        byte[] file = BmpFixture.Build(
            40,
            2,
            1,
            16,
            BiBitfields,
            BmpFixture.Rows(2, 1, 16, (x, _) => words[x]),
            masks: [0xF800, 0x07E0, 0x001F]
        );

        Assert.Equal(new byte[] { 0, 130, 255, 255, 0, 255, 0, 255 }, Decode(file).Pixels);
    }

    [Fact]
    public void Decode_16BitBitfields_4444_ReadsOpaque()
    {
        byte[] file = BmpFixture.Build(
            108,
            1,
            1,
            16,
            BiBitfields,
            BmpFixture.Rows(1, 1, 16, (_, _) => 0x3A50),
            masks: [0x0F00, 0x00F0, 0x000F, 0xF000]
        );

        Assert.Equal(new byte[] { 0x00, 0x55, 0xAA, 0x33 }, Decode(file).Pixels);
    }

    [Theory]
    [InlineData(1, 40)]
    [InlineData(4, 40)]
    [InlineData(8, 40)]
    [InlineData(1, 12)]
    [InlineData(4, 12)]
    [InlineData(8, 12)]
    [InlineData(8, 124)]
    public void Decode_Indexed_LooksUpThePalette(int bits, int headerSize)
    {
        int entrySize = headerSize == 12 ? 3 : 4;
        byte[] palette = BmpFixture.Palette(1 << bits, entrySize);
        byte[] file = BmpFixture.Build(
            headerSize,
            W,
            H,
            bits,
            BiRgb,
            BmpFixture.Rows(W, H, bits, (x, y) => Index(x, y, bits)),
            palette
        );

        Assert.Equal(Pixels(W, H, (x, y) => FromPalette(palette, entrySize, Index(x, y, bits))), Decode(file).Pixels);
    }

    [Fact]
    public void Decode_AnIndexPastADeclaredShortPalette_IsOpaqueBlack()
    {
        byte[] palette = BmpFixture.Palette(10, 4);
        byte[] file = BmpFixture.Build(
            40,
            W,
            H,
            8,
            BiRgb,
            BmpFixture.Rows(W, H, 8, (x, y) => Index(x, y, 8)),
            palette,
            colorsUsed: 10
        );

        byte[] pixels = Decode(file).Pixels;

        Assert.Equal(Pixels(W, H, (x, y) => FromPalette(palette, 4, Index(x, y, 8))), pixels);
        Assert.Contains(Enumerable.Range(0, W * H), i => Index(i % W, i / W, 8) >= 10);
    }

    // The header claims the full 256 colours but only four fit before the pixels: the reader keeps the four.
    [Fact]
    public void Decode_APaletteCutShortByThePixelOffset_KeepsWhatFits()
    {
        byte[] palette = BmpFixture.Palette(4, 4);
        byte[] file = BmpFixture.Build(40, W, H, 8, BiRgb, BmpFixture.Rows(W, H, 8, (x, y) => Index(x, y, 8)), palette);

        Assert.Equal(Pixels(W, H, (x, y) => FromPalette(palette, 4, Index(x, y, 8))), Decode(file).Pixels);
    }

    private static byte[] Painted(int width, int height, byte[] palette, params (int X, int YFromBottom, int Index)[] dots)
    {
        var pixels = new byte[width * height * 4];
        foreach (var (x, yFromBottom, index) in dots)
        {
            int o = (((height - 1 - yFromBottom) * width) + x) * 4;
            (pixels[o], pixels[o + 1], pixels[o + 2]) = (palette[index * 4], palette[(index * 4) + 1], palette[(index * 4) + 2]);
            pixels[o + 3] = 255;
        }
        return pixels;
    }

    [Fact]
    public void Decode_Rle8_PaintsRunsAbsoluteRunsAndJumps_AndLeavesTheRestTransparent()
    {
        byte[] palette = BmpFixture.Palette(256, 4);
        // Three of colour 2; four literal pixels; end of line; two of colour 5; jump right 2 and up 1; four of
        // colour 3; end of bitmap.
        byte[] stream = [3, 2, 0, 4, 9, 8, 7, 6, 0, 0, 2, 5, 0, 2, 2, 1, 4, 3, 0, 1];

        byte[] pixels = Decode(BmpFixture.Build(40, 13, 7, 8, BiRle8, stream, palette)).Pixels;

        Assert.Equal(
            Painted(
                13,
                7,
                palette,
                (0, 0, 2),
                (1, 0, 2),
                (2, 0, 2),
                (3, 0, 9),
                (4, 0, 8),
                (5, 0, 7),
                (6, 0, 6),
                (0, 1, 5),
                (1, 1, 5),
                (4, 2, 3),
                (5, 2, 3),
                (6, 2, 3),
                (7, 2, 3)
            ),
            pixels
        );
    }

    [Fact]
    public void Decode_Rle4_AlternatesNibbles()
    {
        byte[] palette = BmpFixture.Palette(16, 4);
        // Five alternating 1, 2; three literal pixels 4, 5, 6; end of line; jump right 3; six alternating
        // 9, 10; end of bitmap.
        byte[] stream = [5, 0x12, 0, 3, 0x45, 0x60, 0, 0, 0, 2, 3, 0, 6, 0x9A, 0, 1];

        byte[] pixels = Decode(BmpFixture.Build(40, 13, 7, 4, BiRle4, stream, palette)).Pixels;

        Assert.Equal(
            Painted(
                13,
                7,
                palette,
                (0, 0, 1),
                (1, 0, 2),
                (2, 0, 1),
                (3, 0, 2),
                (4, 0, 1),
                (5, 0, 4),
                (6, 0, 5),
                (7, 0, 6),
                (3, 1, 9),
                (4, 1, 10),
                (5, 1, 9),
                (6, 1, 10),
                (7, 1, 9),
                (8, 1, 10)
            ),
            pixels
        );
    }

    [Fact]
    public void Decode_Rle8_DropsWritesPastTheRow_AndStopsWhereAStreamEnds()
    {
        byte[] palette = BmpFixture.Palette(256, 4);

        byte[] overrun = Decode(BmpFixture.Build(40, 4, 2, 8, BiRle8, [9, 1, 0, 1], palette)).Pixels;
        Assert.Equal(Painted(4, 2, palette, (0, 0, 1), (1, 0, 1), (2, 0, 1), (3, 0, 1)), overrun);

        // An absolute run of four with one byte left: its one whole pixel is kept.
        var sink = new MemoryPixelSink();
        ImageInfo info = Codec.Decode(
            ByteSource.FromMemory(BmpFixture.Build(40, 4, 2, 8, BiRle8, [2, 7, 0, 4, 9], palette)),
            new DecodeRequest(),
            sink,
            default
        );
        Assert.Equal(Painted(4, 2, palette, (0, 0, 7), (1, 0, 7), (2, 0, 9)), sink.Pixels);
        Assert.Equal("bmp.truncated", Assert.Single(info.Warnings).Code);
    }

    [Fact]
    public void Decode_ATallRle8_WritesBandByBand()
    {
        byte[] palette = BmpFixture.Palette(256, 4);
        // Rows count from the bottom; the bands hold rows 0-87, 88-343 and 344-599. Two of colour 4; end of
        // line; up 255 and 87; one of colour 6; end of line; right 1; one of colour 7; up 168; one of colour 8;
        // end of line; up 86; three of colour 9; end of bitmap.
        byte[] lower = [2, 4, 0, 0, 0, 2, 0, 255, 0, 2, 0, 87, 1, 6, 0, 0, 0, 2, 1, 0, 1, 7];
        byte[] upper = [0, 2, 0, 168, 1, 8, 0, 0, 0, 2, 0, 86, 3, 9, 0, 1];

        var sink = Decode(BmpFixture.Build(40, 3, 600, 8, BiRle8, [.. lower, .. upper], palette));

        Assert.Equal(
            Painted(
                3,
                600,
                palette,
                (0, 0, 4),
                (1, 0, 4),
                (0, 343, 6),
                (1, 344, 7),
                (2, 512, 8),
                (0, 599, 9),
                (1, 599, 9),
                (2, 599, 9)
            ),
            sink.Pixels
        );
        Assert.True(sink.LargestWrite <= TileFormat.TileSize, $"one write carried {sink.LargestWrite} rows");
    }

    [Fact]
    public void Decode_ATallImage_CrossesBands()
    {
        byte[] file = BmpFixture.Build(40, 3, 600, 24, BiRgb, BmpFixture.Rows(3, 600, 24, Colour24));

        var sink = Decode(file);

        Assert.Equal(600, sink.RowsWritten);
        Assert.Equal(Pixels(3, 600, Opaque24), sink.Pixels);
    }

    [Fact]
    public void Decode_NotABmp_IsMalformed()
    {
        byte[] valid = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));

        AssertMalformed([]);
        AssertMalformed(valid[..25]);
        AssertMalformed([(byte)'X', .. valid[1..]]);
    }

    [Fact]
    public void Decode_AnUnsupportedOrTruncatedHeader_IsMalformed()
    {
        byte[] valid = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));

        AssertMalformed(Patched(valid, 14, 13));
        AssertMalformed(Patched(valid, 14, 64));
        AssertMalformed(Patched(BmpFixture.Build(40, 1, 1, 24, BiRgb, new byte[4]), 14, 124));
    }

    [Fact]
    public void Decode_AnInvalidSize_IsMalformed()
    {
        byte[] valid = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));

        AssertMalformed(Patched(valid, 18, 0));
        AssertMalformed(Patched(valid, 18, -W));
        AssertMalformed(Patched(valid, 22, 0));
        AssertMalformed(Patched(valid, 22, int.MinValue));
    }

    [Theory]
    [InlineData(40, 48, BiRgb)]
    [InlineData(40, 24, BiBitfields)]
    [InlineData(40, 8, BiBitfields)]
    [InlineData(40, 4, BiRle8)]
    [InlineData(40, 8, BiRle4)]
    public void Decode_ABitCountTheCompressionCannotHave_IsMalformed(int headerSize, int bitCount, int compression) =>
        AssertMalformed(BmpFixture.Build(headerSize, W, H, bitCount, compression, new byte[4096], BmpFixture.Palette(16, 4)));

    [Fact]
    public void Decode_TopDownRle_IsMalformed() =>
        AssertMalformed(BmpFixture.Build(40, 4, -2, 8, BiRle8, [2, 7, 0, 1], BmpFixture.Palette(256, 4)));

    [Fact]
    public void Decode_TruncatedPixelsOrMasks_IsMalformed()
    {
        byte[] valid = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));
        byte[] bitfields = BmpFixture.Build(40, 1, 1, 32, BiBitfields, new byte[4], masks: [0x00FF0000, 0x0000FF00, 0x000000FF]);

        AssertMalformed(Patched(valid, 10, valid.Length + 1));
        AssertMalformed(bitfields[..60]);
    }

    [Fact]
    public void Decode_ADeclaredSizeOverTheLimits_IsRefusedByTheSink()
    {
        byte[] file = BmpFixture.Build(40, 100_000, 100_000, 8, BiRle8, [0, 1], BmpFixture.Palette(256, 4));
        using var sink = new TileRasterSink(TileStore.CreateForTests(64L * 1024 * 1024));

        // Limits lifted as the editor lifts them, so the tile sink's own check is the one that refuses.
        var request = new DecodeRequest
        {
            Limits = DecodeLimits.Default with
            {
                MaxWidth = int.MaxValue,
                MaxHeight = int.MaxValue,
                MaxPixels = long.MaxValue,
                MaxDecompressedBytes = long.MaxValue,
            },
        };
        var ex = Assert.Throws<MalformedFileException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), request, sink.AsCodecSink(), CancellationToken.None)
        );

        Assert.Contains("exceed limits", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Decode_WhenCancelled_Throws()
    {
        byte[] file = BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24));

        Assert.Throws<OperationCanceledException>(() => Decode(file, new CancellationToken(canceled: true)));
    }

    [Theory]
    [InlineData(70_000, 1)]
    [InlineData(1, 70_000)]
    [InlineData(17_000, 17_000)]
    public void DeclaredSizeOverTheLimits_FailsBeforeAllocating(int width, int height)
    {
        byte[] file = BmpFixture.Build(40, width, height, 24, BiRgb, []);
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

    public static TheoryData<bool, int, int, int, int> Regions()
    {
        var data = new TheoryData<bool, int, int, int, int>();
        foreach (bool topDown32 in new[] { false, true })
        {
            data.Add(topDown32, 0, 0, 1, 1);
            data.Add(topDown32, 36, 28, 1, 1);
            data.Add(topDown32, 0, 0, 37, 29);
            data.Add(topDown32, 0, 10, 37, 1);
            data.Add(topDown32, 20, 0, 1, 29);
            data.Add(topDown32, 5, 7, 13, 11);
        }
        return data;
    }

    // A bottom-up 24-bit file, or a top-down 32-bit one.
    [Theory]
    [MemberData(nameof(Regions))]
    public void Region_EqualsTheSameRectangleOfAFullDecode(bool topDown32, int x, int y, int width, int height)
    {
        const int Rw = 37;
        const int Rh = 29;
        byte[] file = topDown32
            ? BmpFixture.Build(40, Rw, -Rh, 32, BiRgb, BmpFixture.Rows(Rw, Rh, 32, Colour32, topDown: true))
            : BmpFixture.Build(40, Rw, Rh, 24, BiRgb, BmpFixture.Rows(Rw, Rh, 24, Colour24));
        using var full = new BufferSink();
        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), full, CancellationToken.None);
        using PixelBuffer whole = full.TakeBuffer();

        using PixelBuffer region = ((IImageCodec)Codec).DecodeRegion(
            ByteSource.FromMemory(file),
            0,
            new RectI(x, y, width, height),
            DecodeLimits.Default,
            CancellationToken.None
        );

        Assert.Equal((width, height), (region.Width, region.Height));
        for (int r = 0; r < height; r++)
            Assert.Equal(whole.GetRow(0, y + r).Slice(x * 4, width * 4).ToArray(), region.GetRow(0, r).ToArray());
    }

    [Theory]
    [InlineData("1-bit palette", 1)]
    [InlineData("4-bit palette", 4)]
    [InlineData("8-bit palette", 8)]
    [InlineData("24-bit", 8)]
    [InlineData("32-bit", 8)]
    [InlineData("16-bit", 5)]
    [InlineData("16-bit 5-6-5 bitfields", 6)]
    [InlineData("32-bit 10-10-10 bitfields", 10)]
    [InlineData("zero bitfields", 1)]
    [InlineData("RLE4", 4)]
    [InlineData("RLE8", 8)]
    public void Identify_reports_the_stored_bit_depth(string kind, int expected)
    {
        byte[] file = kind switch
        {
            "1-bit palette" => BmpFixture.Build(
                40,
                W,
                H,
                1,
                BiRgb,
                BmpFixture.Rows(W, H, 1, (x, y) => Index(x, y, 1)),
                BmpFixture.Palette(2, 4)
            ),
            "4-bit palette" => BmpFixture.Build(
                40,
                W,
                H,
                4,
                BiRgb,
                BmpFixture.Rows(W, H, 4, (x, y) => Index(x, y, 4)),
                BmpFixture.Palette(16, 4)
            ),
            "8-bit palette" => BmpFixture.Build(
                40,
                W,
                H,
                8,
                BiRgb,
                BmpFixture.Rows(W, H, 8, (x, y) => Index(x, y, 8)),
                BmpFixture.Palette(256, 4)
            ),
            "24-bit" => BmpFixture.Build(40, W, H, 24, BiRgb, BmpFixture.Rows(W, H, 24, Colour24)),
            "32-bit" => BmpFixture.Build(40, W, H, 32, BiRgb, BmpFixture.Rows(W, H, 32, Colour32)),
            "16-bit" => BmpFixture.Build(40, W, H, 16, BiRgb, BmpFixture.Rows(W, H, 16, (x, y) => (uint)(x + y))),
            "16-bit 5-6-5 bitfields" => BmpFixture.Build(
                40,
                W,
                H,
                16,
                BiBitfields,
                BmpFixture.Rows(W, H, 16, (x, y) => (uint)(x + y)),
                masks: [0xF800, 0x07E0, 0x001F]
            ),
            "32-bit 10-10-10 bitfields" => BmpFixture.Build(
                40,
                W,
                H,
                32,
                BiBitfields,
                BmpFixture.Rows(W, H, 32, Colour32),
                masks: [0x3FF00000, 0x000FFC00, 0x000003FF]
            ),
            "zero bitfields" => BmpFixture.Build(
                40,
                W,
                H,
                32,
                BiBitfields,
                BmpFixture.Rows(W, H, 32, Colour32),
                masks: [0, 0, 0]
            ),
            "RLE4" => BmpFixture.Build(40, W, H, 4, BiRle4, [0x00, 0x01], BmpFixture.Palette(16, 4)),
            "RLE8" => BmpFixture.Build(40, W, H, 8, BiRle8, [0x00, 0x01], BmpFixture.Palette(256, 4)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        ImageInfo identified = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, CancellationToken.None);
        ImageInfo decoded = Codec.Decode(
            ByteSource.FromMemory(file),
            new DecodeRequest(),
            new MemoryPixelSink(),
            CancellationToken.None
        );

        Assert.Equal(expected, identified.BitsPerSample);
        Assert.Equal(expected, decoded.BitsPerSample);
    }

    [Fact]
    public void An_end_of_bitmap_RLE_stream_paints_the_whole_declared_size_transparent()
    {
        byte[] file = BmpFixture.Build(40, 300, 200, 8, BiRle8, [0x00, 0x01], BmpFixture.Palette(256, 4));

        MemoryPixelSink decoded = Decode(file);
        var refused = new MemoryPixelSink();
        var limits = new DecodeLimits { MaxPixels = 59_999 };

        Assert.Equal(new SizeI(300, 200), decoded.Size);
        Assert.Equal(PixelFormat.Bgra8, decoded.Header!.Format);
        Assert.Equal(300 * 200 * 4, decoded.Pixels.Length);
        Assert.DoesNotContain(decoded.Pixels, sample => sample != 0);
        Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Limits = limits }, refused, CancellationToken.None)
        );
        Assert.Null(refused.Header);
    }
}
