using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Jbig2;
using static Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures.Jbig2CodedBits;

namespace Darkraise.Tests.Imaging.Codecs.Jbig2.Procedures;

public sealed class Jbig2EntropyTests
{
    // T.88 H.2: the decisions of one context, packed, and their coding, which ends with a marker.
    private const string Decisions = "00020051000000C00352872AAAAAAAAA82C02000FCD79EF6BF7FED904F46A3BF";
    private const string Coded = "84C73BFCE1A1430402200000410DBB86F4317FFF88FF37471ADB6ADFFFAC";

    [Fact]
    public void The_arithmetic_decoder_gives_the_test_sequence_of_annex_H()
    {
        Assert.Equal(Decisions, Decode(Convert.FromHexString(Coded)));
    }

    // E.3.4: a marker reads as FF without end, and so does the end of the data.
    [Fact]
    public void Arithmetic_data_that_ends_reads_as_after_a_marker()
    {
        byte[] coded = Convert.FromHexString(Coded);

        Assert.Equal(Decisions, Decode(coded[..^2]));
        Assert.Equal(Decode([.. coded[..10], 0xFF, 0xAC]), Decode(coded[..10]));
    }

    // One value of each table's most telling lines, from the code words Tables B.1 to B.15 print.
    [Theory]
    [InlineData(1, "0 1111", 15)]
    [InlineData(1, "10 00000001", 17)]
    [InlineData(1, "110 0000000000000010", 274)]
    [InlineData(1, "111 00000000000000000000000000000001", 65809)]
    [InlineData(2, "1110 101", 8)]
    [InlineData(2, "11110 000001", 12)]
    [InlineData(2, "111110 00000000000000000000000000000001", 76)]
    [InlineData(2, "111111", null)]
    [InlineData(3, "11111110 00000001", -255)]
    [InlineData(3, "11111111 00000000000000000000000000000010", -259)]
    [InlineData(3, "1111110 00000000000000000000000000000000", 75)]
    [InlineData(3, "111110", null)]
    [InlineData(4, "11111 00000000000000000000000000000100", 80)]
    [InlineData(5, "1111110 00000010", -253)]
    [InlineData(5, "1111111 00000000000000000000000000000001", -257)]
    [InlineData(6, "11100 0000000001", -2047)]
    [InlineData(6, "111110 00000000000000000000000000000001", -2050)]
    [InlineData(6, "111111 00000000000000000000000000000001", 2049)]
    [InlineData(7, "11110 00000000000000000000000000000000", -1025)]
    [InlineData(7, "11111 00000000000000000000000000000000", 2048)]
    [InlineData(8, "111111101", -3)]
    [InlineData(8, "1010", -1)]
    [InlineData(8, "111111110 00000000000000000000000000000001", -17)]
    [InlineData(8, "01", null)]
    [InlineData(9, "111111111 00000000000000000000000000000001", 3340)]
    [InlineData(9, "00", null)]
    [InlineData(10, "11111101", 5)]
    [InlineData(10, "11111110 00000000000000000000000000000000", -22)]
    [InlineData(10, "10", null)]
    [InlineData(11, "1100", 4)]
    [InlineData(11, "1111111 00000000000000000000000000000001", 142)]
    [InlineData(12, "1111010", 10)]
    [InlineData(12, "11111111 00000000000000000000000000000001", 74)]
    [InlineData(13, "11100", 4)]
    [InlineData(13, "1111111 00000000000000000000000000000001", 142)]
    [InlineData(14, "111", 2)]
    [InlineData(15, "1101", 2)]
    [InlineData(15, "1111110 00000000000000000000000000000011", -28)]
    [InlineData(15, "1111111 00000000000000000000000000000001", 26)]
    public void A_standard_table_reads_its_code_words(int table, string bits, int? expected)
    {
        Jbig2HuffmanTable standard = Jbig2HuffmanTable.Standard(table);
        var reader = new Jbig2BitReader(Bytes(bits));

        bool inBand = standard.TryRead(ref reader, out int value);

        Assert.Equal(expected, inBand ? value : null);
        Assert.Equal(table is 2 or 3 or 8 or 9 or 10, standard.HasOutOfBand);
    }

