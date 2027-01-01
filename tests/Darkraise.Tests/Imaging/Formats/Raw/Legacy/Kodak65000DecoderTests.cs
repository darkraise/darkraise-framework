using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Legacy;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Legacy;

public class Kodak65000DecoderTests
{
    // Eight lengths, 3 2 2 2 0 0 0 0, the first in the low half of a byte; then the differences 5, 3, 2 and -2 as 101, 11, 10
    // and 01 from the low end of 0xDD, whose word comes first.
    private const string Differences = "23 22 00 00 00DD 0000";

    // Twelve lengths of 1, then a word alone, since the block is an odd number of fours: every difference is 1. The second row
    // has twelve lengths of 2 and the difference 2; four of them do not fit the word any more.
    private const string OddFours = "11 11 11 11 11 11 0FFF 22 22 22 22 22 22 AAAA 00AA 0000";

    [Fact]
    public void Differences_come_from_the_low_end_of_two_words()
    {
        Assert.Equal(
            [
                [5, 3, 7, 1, 7, 1, 7, 1],
            ],
            Decode(Differences, 8, 1)
        );
    }

    [Fact]
    public void An_odd_number_of_four_samples_starts_with_a_word()
    {
        Assert.Equal(
            [
                [1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6],
                [2, 2, 4, 4, 6, 6, 8, 8, 10, 10, 12, 12],
            ],
            Decode(OddFours, 12, 2)
        );
    }

    [Theory]
    [InlineData(false, "F123 E456 1789 2ABC 3DEF 4001")]
    [InlineData(true, "23F1 56E4 8917 BC2A EF3D 0140")]
    public void A_length_over_12_marks_a_block_of_plain_samples(bool little, string words)
    {
        Assert.Equal(
            [
                [0xF13, 0xE24, 0x123, 0x456, 0x789, 0xABC, 0xDEF, 0x001],
            ],
            Decode(words, 8, 1, little: little)
        );
    }

    [Fact]
    public void The_samples_past_the_row_of_a_block_of_fours_are_dropped()
    {
        Assert.Equal(
            [
                [5, 3, 7, 1, 7],
            ],
            Decode(Differences, 5, 1)
        );
    }

    [Fact]
    public void A_sample_goes_through_the_table()
    {
        ushort[] table = [.. Enumerable.Range(0, 4096).Select(value => (ushort)(3 * value))];

        Assert.Equal(
            [
                [15, 9, 21, 3, 21, 3, 21, 3],
            ],
            Decode(Differences, 8, 1, table)
        );
    }

    // One bit of 0 is the difference -1.
    [Fact]
    public void A_sample_below_0_fails()
    {
        Assert.Throws<MalformedFileException>(() => Decode("01 00 00 00 0000 0000", 8, 1));
    }

    [Theory]
    [InlineData("23 22 00 00 00DD")]
    [InlineData("23 22")]
    [InlineData("11 11 11 11 11 11 0FFF")]
    public void A_stream_that_ends_early_fails(string bytes)
    {
        Assert.Throws<MalformedFileException>(() => Decode(bytes, bytes.StartsWith("11", StringComparison.Ordinal) ? 12 : 8, 2));
    }

    [Fact]
    public void A_stream_over_the_input_limit_is_refused()
    {
        var limits = Darkraise.Imaging.Codecs.DecodeLimits.Default with { MaxInputBytes = 7 };
        using RawFrame frame = Frame(8, 1);
        byte[] bytes = Hex(Differences);

        Assert.Throws<LimitExceededException>(() =>
            Kodak65000Decoder.Decode(
                Source(bytes),
                new RawStream(0, bytes.Length, 12),
                null,
                false,
                frame,
                Context(limits: limits)
            )
        );
    }

    private static int[][] Decode(string hex, int width, int height, ushort[]? table = null, bool little = false)
    {
        byte[] bytes = Hex(hex);
        using RawFrame frame = Frame(width, height);
        Kodak65000Decoder.Decode(Source(bytes), new RawStream(0, bytes.Length, 12), table, little, frame, Context());
        return [.. Enumerable.Range(0, height).Select(y => frame.Row(y).ToArray().Select(sample => (int)sample).ToArray())];
    }
}
