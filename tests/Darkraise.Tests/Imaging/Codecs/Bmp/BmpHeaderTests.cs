using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Bmp;

// Header sizes, depths, masks and compression pairings by list B of the simple-formats record
// (tools/conformance/simple_lists.json). Expected bytes are worked out by hand, in Bgra8 order.
public sealed class BmpHeaderTests
{
    private const int BiRgb = 0;
    private const int BiRle8 = 1;
    private const int BiRle4 = 2;
    private const int BiBitfields = 3;
    private const int BiAlphaBitfields = 6;

    private static readonly uint[] Bgra8888 = [0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000];
    private static readonly byte[] BlackRedGreenBlue = [0, 0, 0, 255, 0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255];

    private static readonly BmpCodec Codec = new();

    private static MemoryPixelSink Decode(byte[] file, DecodeLimits? limits = null)
    {
        var sink = new MemoryPixelSink();
        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Limits = limits ?? DecodeLimits.Default }, sink, default);
        return sink;
    }

    private static ImageInfo Identify(byte[] file) => Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);

    private static void AssertRefused<TException>(byte[] file)
        where TException : FileFormatException
    {
        Assert.Throws<TException>(() => Identify(file));
        Assert.Throws<TException>(() => Decode(file));
    }

    // A 4x1 file of 2 bits per pixel: the palette black, red, green, blue and the indices 0, 1, 2, 3.
    private static byte[] TwoBitFile() =>
        BmpFixture.Build(40, 4, 1, 2, BiRgb, [0x1B, 0, 0, 0], [0, 0, 0, 0, 0, 0, 255, 0, 0, 255, 0, 0, 255, 0, 0, 0]);

    private static byte[] OnePixel(int headerSize, int bitCount, int compression, uint pixel, uint[]? masks) =>
        BmpFixture.Build(headerSize, 1, 1, bitCount, compression, BmpFixture.Rows(1, 1, bitCount, (_, _) => pixel), masks: masks);

    [Theory]
    [InlineData(12)]
    [InlineData(16)]
    [InlineData(40)]
    [InlineData(52)]
    [InlineData(56)]
    [InlineData(64)]
    [InlineData(108)]
    [InlineData(124)]
    public void Header_sizes_decode_the_same_pixels(int headerSize)
    {
        // Stored bottom-up: (blue, white), then (red, green).
        uint[] top = [0xFF0000, 0x00FF00];
        uint[] bottom = [0x0000FF, 0xFFFFFF];
        byte[] file = BmpFixture.Build(
            headerSize,
            2,
            2,
            24,
            BiRgb,
            BmpFixture.Rows(2, 2, 24, (x, y) => y == 0 ? top[x] : bottom[x])
        );

        ImageInfo info = Identify(file);

        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255 }, Decode(file).Pixels);
        Assert.Equal((2, 2, PixelFormat.Bgra8, 1), (info.Width, info.Height, info.PixelFormat, info.FrameCount));
    }

    [Theory]
    [InlineData(13)]
    [InlineData(15)]
    [InlineData(65)]
    [InlineData(107)]
    [InlineData(125)]
    public void Other_header_sizes_are_malformed(int headerSize) =>
        AssertRefused<MalformedFileException>(BmpFixture.Build(headerSize, 2, 2, 24, BiRgb, new byte[16]));

    // An 18-byte header holds two bytes of the compression field: the field is not read, so the file is BI_RGB.
    [Fact]
    public void A_field_the_header_cannot_hold_reads_as_zero()
    {
        byte[] file = BmpFixture.Build(18, 1, 1, 24, BiRgb, [0x11, 0x22, 0x33, 0]);
        file[30] = 1;

        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 255 }, Decode(file).Pixels);
    }

    [Theory]
    [InlineData(16, 0x7FFFu, 255)]
    [InlineData(16, 0x0000u, 0)]
    [InlineData(32, 0x80FFFFFFu, 255)]
    public void A_core_header_reads_sixteen_and_thirty_two_bits(int bitCount, uint pixel, byte sample)
    {
        byte[] file = OnePixel(12, bitCount, BiRgb, pixel, null);

        Assert.Equal(new byte[] { sample, sample, sample, 255 }, Decode(file).Pixels);
    }

    [Theory]
    [InlineData(40, 0)]
    [InlineData(40, 2)]
    [InlineData(12, 0)]
    public void A_plane_count_other_than_one_is_malformed(int headerSize, ushort planes)
    {
        byte[] file = BmpFixture.Build(headerSize, 2, 2, 24, BiRgb, new byte[16]);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(headerSize == 12 ? 22 : 26), planes);

        AssertRefused<MalformedFileException>(file);
    }

    [Fact]
    public void Two_bit_files_decode()
    {
        byte[] file = TwoBitFile();

        Assert.Equal(BlackRedGreenBlue, Decode(file).Pixels);
        Assert.Equal(2, Identify(file).BitsPerSample);
    }

    [Theory]
    [InlineData(40, BiAlphaBitfields, 0x80)]
    [InlineData(56, BiAlphaBitfields, 0x80)]
    [InlineData(64, BiAlphaBitfields, 0x80)]
    [InlineData(56, BiBitfields, 0x80)]
    [InlineData(108, BiBitfields, 0x80)]
    [InlineData(124, BiBitfields, 0x80)]
    [InlineData(40, BiBitfields, 0xFF)]
    [InlineData(52, BiBitfields, 0xFF)]
    [InlineData(64, BiBitfields, 0xFF)]
    [InlineData(12, BiRgb, 0xFF)]
    [InlineData(16, BiRgb, 0xFF)]
    [InlineData(40, BiRgb, 0xFF)]
    [InlineData(52, BiRgb, 0xFF)]
    [InlineData(56, BiRgb, 0xFF)]
    [InlineData(64, BiRgb, 0xFF)]
    [InlineData(108, BiRgb, 0xFF)]
    [InlineData(124, BiRgb, 0xFF)]
    public void Alpha_follows_list_B(int headerSize, int compression, byte alpha)
    {
        uint[]? masks =
            compression == BiRgb ? (headerSize >= 52 ? Bgra8888 : null)
            : compression == BiBitfields && headerSize == 40 ? Bgra8888[..3]
            : Bgra8888;
        byte[] file = OnePixel(headerSize, 32, compression, 0x80112233, masks);

        Assert.Equal(new byte[] { 0x33, 0x22, 0x11, alpha }, Decode(file).Pixels);
    }

    [Fact]
    public void A_fully_transparent_image_stays_transparent()
    {
        byte[] file = BmpFixture.Build(
            108,
            2,
            2,
            32,
            BiBitfields,
            BmpFixture.Rows(2, 2, 32, (_, _) => 0x00112233),
            masks: Bgra8888
        );

        Assert.Equal(
            new byte[] { 0x33, 0x22, 0x11, 0, 0x33, 0x22, 0x11, 0, 0x33, 0x22, 0x11, 0, 0x33, 0x22, 0x11, 0 },
            Decode(file).Pixels
        );
    }

    // 0x8408 under 5-6-5 is red 16, green 32, blue 8: replicated, 132, 130 and 66. Ten bits keep their top eight
    // (0x2AB gives 170), two bits repeat four times (2 gives 170) and one bit fills the byte.
    [Theory]
    [InlineData(40, 16, BiBitfields, 0xF800u, 0x07E0u, 0x001Fu, 0u, 0x8408u, 66, 130, 132, 255)]
    [InlineData(108, 32, BiBitfields, 0x3FF00000u, 0x000FFC00u, 0x000003FFu, 0xC0000000u, 0xAAB00000u, 0, 0, 170, 170)]
    [InlineData(40, 16, BiAlphaBitfields, 0x7C00u, 0x03E0u, 0x001Fu, 0x8000u, 0x8000u, 0, 0, 0, 255)]
    [InlineData(40, 16, BiAlphaBitfields, 0x7C00u, 0x03E0u, 0x001Fu, 0x8000u, 0x7FFFu, 255, 255, 255, 0)]
    [InlineData(40, 32, BiBitfields, 0xFFFFFFFFu, 0u, 0u, 0u, 0x12345678u, 0, 0, 0x12, 255)]
    public void Masks_of_any_contiguous_run_widen_by_list_B_h(
        int headerSize,
        int bitCount,
        int compression,
        uint red,
        uint green,
        uint blue,
        uint alpha,
        uint pixel,
        byte b,
        byte g,
        byte r,
        byte a
    )
    {
        uint[] masks = compression == BiBitfields && headerSize == 40 ? [red, green, blue] : [red, green, blue, alpha];
        byte[] file = OnePixel(headerSize, bitCount, compression, pixel, masks);

        Assert.Equal(new[] { b, g, r, a }, Decode(file).Pixels);
    }

    [Theory]
    [InlineData(32, 0x00F0F000u, 0x00000F00u, 0x000000FFu, 0u)]
    [InlineData(32, 0x00FF0000u, 0x0001FF00u, 0x000000FFu, 0u)]
    [InlineData(32, 0x00FF0000u, 0x0000FF00u, 0x000000FFu, 0xFF800000u)]
    [InlineData(32, 0x00FF0000u, 0x0000FF00u, 0x000000FFu, 0xA0000000u)]
    [InlineData(16, 0x001F0000u, 0x000007E0u, 0x0000001Fu, 0u)]
    public void Bad_masks_are_malformed(int bitCount, uint red, uint green, uint blue, uint alpha) =>
        AssertRefused<MalformedFileException>(OnePixel(108, bitCount, BiBitfields, 0, [red, green, blue, alpha]));

    [Theory]
    [InlineData(40)]
    [InlineData(64)]
    public void Compression_pairings_follow_list_B_j(int headerSize)
    {
        byte[] Paired(int bitCount, int compression) =>
            BmpFixture.Build(
                headerSize,
                4,
                3,
                bitCount,
                compression,
                new byte[64],
                bitCount <= 8 ? BmpFixture.Palette(1 << bitCount, 4) : null,
                bitCount > 8 ? Bgra8888[..3] : null
            );

        AssertRefused<UnsupportedFormatException>(Paired(1, BiBitfields));
        AssertRefused<UnsupportedFormatException>(Paired(64, BiRgb));
        AssertRefused<MalformedFileException>(Paired(24, BiBitfields));
        AssertRefused<MalformedFileException>(Paired(8, BiAlphaBitfields));
        AssertRefused<MalformedFileException>(Paired(4, BiRle8));
        AssertRefused<MalformedFileException>(Paired(8, BiRle4));
        AssertRefused<MalformedFileException>(Paired(24, 5));
        AssertRefused<MalformedFileException>(Paired(24, 7));

        // The masks are read: 5-6-5 where BI_RGB would be 5-5-5, and red in the low byte where BI_RGB has blue.
        Assert.Equal(
            new byte[] { 0, 0, 255, 255 },
            Decode(OnePixel(headerSize, 16, BiBitfields, 0xF800, [0xF800, 0x07E0, 0x001F])).Pixels
        );
        Assert.Equal(
            new byte[] { 0x11, 0x22, 0x33, 255 },
            Decode(OnePixel(headerSize, 32, BiBitfields, 0x00112233, [0x000000FF, 0x0000FF00, 0x00FF0000])).Pixels
        );
        Assert.Equal(
            new byte[] { 255, 255, 255, 0 },
            Decode(OnePixel(headerSize, 16, BiAlphaBitfields, 0x7FFF, [0x7C00, 0x03E0, 0x001F, 0x8000])).Pixels
        );
        Assert.Equal(
            new byte[] { 0x33, 0x22, 0x11, 0x80 },
            Decode(OnePixel(headerSize, 32, BiAlphaBitfields, 0x80112233, Bgra8888)).Pixels
        );
    }

    // A header other than the 40-byte one holds its masks from its byte 40 on. One that ends before the last mask its
    // compression stores has no place for it, and is refused instead of decoding with that mask as zero.
    [Theory]
    [InlineData(20, BiBitfields)]
    [InlineData(44, BiBitfields)]
    [InlineData(48, BiBitfields)]
    [InlineData(52, BiAlphaBitfields)]
    public void A_header_too_short_for_its_masks_is_malformed(int headerSize, int compression) =>
        AssertRefused<MalformedFileException>(OnePixel(headerSize, 32, compression, 0x80112233, null));

    [Fact]
    public void A_cut_mask_block_is_malformed()
    {
        byte[] file = OnePixel(40, 32, BiAlphaBitfields, 0x80112233, Bgra8888);

        AssertRefused<MalformedFileException>(file[..68]);
    }

    // List B (g): the pixel data may start inside the palette, never inside the header or the masks, nor past the end.
    [Fact]
    public void A_pixel_offset_outside_the_pixel_area_is_malformed()
    {
        byte[] plain = BmpFixture.Build(40, 2, 2, 24, BiRgb, new byte[16]);
        byte[] masked = OnePixel(40, 32, BiBitfields, 0x00112233, Bgra8888[..3]);

        AssertRefused<MalformedFileException>(WithPixelOffset(plain, 30));
        AssertRefused<MalformedFileException>(WithPixelOffset(plain, 53));
        AssertRefused<MalformedFileException>(WithPixelOffset(masked, 58));
        AssertRefused<MalformedFileException>(WithPixelOffset(plain, plain.Length + 1));
        Assert.Equal(2, Identify(WithPixelOffset(plain, plain.Length)).Width);
    }

    private static byte[] WithPixelOffset(byte[] file, int offset)
    {
        byte[] copy = [.. file];
        BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(10), offset);
        return copy;
    }

    [Fact]
    public void BmpRows_decode_one_row()
    {
        byte[] file = TwoBitFile();
        BmpHeader header = BmpHeaderReader.Parse(file, file.Length, DecodeLimits.Default);
        var bgra = new byte[16];

        BmpRows.DecodeRow([0x1B], bgra, in header);

        Assert.Equal(BlackRedGreenBlue, bgra);
    }

    [Fact]
    public void Format_lists_the_dib_extension() => Assert.Equal(new[] { ".bmp", ".dib" }, new BmpCodec().Format.Extensions);

    // The third row is a complete file whose 100 x 100 x 4 delivered bytes are one more than the limit allows.
    [Theory]
    [InlineData(65_535, 65_535, 2_147_483_648, true)]
    [InlineData(100_000, 1, 2_147_483_648, true)]
    [InlineData(1, 100_000, 2_147_483_648, true)]
    [InlineData(100, 100, 39_999, false)]
    public void Limits_are_checked_before_allocation(int width, int height, long maxDecompressedBytes, bool identifyRefuses)
    {
        byte[] pixels = identifyRefuses ? [] : BmpFixture.Rows(width, height, 24, (x, y) => (uint)((x * 3) + y));
        byte[] file = BmpFixture.Build(40, width, height, 24, BiRgb, pixels);
        var limits = DecodeLimits.Default with { MaxDecompressedBytes = maxDecompressedBytes };
        var sink = new MemoryPixelSink();
        int largest = 0;
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        try
        {
            if (identifyRefuses)
                Assert.Throws<ImageLimitExceededException>(() => Codec.Identify(ByteSource.FromMemory(file), limits, default));
            else
                Assert.Equal(width, Codec.Identify(ByteSource.FromMemory(file), limits, default).Width);
            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Limits = limits }, sink, default)
            );
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.Null(sink.Header);
        Assert.True(largest <= 65_536, $"A buffer of {largest} bytes was acquired.");
    }

    [Fact]
    public void Delivered_bytes_at_the_limit_decode()
    {
        byte[] file = BmpFixture.Build(40, 100, 100, 24, BiRgb, BmpFixture.Rows(100, 100, 24, (x, y) => (uint)((x * 3) + y)));

        Assert.Equal(100, Decode(file, DecodeLimits.Default with { MaxDecompressedBytes = 40_000 }).RowsWritten);
    }

    // With the size limits lifted, a band of 256 rows of 2,097,152 pixels is 2^31 bytes, more than one buffer holds.
    [Fact]
    public void A_band_no_buffer_can_hold_is_refused_before_allocation()
    {
        const int Width = 2_097_152;
        const int Height = 256;
        byte[] head = BmpFixture.Build(40, Width, Height, 1, BiRgb, [], BmpFixture.Palette(2, 4));
        using var source = new ZeroPaddedSource(head, head.Length + ((long)Width / 8 * Height));
        var lifted = DecodeLimits.Default with
        {
            MaxWidth = int.MaxValue,
            MaxPixels = long.MaxValue,
            MaxDecompressedBytes = long.MaxValue,
        };
        var sink = new MemoryPixelSink();
        int largest = 0;
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        try
        {
            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Decode(source, new DecodeRequest { Limits = lifted }, sink, default)
            );
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.Null(sink.Header);
        Assert.True(largest <= 65_536, $"A buffer of {largest} bytes was acquired.");
    }

    // The head's bytes, then zeros up to length: a large file without its memory.
    private sealed class ZeroPaddedSource(byte[] head, long length) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            int count = (int)Math.Min(destination.Length, Math.Max(0, length - offset));
            destination[..count].Clear();
            if (offset < head.Length)
            {
                int fromHead = (int)Math.Min(count, head.Length - offset);
                head.AsSpan((int)offset, fromHead).CopyTo(destination);
            }
            return count;
        }

        public void Dispose() { }
    }
}
