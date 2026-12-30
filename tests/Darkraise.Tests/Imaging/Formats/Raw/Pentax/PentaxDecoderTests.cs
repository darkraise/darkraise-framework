using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Pentax;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Pentax;

public class PentaxDecoderTests
{
    // Two codes of one bit and of two, and a second one of two: values 0, 1, 2, in the order of the table and not of the codes.
    private const string Sound = "0007 000000000000000000000000 0800 0000 0C00 02 01 02";

    // Values 0, 1 and 2 have the codes 10, 0 and 11. The rows start 10 11 | 0 1: differences 0, 0, +2 ...
    [Fact]
    public void Differences_follow_the_sample_two_columns_or_two_rows_before()
    {
        RawHuffmanTable table = PentaxDecoder.ReadTable(Note(Sound));
        // Row 0: +3 (11 11), +2 (11 10), +1 (0 1), 0 (10). Row 1: -3 (11 00) and zeros. Row 2: +1, -1 (0 0), 0, 0.
        // 1111 1110 0110 1100 1010 1001 0010 1000
        byte[] stream = Hex("AA FE 6C A9 28");
        using IByteSource source = Source(stream);
        using RawFrame frame = Frame(4, 3);

        PentaxDecoder.Decode(source, new RawStream(1, 4, 12), table, frame, Context());

        Assert.Equal([3, 2, 4, 2], frame.Row(0).ToArray());
        Assert.Equal([65533, 0, 65533, 0], frame.Row(1).ToArray());
        Assert.Equal([4, 1, 4, 1], frame.Row(2).ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("0007 0000")]
    [InlineData("0007 000000000000000000000000 0800 0000 0C00 02 01")]
    // A code of no bits, one of thirteen, a gap and an overlap.
    [InlineData("0007 000000000000000000000000 0800 0000 0C00 00 01 02")]
    [InlineData("0007 000000000000000000000000 0800 0000 0C00 0D 01 02")]
    [InlineData("0007 000000000000000000000000 0800 0000 0E00 02 01 02")]
    [InlineData("0007 000000000000000000000000 0800 0000 0800 02 01 02")]
    // No code at all.
    [InlineData("0004 000000000000000000000000")]
    public void A_damaged_table_is_refused(string table) =>
        Assert.Throws<MalformedFileException>(() => PentaxDecoder.ReadTable(Note(table)));

    [Fact]
    public void A_file_without_a_note_has_no_table() =>
        Assert.Throws<MalformedFileException>(() => PentaxDecoder.ReadTable(null));

    // A big-endian note of one entry, 0x220 of type 7.
    private static MakerNote? Note(string table)
    {
        byte[] bytes = Hex(table);
        byte[] note =
        [
            .. "AOC\0MM"u8,
            .. Hex("0001 0220 0007"),
            .. Hex(bytes.Length.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)),
            .. Hex("00000018 00000000"),
            .. bytes,
        ];
        return MakerNote.Open(Source(note), 0, note.Length, 0, false, "Pentax", Context());
    }
}
