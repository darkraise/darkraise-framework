using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// libaom's sequence_header_changed rule (obu.c read_sequence_header_obu, decodeframe.c read_uncompressed_header): a
// sequence header that differs from the one in force starts a new coded video sequence, whose first frame must be a
// key frame and not show_existing_frame; that key frame empties the reference slots. The streams are av1-streams cases
// with another case's sequence header spliced in front of one of their frame headers.
[Trait("Category", "Conformance")]
public sealed class Av1SequenceChangeTests
{
    [Theory]
    [InlineData("sequence-444-d8", true)]
    [InlineData("sequence-420-d10", true)]
    [InlineData("sequence-444-d8", false)]
    [InlineData("sequence-420-d10", false)]
    public void A_changed_header_before_a_frame_that_is_not_a_key_frame_is_malformed(string other, bool showExisting)
    {
        List<byte[]> units = Units("compose-hidden-show-existing");
        (int unit, int at) = FirstFrameHeader(units, showExisting);
        byte[] header = SequenceHeaderObu(Units(other)[0]);
        units[unit] = [.. units[unit].AsSpan(0, at), .. header, .. units[unit].AsSpan(at)];
        string expected = showExisting ? "starts with a show_existing_frame" : "changed without a key frame";

        var decoder = new Av1Decoder();
        MalformedFileException decoded = Assert.Throws<MalformedFileException>(() =>
        {
            foreach (byte[] u in units)
                decoder.Decode(u, 0, u.Length, CancellationToken.None);
        });
        Assert.Contains(expected, decoded.Message, StringComparison.Ordinal);

        var reader = new Av1Decoder();
        MalformedFileException identified = Assert.Throws<MalformedFileException>(() =>
        {
            foreach (byte[] u in units)
                reader.ReadFirstShown(u);
        });
        Assert.Contains(expected, identified.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_header_again_changes_nothing()
    {
        List<byte[]> units = Units("compose-hidden-show-existing");
        (int unit, int at) = FirstFrameHeader(units, showExisting: true);
        byte[] header = SequenceHeaderObu(units[0]);
        units[unit] = [.. units[unit].AsSpan(0, at), .. header, .. units[unit].AsSpan(at)];

        var decoder = new Av1Decoder();
        int shown = units.Sum(u => decoder.Decode(u, 0, u.Length, CancellationToken.None).Count);
        Assert.Equal(4, shown);
    }

    [Fact]
    public void A_key_frame_after_a_changed_header_decodes_under_the_new_sequence()
    {
        var decoder = new Av1Decoder();
        var shown = new List<Av1DecodedFrame>();
        foreach (byte[] u in Units("sequence-420-d8").Concat(Units("sequence-444-d10")))
            shown.AddRange(decoder.Decode(u, 0, u.Length, CancellationToken.None));

        var alone = new Av1Decoder();
        var expected = new List<Av1DecodedFrame>();
        foreach (byte[] u in Units("sequence-444-d10"))
            expected.AddRange(alone.Decode(u, 0, u.Length, CancellationToken.None));

        Assert.Equal(6, shown.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Av1Picture picture = shown[3 + i].Picture;
            Assert.Equal(Av1ChromaLayout.Y444, picture.Layout);
            Assert.Equal(10, shown[3 + i].Sequence.BitDepth);
            Assert.Equal(expected[i].Picture.Y.Samples, picture.Y.Samples);
            Assert.Equal(expected[i].Picture.U!.Samples, picture.U!.Samples);
            Assert.Equal(expected[i].Picture.V!.Samples, picture.V!.Samples);
        }
    }

    private static List<byte[]> Units(string id)
    {
        using var corpus = AvifCorpus.Load("av1-streams");
        JsonElement row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        byte[] file = File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
        if (file.AsSpan().StartsWith("version https://git-lfs"u8))
            Assert.Fail($"av1-streams/{id} is not fetched from Git LFS");
        return IvfFile.Units(file);
    }

    // libaom compares the colour values, not color_description_present_flag: a description of 2/2/2 is no change.
    [Fact]
    public void An_unspecified_colour_description_is_the_same_as_none()
    {
        byte[] obu = SequenceHeaderObu(Units("sequence-420-d8")[0]);
        Obu header = ObuReader.Read(obu, 0);
        SequenceHeader Read() => SequenceHeaderReader.Read(obu.AsSpan(header.PayloadOffset, header.PayloadLength));
        SequenceHeader absent = Read();
        SequenceHeader present = Read();
        (absent.ColorDescriptionPresent, absent.ColorPrimaries, absent.TransferCharacteristics, absent.MatrixCoefficients) = (
            false,
            2,
            2,
            2
        );
        (present.ColorDescriptionPresent, present.ColorPrimaries, present.TransferCharacteristics, present.MatrixCoefficients) = (
            true,
            2,
            2,
            2
        );

        Assert.True(absent.ConsistentWith(present));
        present.MatrixCoefficients = 1;
        Assert.False(absent.ConsistentWith(present));
    }

    private static byte[] SequenceHeaderObu(byte[] unit)
    {
        for (int at = 0; at < unit.Length; )
        {
            Obu obu = ObuReader.Read(unit, at);
            if (obu.Type == ObuType.SequenceHeader)
                return unit.AsSpan(at, obu.End - at).ToArray();
            at = obu.End;
        }

        throw new InvalidOperationException("The unit holds no sequence header.");
    }

    // The first frame header that is show_existing_frame, or else the first intra-only frame: its unit and offset.
    private static (int Unit, int At) FirstFrameHeader(List<byte[]> units, bool showExisting)
    {
        for (int u = 0; u < units.Count; u++)
        {
            byte[] unit = units[u];
            for (int at = 0; at < unit.Length; )
            {
                Obu obu = ObuReader.Read(unit, at);
                if (obu.Type is ObuType.FrameHeader or ObuType.Frame)
                {
                    byte first = unit[obu.PayloadOffset];
                    bool existing = (first & 0x80) != 0;
                    int frameType = (first >> 5) & 3;
                    if (showExisting ? existing : !existing && frameType == FrameType.IntraOnly)
                        return (u, at);
                }

                at = obu.End;
            }
        }

        throw new InvalidOperationException("No frame header of the kind asked for.");
    }
}
