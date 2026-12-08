using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Bmp;

// Recovery of a file that ends inside its pixel data: the pixels wholly present are kept, every later pixel is
// 00 00 00 00, and one bmp.truncated warning names the byte where the data stops. Expected bytes are worked out by
// hand, in Bgra8 order; the palette's entry 1 is blue 0x28, green 0x32, red 0x3C.
public sealed class BmpRecoveryTests
{
    private const int BiRgb = 0;
    private const int BiRle8 = 1;
    private const int BiRle4 = 2;
    private const int Rle24 = 4;
    private const string Truncated = "bmp.truncated";

    private static readonly byte[] TwoColours = [0x0A, 0x14, 0x1E, 0, 0x28, 0x32, 0x3C, 0];
    private static readonly byte[] Entry0 = [0x0A, 0x14, 0x1E, 0xFF];
    private static readonly byte[] Entry1 = [0x28, 0x32, 0x3C, 0xFF];
    private static readonly byte[] Clear = [0, 0, 0, 0];

    private static readonly BmpCodec Codec = new();

    private static (ImageInfo Info, MemoryPixelSink Sink) Decode(byte[] file)
    {
        var sink = new MemoryPixelSink();
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default);
        return (info, sink);
    }

    private static ImageInfo Identify(byte[] file) => Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);

    private static byte[] Rle(int width, int height, int bitCount, int compression, params byte[] stream) =>
        BmpFixture.Build(40, width, height, bitCount, compression, stream, bitCount == 24 ? null : TwoColours);

    private static byte[] Rows(params byte[][][] rows) => [.. rows.SelectMany(row => row).SelectMany(pixel => pixel)];

    // A 4x4 file of 24 bits whose pixel (x, y) is blue 16y + x, green 100 + 16y + x, red 200 + 16y + x; its pixel data
    // starts at byte 54 and each stored row is 12 bytes.
    private static byte[] FourByFour() =>
        BmpFixture.Build(
            40,
            4,
            4,
            24,
            BiRgb,
            BmpFixture.Rows(
                4,
                4,
                24,
                (x, y) => (uint)((16 * y) + x) | (uint)(100 + (16 * y) + x) << 8 | (uint)(200 + (16 * y) + x) << 16
            )
        );

    private static byte[] Opaque(int x, int y) =>
        [(byte)((16 * y) + x), (byte)(100 + (16 * y) + x), (byte)(200 + (16 * y) + x), 255];

    // The file above cut 30 bytes into its pixel data: stored rows 0 and 1 (image rows 3 and 2) and two pixels of
    // stored row 2 (image row 1).
    private static readonly byte[] KeptOfTheCutFile = Rows(
        [.. Enumerable.Repeat(Clear, 4)],
        [Opaque(0, 1), Opaque(1, 1), Clear, Clear],
        [Opaque(0, 2), Opaque(1, 2), Opaque(2, 2), Opaque(3, 2)],
        [Opaque(0, 3), Opaque(1, 3), Opaque(2, 3), Opaque(3, 3)]
    );

    [Fact]
    public void A_cut_uncompressed_file_keeps_the_pixels_before_the_cut()
    {
        byte[] file = FourByFour()[..84];

        var (info, sink) = Decode(file);

        Assert.Equal(KeptOfTheCutFile, sink.Pixels);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(Truncated, warning.Code);
        Assert.EndsWith("at byte 84", warning.Message);
        Assert.Equal([warning], Identify(file).Warnings);
    }

    [Theory]
    [InlineData(54, 0, 0)]
    [InlineData(56, 0, 0)]
    [InlineData(57, 1, 0)]
    [InlineData(66, 4, 0)]
    [InlineData(77, 4, 3)]
    [InlineData(101, 4, 4)]
    public void A_cut_uncompressed_file_keeps_exactly_its_whole_pixels(int length, int wholeInRow3, int wholeInRow2)
    {
        byte[] file = FourByFour()[..length];

        var (info, sink) = Decode(file);

        for (int y = 0; y < 4; y++)
        {
            int whole = y switch
            {
                3 => wholeInRow3,
                2 => wholeInRow2,
                _ => length == 101 ? (y == 1 ? 4 : 3) : 0,
            };
            for (int x = 0; x < 4; x++)
                Assert.Equal(x < whole ? Opaque(x, y) : Clear, sink.Pixel8At(x, y));
        }
        Assert.EndsWith($"at byte {length}", Assert.Single(info.Warnings).Message);
    }

    [Fact]
    public void A_whole_file_without_its_last_row_padding_has_no_warning()
    {
        // 3x2 at 24 bits: nine bytes of pixels and three of padding in each row; the last padding is not needed.
        byte[] file = BmpFixture.Build(40, 3, 2, 24, BiRgb, BmpFixture.Rows(3, 2, 24, (x, y) => (uint)((x + 1) * (y + 2))));

        Assert.Empty(Decode(file[..^3]).Info.Warnings);
        Assert.Empty(Identify(file[..^3]).Warnings);
        Assert.Equal(Decode(file).Sink.Pixels, Decode(file[..^3]).Sink.Pixels);
        Assert.Single(Decode(file[..^4]).Info.Warnings);
    }

    [Fact]
    public void A_cut_top_down_and_a_cut_indexed_file_keep_their_first_pixels()
    {
        // 4x2 top-down at 24 bits, cut one byte into its fourth pixel.
        byte[] topDown = BmpFixture.Build(
            40,
            4,
            -2,
            24,
            BiRgb,
            BmpFixture.Rows(4, 2, 24, (x, _) => (uint)(x + 1), topDown: true)
        );
        var (info, sink) = Decode(topDown[..64]);
        Assert.Equal(
            Rows(
                [
                    [1, 0, 0, 255],
                    [2, 0, 0, 255],
                    [3, 0, 0, 255],
                    Clear,
                ],
                [.. Enumerable.Repeat(Clear, 4)]
            ),
            sink.Pixels
        );
        Assert.EndsWith("at byte 64", Assert.Single(info.Warnings).Message);

        // 10x2 at 1 bit, indices 0101010101 in both rows: each stored row is four bytes, and the file ends after the
        // first byte of the bottom row, which holds eight of its pixels.
        byte[] oneBit = BmpFixture.Build(40, 10, 2, 1, BiRgb, BmpFixture.Rows(10, 2, 1, (x, _) => (uint)(x & 1)), TwoColours);
        (info, sink) = Decode(oneBit[..63]);
        Assert.Equal(
            Rows(
                [.. Enumerable.Repeat(Clear, 10)],
                [Entry0, Entry1, Entry0, Entry1, Entry0, Entry1, Entry0, Entry1, Clear, Clear]
            ),
            sink.Pixels
        );
        Assert.EndsWith("at byte 63", Assert.Single(info.Warnings).Message);
    }

    [Fact]
    public void A_cut_RLE_stream_keeps_what_it_painted()
    {
        byte[] painted = Rows([.. Enumerable.Repeat(Clear, 4)], [Entry1, Entry1, Entry1, Entry1]);

        // Four of colour 1; end of line; then the first byte of a command. The pixel data starts at byte 62.
        byte[] cut = Rle(4, 2, 8, BiRle8, 4, 1, 0, 0, 2);
        var (info, sink) = Decode(cut);
        Assert.Equal(painted, sink.Pixels);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(Truncated, warning.Code);
        Assert.EndsWith("at byte 66", warning.Message);
        Assert.Empty(Identify(cut).Warnings);

        // The stream ends at a command boundary with the top row still to come.
        (info, sink) = Decode(Rle(4, 2, 8, BiRle8, 4, 1, 0, 0));
        Assert.Equal(painted, sink.Pixels);
        warning = Assert.Single(info.Warnings);
        Assert.Equal(Truncated, warning.Code);
        Assert.EndsWith("at byte 66", warning.Message);

        // Both rows and their ends of line, with no end-of-bitmap code.
        (info, sink) = Decode(Rle(4, 2, 8, BiRle8, 4, 1, 0, 0, 4, 1, 0, 0));
        Assert.Equal(Rows([Entry1, Entry1, Entry1, Entry1], [Entry1, Entry1, Entry1, Entry1]), sink.Pixels);
        Assert.Empty(info.Warnings);
    }

    [Fact]
    public void A_stream_that_ends_on_the_last_row_warns_only_while_pixels_are_left()
    {
        // The top row is painted whole, with neither its end of line nor the end of the bitmap.
        Assert.Empty(Decode(Rle(4, 2, 8, BiRle8, 4, 1, 0, 0, 4, 1)).Info.Warnings);

        // Three of the top row's four pixels.
        var (info, sink) = Decode(Rle(4, 2, 8, BiRle8, 4, 1, 0, 0, 3, 1));
        Assert.Equal(Rows([Entry1, Entry1, Entry1, Clear], [Entry1, Entry1, Entry1, Entry1]), sink.Pixels);
        Assert.EndsWith("at byte 68", Assert.Single(info.Warnings).Message);

        // An absolute run of three without its padding byte: whole in a file three pixels wide; in one four wide the
        // data stops where the padding byte would be.
        Assert.Empty(Decode(Rle(3, 1, 8, BiRle8, 0, 3, 1, 1, 1)).Info.Warnings);
        (info, sink) = Decode(Rle(4, 1, 8, BiRle8, 0, 3, 1, 1, 1));
        Assert.Equal(Rows([Entry1, Entry1, Entry1, Clear]), sink.Pixels);
        Assert.EndsWith("at byte 67", Assert.Single(info.Warnings).Message);
    }

    [Fact]
    public void A_cut_absolute_run_keeps_its_whole_pixels()
    {
        // RLE8: an absolute run of four with two of its bytes.
        var (info, sink) = Decode(Rle(4, 1, 8, BiRle8, 0, 4, 1, 0));
        Assert.Equal(Rows([Entry1, Entry0, Clear, Clear]), sink.Pixels);
        Assert.EndsWith("at byte 62", Assert.Single(info.Warnings).Message);

        // RLE4: an absolute run of five (three bytes) with one byte, which holds two pixels.
        (info, sink) = Decode(BmpFixture.Build(40, 6, 1, 4, BiRle4, [0, 5, 0x10], TwoColours));
        Assert.Equal(Rows([Entry1, Entry0, Clear, Clear, Clear, Clear]), sink.Pixels);
        Assert.Equal(Truncated, Assert.Single(info.Warnings).Code);

        // RLE4: one pixel, then an absolute run of three (two bytes) with one byte.
        (info, sink) = Decode(BmpFixture.Build(40, 6, 1, 4, BiRle4, [1, 0x00, 0, 3, 0x11], TwoColours));
        Assert.Equal(Rows([Entry0, Entry1, Entry1, Clear, Clear, Clear]), sink.Pixels);
        Assert.EndsWith("at byte 64", Assert.Single(info.Warnings).Message);

        // RLE24: an absolute run of three with four bytes: one whole pixel and a third of the next.
        (info, sink) = Decode(Rle(4, 1, 24, Rle24, 0, 3, 1, 2, 3, 4));
        Assert.Equal(
            Rows([
                [1, 2, 3, 255],
                Clear,
                Clear,
                Clear,
            ]),
            sink.Pixels
        );
        Assert.EndsWith("at byte 54", Assert.Single(info.Warnings).Message);
    }

    [Fact]
    public void A_cut_run_or_jump_paints_nothing_more()
    {
        // RLE24: one pixel, then a run of two whose colour has two of its three bytes.
        var (info, sink) = Decode(Rle(4, 1, 24, Rle24, 1, 9, 8, 7, 2, 1, 2));
        Assert.Equal(
            Rows([
                [9, 8, 7, 255],
                Clear,
                Clear,
                Clear,
            ]),
            sink.Pixels
        );
        Assert.EndsWith("at byte 58", Assert.Single(info.Warnings).Message);

        // RLE8: one pixel, then a jump with one of its two bytes.
        (info, sink) = Decode(Rle(4, 2, 8, BiRle8, 1, 1, 0, 2, 1));
        Assert.Equal(Rows([.. Enumerable.Repeat(Clear, 4)], [Entry1, Clear, Clear, Clear]), sink.Pixels);
        Assert.EndsWith("at byte 64", Assert.Single(info.Warnings).Message);
    }

    [Fact]
    public void A_cut_stream_in_a_tall_file_leaves_the_bands_above_it_clear()
    {
        // 2x600: the bands hold RLE rows 0-87, 88-343 and 344-599. Two of colour 1; end of line; up 255 and 44 to
        // row 300; two of colour 1; end of line; then half a command, at stream byte 16.
        var (info, sink) = Decode(Rle(2, 600, 8, BiRle8, 2, 1, 0, 0, 0, 2, 0, 255, 0, 2, 0, 44, 2, 1, 0, 0, 7));

        for (int y = 0; y < 600; y++)
        {
            byte[] expected = y is 599 or 299 ? Entry1 : Clear;
            Assert.Equal(expected, sink.Pixel8At(0, y));
            Assert.Equal(expected, sink.Pixel8At(1, y));
        }
        Assert.EndsWith("at byte 78", Assert.Single(info.Warnings).Message);
    }

    [Fact]
    public void Zeroes_are_written_not_left_over()
    {
        byte[] white = BmpFixture.Build(40, 4, 4, 24, BiRgb, BmpFixture.Rows(4, 4, 24, (_, _) => 0xFFFFFF));
        for (int i = 0; i < 4; i++)
            Assert.All(Decode(white).Sink.Pixels, value => Assert.Equal(255, value));

        Assert.Equal(KeptOfTheCutFile, Decode(FourByFour()[..84]).Sink.Pixels);
    }

    [Theory]
    [InlineData("header")]
    [InlineData("masks")]
    [InlineData("palette start")]
    [InlineData("palette")]
    public void Cut_headers_palettes_and_masks_stay_malformed(string what)
    {
        byte[] indexed = BmpFixture.Build(40, 4, 4, 8, BiRgb, new byte[16], BmpFixture.Palette(256, 4));
        byte[] bitfields = BmpFixture.Build(40, 1, 1, 32, 3, new byte[4], masks: [0x00FF0000, 0x0000FF00, 0x000000FF]);
        byte[] file = what switch
        {
            "header" => indexed[..40],
            "masks" => bitfields[..60],
            "palette start" => indexed[..54],
            _ => indexed[..(54 + 6)],
        };

        Assert.Throws<MalformedFileException>(() => Identify(file));
        Assert.Throws<MalformedFileException>(() => Decode(file));
    }
}
