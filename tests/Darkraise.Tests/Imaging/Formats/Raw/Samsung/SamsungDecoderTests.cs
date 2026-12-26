using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Samsung;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Samsung;

// The rules the cameras' own files do not reach; those are in CompactCorpusTests.
public class SamsungDecoderTests
{
    // The first group's direction bit, in a row without a row above it.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_row_table_picture_does_not_start_from_a_row_above(int height)
    {
        byte[] file = RowTable(height, "1" + "00 00 00 00");

        Exception? failure = Record.Exception(() => DecodeRowTable(file, 16, height));

        Assert.IsType<MalformedFileException>(failure);
    }

    // From seven bits, eight groups of "one less" end below none, and ten of "one more" above sixteen.
    [Theory]
    [InlineData("10", 8)]
    [InlineData("01", 10)]
    public void A_length_outside_the_samples_is_refused(string change, int groups)
    {
        string bits = "";
        int length = 7;
        for (int group = 0; group < groups; group++)
        {
            length += change == "10" ? -1 : 1;
            bits += "0" + change + change + change + change + new string('0', 16 * Math.Clamp(length, 0, 16));
        }

        byte[] file = RowTable(1, bits);

        Assert.Throws<MalformedFileException>(() => DecodeRowTable(file, 16 * groups, 1));
        DecodeRowTable(file, 16 * (groups - 1), 1).Dispose();
    }

