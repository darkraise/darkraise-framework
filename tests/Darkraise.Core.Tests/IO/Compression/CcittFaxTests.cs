using Darkraise.IO.Compression;

namespace Darkraise.Tests.IO.Compression;

// libtiff's fax decoding on lines coded by hand from T.4's and T.6's code tables, 8 pixels wide unless a test says
// otherwise. A row byte holds its pixels first pixel highest, black as 1.
public sealed class CcittFaxTests
{
    private const string Eol = "000000000001";
    private const string White0 = "00110101";
    private const string White3 = "1000";
    private const string Black2 = "11";
    private const string Black8 = "000101";
    private const string Pass = "0001";
    private const string Horizontal = "001";
    private const string V0 = "1";
    private const string VR1 = "011";
    private const string Uncompressed = "0000001";

    // White 3, black 2, white 3 against an all-white line above; then the same line, coded against it.
    private const string ThreeTwoThree = Horizontal + White3 + Black2 + V0;
    private const string Same = V0 + V0 + V0;

    [Fact]
    public void Modified_Huffman_lines_each_end_on_a_byte_boundary()
    {
        CcittFaxDecoder decoder = Decoder(
            CcittFaxCoding.ModifiedHuffman,
            White3 + Black2 + White3 + "000000" + White0 + Black8 + "00"
        );

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Whole, 0xFF);
    }

    [Fact]
    public void Group_3_one_dimensional_lines_follow_their_EOLs_fill_bits_included()
    {
        CcittFaxDecoder decoder = Decoder(
            CcittFaxCoding.Group3OneDimensional,
            Eol + White3 + Black2 + White3 + "0000" + Eol + White0 + Black8
        );

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Whole, 0xFF);
    }

    [Fact]
    public void Group_3_two_dimensional_lines_say_after_their_EOL_how_each_is_coded()
    {
        CcittFaxDecoder decoder = Decoder(
            CcittFaxCoding.Group3TwoDimensional,
            Eol + "1" + White3 + Black2 + White3 + Eol + "0" + Same + Eol + "0" + Horizontal + White0 + Black8
        );

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Whole, 0xFF);
    }

    [Fact]
    public void Group_4_lines_are_coded_against_the_line_above_in_every_mode()
    {
        // Then white 4, black 2, white 2 (the changes one to the right of the line above's), and a white line that
        // passes the black run above.
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group4, ThreeTwoThree + Same + VR1 + VR1 + V0 + Pass + V0 + Eol + Eol);

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Whole, 0b0000_1100);
        AssertLine(decoder, CcittFaxLine.Whole, 0);
    }

    [Fact]
    public void Runs_past_2560_pixels_take_the_extended_make_up_codes()
    {
        // Black 2700: the 2560 make-up, the 128 make-up and the terminating 12.
        var decoder = new CcittFaxDecoder(
            Bits(Eol + White0 + "000000011111" + "000011001000" + "0000111"),
            new CcittFaxOptions(CcittFaxCoding.Group3OneDimensional),
            2700
        );
        var row = new byte[338];

        Assert.Equal(CcittFaxLine.Whole, decoder.ReadLine(row));
        Assert.Equal([.. Enumerable.Repeat((byte)0xFF, 337), 0xF0], row);
    }

    [Fact]
    public void A_bad_code_damages_its_line_and_decoding_resumes_at_the_next_EOL()
    {
        // Eight zeros and a one start no black code.
        CcittFaxDecoder decoder = Decoder(
            CcittFaxCoding.Group3OneDimensional,
            Eol + White3 + "000000001" + Eol + White0 + Black8
        );

        AssertLine(decoder, CcittFaxLine.Damaged, 0);
        Assert.Equal("a bad code word at x 3", decoder.Problem);
        AssertLine(decoder, CcittFaxLine.Whole, 0xFF);
        Assert.Null(decoder.Problem);
    }

    [Fact]
    public void An_uncompressed_mode_code_ends_its_line_as_damage()
    {
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group4, Uncompressed + ThreeTwoThree);

        AssertLine(decoder, CcittFaxLine.Damaged, 0);
        Assert.Equal("uncompressed data, which is not supported, at x 0", decoder.Problem);
        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
    }

    [Fact]
    public void After_a_premature_end_every_later_line_is_zero_samples()
    {
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group4, ThreeTwoThree);
        byte[] row = [0xAA];

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        Assert.Equal(CcittFaxLine.Damaged, decoder.ReadLine(row));
        Assert.Equal("a premature EOL at 0 of 8 pixels", decoder.Problem);
        row[0] = 0xAA;
        Assert.Equal(CcittFaxLine.PastEnd, decoder.ReadLine(row));
        Assert.Equal((byte[])[0], row);
        Assert.Null(decoder.Problem);
    }

    [Fact]
    public void The_line_after_the_data_of_a_byte_aligned_segment_is_damaged_then_lines_are_past_its_end()
    {
        // Fourteen bits of codes in two bytes: the line's byte alignment drops the other two bits of the last.
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.ModifiedHuffman, White0 + Black8);

        AssertLine(decoder, CcittFaxLine.Whole, 0xFF);
        AssertLine(decoder, CcittFaxLine.Damaged, 0);
        Assert.Equal("the data ends at x 0", decoder.Problem);
        AssertLine(decoder, CcittFaxLine.PastEnd, 0);
    }

    [Fact]
    public void Group_3_data_without_EOLs_is_decoded_again_from_its_start_without_them()
    {
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group3OneDimensional, White3 + Black2 + White3 + White0 + Black8);

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Whole, 0xFF);
    }

    [Fact]
    public void EOLs_found_missing_after_the_first_line_send_the_data_back_to_its_start_for_the_lines_from_there()
    {
        // The second line's EOL is missing: its search ends with the data, and the data is decoded again from its
        // first EOL, which, read as a code, ends the second line at once.
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group3OneDimensional, Eol + White3 + Black2 + White3 + White0 + Black8);

        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);
        AssertLine(decoder, CcittFaxLine.Damaged, 0);
        Assert.Equal("a premature EOL at 0 of 8 pixels", decoder.Problem);
    }

    [Fact]
    public void Restart_keeps_the_EOLs_found_missing_for_the_next_segment()
    {
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group3OneDimensional, White3 + Black2 + White3);
        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);

        byte[] withEol = Bits(Eol + White0 + Black8);
        decoder.Restart(withEol);
        AssertLine(decoder, CcittFaxLine.Damaged, 0);

        AssertLine(
            new CcittFaxDecoder(withEol, new CcittFaxOptions(CcittFaxCoding.Group3OneDimensional), 8),
            CcittFaxLine.Whole,
            0xFF
        );
    }

    [Fact]
    public void Restart_begins_the_line_above_white_again()
    {
        CcittFaxDecoder decoder = Decoder(CcittFaxCoding.Group4, ThreeTwoThree);
        AssertLine(decoder, CcittFaxLine.Whole, 0b0001_1000);

        // V0 alone ends a line only when the line above is white.
        decoder.Restart(Bits(V0));
        AssertLine(decoder, CcittFaxLine.Whole, 0);
    }

    [Fact]
    public void A_row_shorter_than_a_line_is_refused()
    {
        var decoder = new CcittFaxDecoder(Bits(White0), new CcittFaxOptions(CcittFaxCoding.ModifiedHuffman), 9);

        Assert.Throws<ArgumentOutOfRangeException>(() => decoder.ReadLine(new byte[1]));
    }

    private static CcittFaxDecoder Decoder(CcittFaxCoding coding, string codes) =>
        new(Bits(codes), new CcittFaxOptions(coding), 8);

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