    // B.2 by hand: 3 bits a prefix length and 4 a range length, from -2 to 4. The lengths 1, 2, 3, 4, 4 give the codes
    // 0, 10, 110, 1110 and 1111, so the out-of-band line has the last.
    [Fact]
    public void A_code_table_segment_becomes_its_table()
    {
        byte[] data =
        [
            0b0_011_010_1,
            .. (byte[])[0xFF, 0xFF, 0xFF, 0xFE, 0, 0, 0, 4],
            .. Bytes("001 0001" + "010 0010" + "011" + "100" + "100"),
        ];

        Jbig2Work work = Work();
        Jbig2HuffmanTable table = Jbig2HuffmanTable.Read(data, work);
        var bits = new Jbig2BitReader(Bytes("0 1" + "10 11" + "110" + Binary(5, 32) + "1110" + Binary(1, 32) + "1111"));

        Assert.True(table.HasOutOfBand);
        Assert.Equal(-1, table.ReadValue(ref bits));
        Assert.Equal(3, table.ReadValue(ref bits));
        Assert.Equal(-8, table.ReadValue(ref bits));
        Assert.Equal(5, table.ReadValue(ref bits));
        Assert.False(table.TryRead(ref bits, out _));
        Assert.Equal((5 * 512) + 32_768, work.Spent);
    }

    // B.3 gives the lengths 1, 1 and 2 the codes 0, 1 and 100, of which the last has no room in two bits, and the length 2
    // alone the code 00. PDFium takes either table: a shorter code is found first, and a missing one fails where it is read.
    // Lines of one value each, from 0 on, their prefix lengths in two bits.
    [Theory]
    [InlineData("01 0 01 0 10 0", "0 1 1 0", "0 1 1 0")]
    [InlineData("10 0 00 0 00 0", "00 00", "0 0")]
    public void A_table_whose_codes_overlap_or_are_missing_is_read(string lines, string coded, string values)
    {
        byte[] data = [0b0_000_001_0, 0, 0, 0, 0, 0, 0, 0, 3, .. Bytes(lines + "00 00")];
        var table = Jbig2HuffmanTable.Read(data, Work());
        var bits = new Jbig2BitReader(Bytes(coded));

        foreach (string value in values.Split(' '))
        {
            Assert.Equal(value, $"{table.ReadValue(ref bits)}");
        }
    }

    [Theory]
    [InlineData("00 00000000 00000000", "no line")]
    [InlineData("00 00000000 000000", "a cut header")]
    [InlineData("00 00000001 00000000 00", "a lowest value above the highest")]
    [InlineData("72 00000000 00000001 FFFF", "a range of 128 bits or more")]
    public void A_damaged_code_table_is_malformed(string hexadecimal, string damage)
    {
        byte[] data = Convert.FromHexString(hexadecimal.Replace(" ", "", StringComparison.Ordinal));

        Assert.True(Record.Exception(() => Jbig2HuffmanTable.Read(data, Work())) is MalformedFileException, damage);
    }

    [Fact]
    public void A_code_the_table_does_not_have_is_malformed()
    {
        // Lengths 2 and 2 leave the codes that begin with 1 without a line.
        Jbig2HuffmanTable table = Jbig2HuffmanTable.FromPrefixLengths([2, 2], Work());

        Assert.Throws<MalformedFileException>(() => Read(table, "11111111"));
        Assert.Equal(1, Read(table, "01"));
    }

    [Fact]
    public void A_code_longer_than_the_first_lookup_is_found()
    {
        // 1, 2, …, 11 and 11 again: the last code is eleven ones.
        Jbig2HuffmanTable table = Jbig2HuffmanTable.FromPrefixLengths([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 11], Work());

        Assert.Equal(11, Read(table, "11111111111"));
        Assert.Equal(10, Read(table, "11111111110"));
        Assert.Equal(8, Read(table, "111111110"));
    }

    [Theory]
    [InlineData(1, "10 111111", "the bits end inside a range")]
    [InlineData(1, "", "no bits are left")]
    [InlineData(4, "11111 11111111111111111111111111111111", "a value past 32 bits")]
    [InlineData(2, "111111", "the value is out of band")]
    public void A_value_that_cannot_be_read_is_malformed(int table, string bits, string damage) =>
        Assert.True(Record.Exception(() => Read(Jbig2HuffmanTable.Standard(table), bits)) is MalformedFileException, damage);

    private static int Read(Jbig2HuffmanTable table, string bits)
    {
        var reader = new Jbig2BitReader(Bytes(bits));
        return table.ReadValue(ref reader);
    }

    private static string Decode(byte[] coded)
    {
        var decoder = new Jbig2ArithmeticDecoder(coded);
        byte context = 0;
        var decisions = new byte[32];
        for (int i = 0; i < 256; i++)
        {
            decisions[i >> 3] |= (byte)(decoder.Decode(ref context) << (7 - (i & 7)));
        }

        return Convert.ToHexString(decisions);
    }
}