    // Lengths of 0: every sample is the one before it, and of the first group 128. A row need not be whole groups.
    [Fact]
    public void A_row_of_no_differences_is_128()
    {
        // The changes come first, then the new lengths; the second group keeps them.
        byte[] file = RowTable(1, "0 11111111 0000000000000000" + "0 00000000");

        using RawFrame frame = DecodeRowTable(file, 21, 1);

        Assert.All(frame.Row(0).ToArray(), sample => Assert.Equal(128, sample));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1_000_000)]
    public void A_row_table_outside_the_file_is_refused(long table)
    {
        using IByteSource source = Source(new byte[64]);
        using RawFrame frame = Frame(16, 2);

        Assert.Throws<MalformedFileException>(() =>
            SamsungRowTableDecoder.Decode(source, new RawStream(1, 60, 12), table, frame, Context())
        );
    }

    // Prediction 0 takes samples four columns to the left, 6 four to the right; the only group of a row has none there.
    [Theory]
    [InlineData("000")]
    [InlineData("110")]
    public void A_group_is_not_predicted_from_beside_the_picture(string prediction)
    {
        byte[] file = Groups(3, "1 1", $"0 {prediction} 1");
        using IByteSource source = Source(file);
        using RawFrame frame = Frame(16, 3);

        Assert.Throws<MalformedFileException>(() =>
            SamsungGroupDecoder.Decode(source, new RawStream(1, file.Length, 12), frame, Context())
        );
    }

    // Prediction 3 is the sample itself two rows up, and one column aside in the row above for green. Without a difference
    // everything stays the header's 77.
    [Fact]
    public void A_group_without_differences_repeats_the_first_value()
    {
        byte[] file = Groups(4, "1 1", "0 011 1");
        using IByteSource source = Source(file);
        using RawFrame frame = Frame(20, 4);

        SamsungGroupDecoder.Decode(source, new RawStream(1, file.Length, 12), frame, Context());

        // The last four columns are no group.
        for (int y = 0; y < 4; y++)
            Assert.Equal([.. Enumerable.Repeat((ushort)77, 16), 0, 0, 0, 0], frame.Row(y).ToArray());
    }

    // One bit a sample, all of them set, is a difference of -1. The group between states no lengths and so has none.
    [Fact]
    public void A_group_without_lengths_has_no_differences()
    {
        const string Lower = "1 0 11111111 0001000100010001 1111111111111111";
        byte[] file = Groups(1, $"{Lower} 1 1 {Lower}", "");
        using IByteSource source = Source(file);
        using RawFrame frame = Frame(48, 1);

        SamsungGroupDecoder.Decode(source, new RawStream(1, file.Length, 12), frame, Context());

        Assert.Equal([.. Enumerable.Repeat((ushort)76, 32), .. Enumerable.Repeat((ushort)75, 16)], frame.Row(0).ToArray());
    }

    [Fact]
    public void A_sample_past_its_bits_is_the_largest_they_hold()
    {
        byte[] file = Groups(1, "1 1", "");
        using IByteSource source = Source(file);
        using RawFrame frame = Frame(16, 1);

        SamsungGroupDecoder.Decode(source, new RawStream(1, file.Length, 6), frame, Context());

        Assert.All(frame.Row(0).ToArray(), sample => Assert.Equal(63, sample));
    }

    // The lossy form of 80 samples, no group with a difference: a step raises every sample by itself over the one before. It
    // starts at 0 and changes before every fourth group, by 2 up, by 2 down, or to a number of 12 bits.
    [Theory]
    [InlineData("10 11 11 11 11 01 11", new[] { 79, 81, 83, 85, 85 })]
    [InlineData("01 11 11 11 11 00 11", new[] { 75, 73, 71, 69, 67 })]
    [InlineData("11 000000000101 11 11 11 11 01 11", new[] { 82, 87, 92, 97, 100 })]
    public void The_steps_of_a_lossy_picture_go_by_two(string bits, int[] groups)
    {
        byte[] file = Groups(1, bits, "", options: 0);
        using IByteSource source = Source(file);
        using RawFrame frame = Frame(80, 1);

        SamsungGroupDecoder.Decode(source, new RawStream(1, file.Length, 12), frame, Context());

        int[] expected = [.. groups.SelectMany(value => Enumerable.Repeat(value, 16))];
        Assert.Equal(expected, frame.Row(0).ToArray().Select(sample => (int)sample));
    }

    // With this option one bit tells the prediction from the left, 0, from that from above, 1. Rows of 77 and 76, then one
    // predicted from both: green is the mean of the row above, the others are the samples two rows up.
    [Fact]
    public void A_group_may_choose_between_two_predictions()
    {
        const int LosslessOfTwo = 6;
        byte[] file =
        [
            .. Groups(1, "0 1", "", LosslessOfTwo),
            .. Aligned(Words("0 0 11111111 0001000100010001 " + "1111111111111111")),
            .. Aligned(Words("1 1")),
            .. Aligned(Words("0 1")),
        ];
        using IByteSource source = Source(file);
        using RawFrame frame = Frame(16, 4);

        SamsungGroupDecoder.Decode(source, new RawStream(1, file.Length, 12), frame, Context());

        Assert.All(frame.Row(0).ToArray(), sample => Assert.Equal(77, sample));
        Assert.All(frame.Row(1).ToArray(), sample => Assert.Equal(76, sample));
        ushort[] third = [.. Enumerable.Range(0, 16).Select(x => (ushort)((x & 1) == 0 ? 76 : 77))];
        Assert.Equal(third, frame.Row(2).ToArray());
        Assert.All(frame.Row(3).ToArray(), sample => Assert.Equal(77, sample));
    }

    [Fact]
    public void A_stream_without_its_header_is_refused()
    {
        using IByteSource source = Source(new byte[14]);
        using RawFrame frame = Frame(16, 1);

        Assert.Throws<MalformedFileException>(() =>
            SamsungGroupDecoder.Decode(source, new RawStream(1, 14, 12), frame, Context())
        );
    }

    private static RawFrame DecodeRowTable(byte[] file, int width, int height)
    {
        using IByteSource source = Source(file);
        RawFrame frame = Frame(width, height);
        try
        {
            long table = 4;
            long rows = table + 4 * height;
            SamsungRowTableDecoder.Decode(source, new RawStream(rows, file.Length, 12), table, frame, Context());
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    // Four bytes, the table, and one row that every entry points to.
    private static byte[] RowTable(int height, string bits) => [.. new byte[4], .. new byte[4 * height], .. Words(bits)];

    private const int Lossless = 4;

    // A byte, then a header with a first value of 77 and rows that start at multiples of 16 bytes: two of the first
    // form, the others of the second.
    private static byte[] Groups(int rows, string firstRows, string laterRows, byte options = Lossless)
    {
        List<byte> file = [0, .. new byte[9], options, 0, 0, 77, 0, 0, 0];
        for (int y = 0; y < rows; y++)
            file.AddRange(Aligned(Words(y < 2 ? firstRows : laterRows)));
        return [.. file];
    }

    private static byte[] Aligned(byte[] row) => [.. row, .. new byte[-row.Length & 15]];

    private static byte[] Words(string bits)
    {
        string plain = string.Concat(bits.Where(char.IsAsciiDigit));
        plain = plain.PadRight((plain.Length + 31) / 32 * 32, '0');
        byte[] words = new byte[plain.Length / 8];
        for (int i = 0; i < words.Length; i += 4)
            BinaryPrimitives.WriteUInt32LittleEndian(words.AsSpan(i), Convert.ToUInt32(plain.Substring(i * 8, 32), 2));
        return words;
    }
}
