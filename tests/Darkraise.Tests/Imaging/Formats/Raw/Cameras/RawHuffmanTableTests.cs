using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw.Cameras;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Cameras;

public class RawHuffmanTableTests
{
    // One code of 1 bit and two of 2, then what dcraw's tables have behind their values.
    [Fact]
    public void Each_code_fills_its_share_and_the_bytes_behind_the_values_do_not_count()
    {
        var table = RawHuffmanTable.Create(Hex("01020000000000000000000000000000 07 08 09 00 00 FF"));

        Assert.Equal(2, table.Longest);
        Assert.Equal([0x107, 0x107, 0x208, 0x209], table.Entries);
    }

    // The first of dcraw's Nikon tables names 14 codes and lists 13 values; its last value is a zero of the padding.
    [Fact]
    public void A_table_may_take_its_last_value_from_the_padding()
    {
        byte[] nikon = [0, 1, 5, 1, 1, 1, 1, 1, 1, 2, 0, 0, 0, 0, 0, 0, 5, 4, 3, 6, 2, 7, 1, 0, 8, 9, 11, 10, 12, 0, 0, 0];

        var table = RawHuffmanTable.Create(nikon);

        Assert.Equal((10, 0x205, 0xA00), (table.Longest, table.Entries[0], table.Entries[1023]));
        Assert.Equal(0xA0C, table.Entries[1022]);
        Assert.Throws<MalformedFileException>(() => RawHuffmanTable.Create(nikon.AsSpan(0, 29)));
    }

    [Theory]
    [InlineData("0000000000000000000000000000000000")]
    [InlineData("030000000000000000000000000000000102030000")]
    [InlineData("0104000000000000000000000000000001020304050600")]
    [InlineData("0200000000000000000000000000000001")]
    [InlineData("01")]
    [InlineData("")]
    public void Counts_that_name_no_code_too_many_or_missing_values_are_damage(string counted) =>
        Assert.Throws<MalformedFileException>(() => RawHuffmanTable.Create(Hex(counted)));

    // Samsung's second form: the lengths are not in ascending order.
    [Fact]
    public void Lengths_in_the_order_of_the_codes_make_the_same_table()
    {
        byte[] lengths = [3, 3, 2, 2, 4, 6, 7, 8, 9, 10, 10, 5, 4, 4];
        byte[] values = [4, 7, 6, 5, 3, 0, 9, 10, 11, 12, 13, 1, 8, 2];

        var table = RawHuffmanTable.FromLengths(lengths, values);

        Assert.Equal((10, 1024), (table.Longest, table.Entries.Length));
        Assert.Equal(
            [0x304, 0x307, 0x206, 0x205, 0x403, 0x600, 0x709, 0x80A, 0x90B, 0xA0C, 0xA0D, 0x501, 0x408, 0x402],
            ((int[])[0, 128, 256, 512, 768, 832, 848, 856, 860, 862, 863, 864, 896, 960]).Select(at => (int)table.Entries[at])
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("00")]
    [InlineData("11")]
    [InlineData("010101")]
    [InlineData("0201")]
    public void Lengths_that_are_no_code_are_damage(string lengths) =>
        Assert.Throws<MalformedFileException>(() => RawHuffmanTable.FromLengths(Hex(lengths), new byte[3]));

    [Fact]
    public void Lengths_without_values_are_damage() =>
        Assert.Throws<MalformedFileException>(() => RawHuffmanTable.FromLengths([1, 1], [5]));

    [Fact]
    public void Bits_that_start_no_code_are_damage()
    {
        var table = RawHuffmanTable.FromLengths([1, 2], [5, 6]);
        using RawBitReader reader = new(Source([0b0101_1000]), 0, 1, RawBitOrder.Bytes, false, Context());

        Assert.Equal((5, 6), (reader.Symbol(table), reader.Symbol(table)));
        Assert.Throws<MalformedFileException>(() => reader.Symbol(table));
    }
}
