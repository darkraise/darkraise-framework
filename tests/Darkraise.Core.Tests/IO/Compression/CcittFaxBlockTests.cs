using Darkraise.IO.Compression;

namespace Darkraise.Tests.IO.Compression;

// How a block of fax lines ends, and lines that begin on byte boundaries, in data coded by hand from T.4's and T.6's
// tables. A row byte holds eight pixels, the first highest, black as 1.
public sealed class CcittFaxBlockTests
{
    private const string Eol = "000000000001";
    private const string White0 = "00110101";
    private const string White3 = "1000";
    private const string Black2 = "11";
    private const string Black8 = "000101";
    private const string Horizontal = "001";
    private const string V0 = "1";

    // White 3, black 2, white 3 against a white line (10 bits), and the same line against that one (3 bits).
    private const string ThreeTwoThree = Horizontal + White3 + Black2 + V0;
    private const string Same = V0 + V0 + V0;

    // One-dimensional: white 3, black 2, white 3 (10 bits), and black 8 (14 bits).
    private const string One = White3 + Black2 + White3;
    private const string Black = White0 + Black8;

    [Fact]
    public void Byte_aligned_Group_4_lines_each_begin_on_a_byte_boundary()
    {
        // The fill is ones, which would be read as codes of the line.
        string codes = ThreeTwoThree + "111111" + Same + "11111" + Same;
        CcittFaxDecoder aligned = Decoder(CcittFaxCoding.Group4, codes, byteAligned: true);
        CcittFaxDecoder plain = Decoder(CcittFaxCoding.Group4, ThreeTwoThree + "000000" + Same);

        AssertLine(aligned, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(aligned, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(aligned, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(plain, CcittFaxLine.Whole, 0b0001_1000);
        Assert.NotEqual(CcittFaxLine.Whole, plain.ReadLine(new byte[1]));
    }

    // The bits before the boundary are dropped before the line's EOL is looked for: ones there would be no fill.
    [Fact]
    public void Byte_aligned_Group_3_lines_each_begin_on_a_byte_boundary()
    {
        CcittFaxDecoder decoder = Decoder(
            CcittFaxCoding.Group3OneDimensional,
            Eol + White3 + Black2 + White3 + "11" + Eol + White0 + Black8 + "111111" + Eol + White3 + Black2 + White3,
            byteAligned: true
        );

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Whole, 0xFF);
        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
    }

    // The line stays damaged, as a reader that counts lines wants it.
    [Fact]
    public void An_end_of_block_after_the_last_Group_4_line_is_reported()
    {
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group4, ThreeTwoThree + Eol + Eol);

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        Assert.False(decoder.EndOfBlock);
        AssertLine(decoder, CcittFaxLine.Damaged, 0);
        Assert.True(decoder.EndOfBlock);
        Assert.Equal("a premature EOL at 0 of 8 pixels", decoder.Problem);

        decoder.Restart(Bits(ThreeTwoThree));
        Assert.False(decoder.EndOfBlock);
        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        Assert.False(decoder.EndOfBlock);
    }

    [Fact]
    public void Two_EOLs_after_the_last_Group_3_line_end_the_block()
    {
        CcittFaxDecoder decoder = Decoder(
            CcittFaxCoding.Group3OneDimensional,
            Eol + White3 + Black2 + White3 + Eol + Eol + Eol + Eol + Eol + Eol
        );

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        Assert.False(decoder.EndOfBlock);
        Assert.Equal(CcittFaxLine.Damaged, decoder.ReadLine(new byte[1]));
        Assert.True(decoder.EndOfBlock);
    }

    [Theory]
    [InlineData(true, Horizontal + White3 + Black2 + Eol + Eol)]
    [InlineData(false, Eol + White3 + Black2 + Eol + Eol)]
    public void An_EOL_inside_a_line_does_not_end_the_block(bool group4, string codes)
    {
        CcittFaxDecoder decoder = Decoder(group4 ? CcittFaxCoding.Group4 : CcittFaxCoding.Group3OneDimensional, codes);

        AssertLine(decoder, CcittFaxLine.Damaged, 0b0001_1000);
        Assert.False(decoder.EndOfBlock);
    }

    [Theory]
    [InlineData("the end of block and the fill of its last byte", ThreeTwoThree + Eol + Eol, "10101010", 5)]
    [InlineData("no end of block, the fill alone", ThreeTwoThree, "10101010", 2)]
    [InlineData("one EOL, which ends nothing", ThreeTwoThree + Eol, "10101010", 2)]
    [InlineData("lines that end with a byte", ThreeTwoThree + Same + Same, "10101010", 2)]
    [InlineData("nothing behind the block", ThreeTwoThree + Eol + Eol, "", 5)]
    [InlineData("an end of block cut short", ThreeTwoThree + "00000000000100", "", 2)]
    public void A_finished_block_ends_on_a_byte_boundary(string what, string block, string next, int bytes)
    {
        byte[] data = [.. Bits(block), .. Bits(next)];
        var decoder = new CcittFaxDecoder(data, new CcittFaxOptions(CcittFaxCoding.Group4), 8);
        for (int line = block.StartsWith(ThreeTwoThree + Same, StringComparison.Ordinal) ? 3 : 1; line > 0; line--)
        {
            AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        }

        Assert.True(decoder.FinishBlock() == bytes, $"{what}: {decoder.FinishBlock()}");
    }

    [Fact]
    public void A_block_whose_end_a_line_met_is_finished_after_it()
    {
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group4, ThreeTwoThree + Eol + Eol + "000000" + "11111111");

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Damaged, 0);

