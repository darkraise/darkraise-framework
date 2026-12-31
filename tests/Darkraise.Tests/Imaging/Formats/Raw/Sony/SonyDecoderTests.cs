using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Sony;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Sony;

public class SonyDecoderTests
{
    // Every camera's file states these places: 2000, 2600, 3225 and 3525 once divided by four.
    [Fact]
    public void The_slope_of_the_curve_doubles_at_each_place()
    {
        ushort[] curve = SonyDecoder.Curve([8000, 10400, 12900, 14100]);

        Assert.Equal(0x800, curve.Length);
        Assert.Equal(
            [0, 2, 2000, 2004, 3200, 3208, 17204],
            ((int[])[0, 1, 1000, 1001, 1300, 1301, 2047]).Select(number => (int)curve[number])
        );
    }

    [Fact]
    public void Without_its_places_the_curve_is_a_line() => Assert.Equal(4094, SonyDecoder.Curve([])[2047]);

    // The even columns: 300 at the first place, 100 at the second, then 100 and twice the numbers 0-13. The odd ones: largest
    // and smallest share a place, so that fifteen numbers follow, the last of which ends in the next block.
    [Fact]
    public void A_block_holds_one_parity_of_thirty_two_columns()
    {
        byte[] row = Hex("2C21030420201810 0A860322A158301A 05288008 000000000000000000000000");

        using RawFrame frame = DecodeBlocks(row, 32);

        Assert.Equal(
            [300, 100, 100, 102, 104, 106, 108, 110, 112, 114, 116, 118, 120, 122, 124, 126],
            Enumerable.Range(0, 16).Select(i => frame.Row(0)[2 * i] / 2)
        );
        Assert.All(Enumerable.Range(0, 16), i => Assert.Equal(10, frame.Row(0)[2 * i + 1]));
    }

    // Largest 2047 and smallest 0: seven bits stand for sixteen times as much, and none passes 2047.
    [Fact]
    public void The_differences_grow_with_the_blocks_range()
    {
        using RawFrame frame = DecodeBlocks([.. Hex("FF07C0C3FFFFFFFFFFFFFFFFFFFFFFFF"), .. new byte[16]], 32);

        Assert.Equal(0, frame.Row(0)[0]);
        Assert.Equal(2032 * 2, frame.Row(0)[2]);
        Assert.Equal(2047 * 2, frame.Row(0)[30]);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(40)]
    [InlineData(63)]
    public void Columns_after_the_last_whole_block_are_zero(int width)
    {
        using RawFrame frame = DecodeBlocks([.. Enumerable.Repeat((byte)0xFF, width)], width);

        int whole = width / 32 * 32;
        Assert.False(frame.Row(0)[..whole].Contains((ushort)0));
        Assert.Equal(0, frame.Row(0)[whole..].ToArray().Where((_, column) => (column & 1) == 1).Sum(sample => sample));
        Assert.Equal(width == 63, frame.Row(0)[whole..].ContainsAnyExcept((ushort)0));
    }

    [Fact]
    public void Columns_run_from_the_last_to_the_first_and_the_even_rows_before_the_odd()
    {
        // The code 11 stands for a difference of one bit, and a bit of 1 for one more: 1 to 8.
        using IByteSource source = Source(Hex("FFFFFF00"));
        using RawFrame frame = Frame(2, 4);

        SonyDecoder.DecodeColumns(source, new RawStream(0, 4, 12), 3, frame, Context());

        Assert.Equal([5, 1], frame.Row(0).ToArray());
        Assert.Equal([7, 3], frame.Row(1).ToArray());
        Assert.Equal([6, 2], frame.Row(2).ToArray());
        Assert.Equal([0, 0], frame.Row(3).ToArray());
    }

    [Fact]
    public void A_sample_past_twelve_bits_fails_with_a_format_exception()
    {
        // A bit of 0 stands for one less, and the first sample is predicted as 0.
        using IByteSource source = Source(Hex("C000000000000000"));
        using RawFrame frame = Frame(2, 4);

        Assert.Throws<MalformedFileException>(() =>
            SonyDecoder.DecodeColumns(source, new RawStream(0, 8, 12), 4, frame, Context())
        );
    }

    // The first entry of a DSLR-A700's hidden directory: 136 entries, then tag 0x7310 of four 16-bit numbers.
    [Fact]
    public void The_hidden_directory_is_decrypted()
    {
        byte[] bytes = Hex("DCC2D4A5 4AC47CBC 34AE1917 25D81477 AB");
        SonyPrivate.Decrypt(bytes, 1_144_201_745);

        Assert.Equal(Hex("88001073 03000400 00003699 00001173 AB"), bytes);
        Assert.Equal(0x7310, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2)));
    }

    // The curve is a line, so that a sample is twice its number.
    private static RawFrame DecodeBlocks(byte[] rows, int width)
    {
        using IByteSource source = Source(rows);
        RawFrame frame = Frame(width, rows.Length / width);
        SonyDecoder.DecodeBlocks(source, new RawStream(0, rows.Length, 14), SonyDecoder.Curve([]), frame, Context());
        return frame;
    }
}