        Assert.True(decoder.EndOfBlock);
        Assert.Equal(5, decoder.FinishBlock());
    }

    [Fact]
    public void A_block_after_a_block_is_read_from_where_the_first_ended()
    {
        ReadOnlyMemory<byte> data = Bits(ThreeTwoThree + Eol + Eol + "000000" + Horizontal + White0 + Black8);
        var decoder = new CcittFaxDecoder(data, new CcittFaxOptions(CcittFaxCoding.Group4), 8);

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        decoder.Restart(data[decoder.FinishBlock()..]);
        AssertLine(decoder, CcittFaxLine.Whole, 0xFF);
        Assert.Equal(3, decoder.FinishBlock());
    }

    // The reader pads the end of the data with zeros to look for whole codes; they are not bytes of the block.
    [Fact]
    public void Bits_made_up_past_the_end_are_not_counted()
    {
        foreach (string codes in (string[])[V0, Horizontal + White0 + Black8, ThreeTwoThree])
        {
            CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group4, codes);
            Assert.Equal(CcittFaxLine.Whole, decoder.ReadLine(new byte[1]));

            Assert.Equal((codes.Length + 7) / 8, decoder.FinishBlock());
        }
    }

    // The last byte's fill and the zeros made up behind it are no EOL: the data ends without one. CcittFaxCoding by its
    // values, the two-dimensional data with the bit that says its line is coded on its own.
    [Theory]
    [InlineData(0, "00000000")]
    [InlineData(1, "00000000")]
    [InlineData(2, "10000000")]
    [InlineData(3, "00000000")]
    [InlineData(3, "0000000000")]
    public void Fill_at_the_end_of_the_data_is_no_end_of_block(int coding, string codes)
    {
        byte[] data = Bits(codes);
        var decoder = new CcittFaxDecoder(data, new CcittFaxOptions((CcittFaxCoding)coding), 1);

        AssertLine(decoder, CcittFaxLine.Damaged, 0);

        Assert.Equal(data.Length > 1, decoder.EndOfBlock);
        Assert.InRange(decoder.FinishBlock(), 0, data.Length);
    }

    // White 3, black 2 and white 3, then the change at the line's end, which the line below looks at.
    [Fact]
    public void A_line_holds_no_more_runs_than_the_caller_allows()
    {
        byte[] data = Bits(ThreeTwoThree + Same);
        var options = new CcittFaxOptions(CcittFaxCoding.Group4);
        var enough = new CcittFaxDecoder(data, options, 8, maxRuns: 6);
        var few = new CcittFaxDecoder(data, options, 8, maxRuns: 2);

        AssertLine(enough, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(enough, CcittFaxLine.Whole, 0b0001_1000);
        Assert.Equal(CcittFaxLine.Damaged, few.ReadLine(new byte[1]));
        Assert.Equal("more than 2 runs in a line", few.Problem);
    }

    [Fact]
    public void A_block_without_lines_takes_no_bytes()
    {
        Assert.Equal(0, Decoder(CcittFaxCoding.Group4, "").FinishBlock());
        Assert.Equal(0, Decoder(CcittFaxCoding.Group4, ThreeTwoThree).FinishBlock());
        Assert.Equal(3, Decoder(CcittFaxCoding.Group4, Eol + Eol + ThreeTwoThree).FinishBlock());
    }

    // Three lines each: 1 before a line's codes says that they are one-dimensional. Left out is a first line without an EOL
    // before EOLs that end on the boundary, which CcittFaxOptions says the data alone does not tell.
    [Theory]
    [InlineData("each EOL ends on the boundary", false, "0000" + Eol + One + "00" + Eol + Black + "000000" + Eol + One)]
    [InlineData("each EOL ends on the boundary", true, "0000" + Eol + "1" + One + "0" + Eol + "0" + Same + Eol + "1" + Black)]
    [InlineData("each EOL begins on the boundary", true, Eol + "1" + One + "0" + Eol + "0" + Same + Eol + "1" + Black)]
    [InlineData("no EOL", false, One + "000000" + Black + "00" + One)]
    [InlineData("no EOL", true, "1" + One + "00000" + "0" + Same + "0000" + "1" + Black)]
    [InlineData(
        "no EOL before the first line, the next begins on the boundary",
        false,
        One + "000000" + Eol + Black + "000000" + Eol + One
    )]
    [InlineData(
        "no EOL before the first line, the next begins on the boundary",
        true,
        "1" + One + "00000" + Eol + "0" + Same + Eol + "1" + Black
    )]
    public void Byte_aligned_Group_3_lines_are_read_in_the_layouts_the_data_tells_apart(
        string what,
        bool twoDimensional,
        string codes
    )
    {
        CcittFaxCoding coding = twoDimensional ? CcittFaxCoding.Group3TwoDimensional : CcittFaxCoding.Group3OneDimensional;
        CcittFaxDecoder decoder = Decoder(coding, codes, byteAligned: true);
        byte[] expected = twoDimensional ? [0b0001_1000, 0b0001_1000, 0xFF] : [0b0001_1000, 0xFF, 0b0001_1000];

        foreach (byte pixels in expected)
        {
            byte[] row = [0x5A];
            Assert.True(
                decoder.ReadLine(row) == CcittFaxLine.Whole && row[0] == pixels,
                $"{what}: {row[0]:X2}, {decoder.Problem}"
            );
        }
    }

    // One-dimensional lines whose EOLs end on the boundary, the first line without one. The bytes 00 01, such an EOL, tell
    // the layout when they are put before the data; before data that begins with one they end the block.
    [Fact]
    public void An_EOL_put_before_the_data_tells_the_layout_only_where_there_is_none()
    {
        const string prefix = "0000" + Eol;
        const string lines = One + "00" + Eol + Black + "00" + "0000" + Eol + One;

        CcittFaxDecoder plain = Decoder(CcittFaxCoding.Group3OneDimensional, lines, byteAligned: true);
        AssertLine(plain, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(plain, CcittFaxLine.Damaged, 0);

        CcittFaxDecoder once = Decoder(CcittFaxCoding.Group3OneDimensional, prefix + lines, byteAligned: true);
        AssertLine(once, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(once, CcittFaxLine.Whole, 0xFF);
        AssertLine(once, CcittFaxLine.Whole, 0b0001_1000);

        CcittFaxDecoder twice = Decoder(CcittFaxCoding.Group3OneDimensional, prefix + prefix + lines, byteAligned: true);
        AssertLine(twice, CcittFaxLine.Damaged, 0);
        Assert.True(twice.EndOfBlock);
    }

    // The lines 1C 54 00 end in seven bits of fill, so 54 00 1C holds thirteen zeros and a one, as an EOL after fill does.
    // PDFium and poppler read these rows.
    [Fact]
    public void Fill_and_codes_that_look_like_an_EOL_are_not_one()
    {
        var options = new CcittFaxOptions(CcittFaxCoding.Group3OneDimensional, ByteAligned: true);
        const string white20 = "0001000";
        var decoder = new CcittFaxDecoder(Bits(Eol + white20), options, 20);
        Assert.Equal("000000", Rows(decoder, 20, 1));

        // The block before had EOLs, which says nothing about this one.
        decoder.Restart(Convert.FromHexString("1FAC1FA9001FA9001C54001C54001C5400706070"));

        Assert.Equal("600000 600010 600010 7F8000 7F8000 7F8000 3FFFE0", Rows(decoder, 20, 7));
    }

    // The line above looks for a longer code than the data has left, and the bits made up for it are not the last line's
    // fill. PDFium and poppler read these rows.
    [Theory]
    [InlineData(true, "26A8BFF8", 7, "98 98")]
    [InlineData(true, "30A01247E0", 25, "10000000 0000C000 0000C000")]
    [InlineData(true, "2F9A66111C30B113A6F0", 35, "30062FFFE0 3800000060 3800000060")]
    [InlineData(false, "B3B3", 9, "0F80 0F80")]
    public void The_last_byte_aligned_line_begins_on_its_boundary(bool group4, string data, int width, string rows)
    {
        CcittFaxCoding coding = group4 ? CcittFaxCoding.Group4 : CcittFaxCoding.Group3OneDimensional;
        var decoder = new CcittFaxDecoder(Convert.FromHexString(data), new CcittFaxOptions(coding, ByteAligned: true), width);

        Assert.Equal(rows, Rows(decoder, width, rows.Split(' ').Length));
        if (group4)
            Assert.Equal(data.Length / 2, decoder.FinishBlock());

        // Nor are those bits another line.
        Assert.Equal(CcittFaxLine.Damaged, decoder.ReadLine(new byte[(width + 7) / 8]));
        Assert.Equal("the data ends at x 0", decoder.Problem);
        Assert.Equal(CcittFaxLine.PastEnd, decoder.ReadLine(new byte[(width + 7) / 8]));
    }

    [Theory]
    [InlineData(One + "000000" + Eol + Eol)]
    [InlineData("0000" + Eol + One + "00" + Eol + Eol)]
    public void Two_EOLs_end_a_byte_aligned_Group_3_block(string codes)
    {
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group3OneDimensional, codes, byteAligned: true);

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Damaged, 0);
        Assert.True(decoder.EndOfBlock);
    }

    // Data whose EOLs are missing is read again from its start, which this is not.
    [Fact]
    public void Zeros_after_the_last_byte_aligned_Group_3_line_are_no_line()
    {
        CcittFaxDecoder decoder = Decoder(
            CcittFaxCoding.Group3OneDimensional,
            Eol + One + "00" + "00000000" + "00000000",
            byteAligned: true
        );

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Damaged, 0);
        AssertLine(decoder, CcittFaxLine.PastEnd, 0);
    }

    // The rows in hexadecimal. Each must be whole.
    private static string Rows(CcittFaxDecoder decoder, int width, int count)
    {
        var rows = new string[count];
        for (int i = 0; i < count; i++)
        {
            var row = new byte[(width + 7) / 8];
            CcittFaxLine line = decoder.ReadLine(row);
            rows[i] = line == CcittFaxLine.Whole ? Convert.ToHexString(row) : $"{line}: {decoder.Problem}";
        }

        return string.Join(' ', rows);
    }

    private static CcittFaxDecoder Decoder(CcittFaxCoding coding, string codes, bool byteAligned = false) =>
        new(Bits(codes), new CcittFaxOptions(coding, byteAligned), 8);

    private static void AssertLine(CcittFaxDecoder decoder, CcittFaxLine expected, byte pixels)
    {
        byte[] row = [0x5A];
        Assert.Equal(expected, decoder.ReadLine(row));
        Assert.Equal(pixels, row[0]);
    }

    // The codes first bit highest, the last byte padded with zeros.
    private static byte[] Bits(string codes)
    {
        var bytes = new byte[(codes.Length + 7) / 8];
        for (int i = 0; i < codes.Length; i++)
        {
            if (codes[i] == '1')
                bytes[i >> 3] |= (byte)(0x80 >> (i & 7));
        }

        return bytes;
    }
}
