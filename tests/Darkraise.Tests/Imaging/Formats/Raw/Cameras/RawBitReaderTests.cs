using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Cameras;

public class RawBitReaderTests
{
    // The example in dcraw's comment on its decoder tables, and one stream of its thirteen codes.
    private static readonly byte[] s_example = Hex("00010402030102000000000000000000 04030506020701080900 0A0BFF");
    private static readonly byte[] s_codes = Hex("1397379DF7DFBF8064");

    [Fact]
    public void Bytes_come_highest_bit_first_and_the_position_is_the_next_bits_byte()
    {
        using RawBitReader reader = Open(Hex("A53CF00F 12345678 9A"), RawBitOrder.Bytes);

        Assert.Equal((0x5u, 0L), (reader.Bits(3), reader.Position));
        Assert.Equal((0x5u, 1L), (reader.Bits(5), reader.Position));
        Assert.Equal((0xF3u, 2L), (reader.Bits(10), reader.Position));
        Assert.Equal((0x300F12u, 5L), (reader.Bits(22), reader.Position));
        Assert.Equal((0u, 5L), (reader.Bits(0), reader.Position));
        Assert.Equal((0x68ACF1u, 8L), (reader.Bits(25), reader.Position));
    }

    [Theory]
    [InlineData(false, 0x04u, 0x030201u, 0x08070605u)]
    [InlineData(true, 0x01u, 0x020304u, 0x05060708u)]
    public void A_word_is_taken_when_its_first_bit_is_asked_for(bool isBigEndian, uint first, uint rest, uint second)
    {
        using RawBitReader reader = Open(
            Hex("01020304 05060708"),
            isBigEndian ? RawBitOrder.BigEndianWords : RawBitOrder.LittleEndianWords
        );

        Assert.Equal(0, reader.Position);
        Assert.Equal((first, 4L), (reader.Bits(8), reader.Position));
        Assert.Equal((rest, 4L), (reader.Bits(24), reader.Position));
        Assert.Equal((second >> 16, 8L), (reader.Bits(16), reader.Position));
        Assert.Equal((second & 0xFFFF, 8L), (reader.Bits(16), reader.Position));
    }

    // Samsung's third form finds its next row from the place its last word ends at.
    [Fact]
    public void After_a_partly_used_word_reading_goes_on_behind_it()
    {
        using RawBitReader reader = Open(Hex("01020304 05060708 090A0B0C 0D"), RawBitOrder.LittleEndianWords);

        reader.Bits(20);
        reader.Bits(20);
        reader.AlignAndSkip(1);

        Assert.Equal(9, reader.Position);
        Assert.Equal((0x0D0C0B0Au, 13L), (reader.Bits(16) << 16 | reader.Bits(16), reader.Position));
    }

    [Fact]
    public void Aligning_drops_the_rest_of_a_byte_and_then_whole_bytes()
    {
        using RawBitReader reader = Open(Hex("FF00 FF11 2233"), RawBitOrder.Bytes);

        reader.AlignAndSkip(1);
        Assert.Equal((0u, 1L), (reader.Bits(3), reader.Position));
        reader.AlignAndSkip(0);
        Assert.Equal(0xFFu, reader.Bits(8));
        reader.AlignAndSkip(0);
        Assert.Equal((0x11u, 4L), (reader.Bits(8), reader.Position));
        reader.AlignAndSkip(100);
        Assert.Equal(6, reader.Position);
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.AlignAndSkip(-1));
    }

    [Fact]
    public void A_zero_after_FF_is_no_data_in_a_JPEG_stream()
    {
        using RawBitReader reader = Open(Hex("FF00 12 FF00 FF00 34 56 78 9A BC DE FF00 F0"), RawBitOrder.Bytes, isJpeg: true);

        Assert.Equal((0xFu, 0L), (reader.Bits(4), reader.Position));
        Assert.Equal((0xF1u, 2L), (reader.Bits(8), reader.Position));
        Assert.Equal((0x2FFu, 5L), (reader.Bits(12), reader.Position));
        Assert.Equal((0xFFu, 7L), (reader.Bits(8), reader.Position));
        Assert.Equal((0x345678u, 10L), (reader.Bits(24), reader.Position));
        Assert.Equal((0x9ABCDEu, 13L), (reader.Bits(24), reader.Position));
        Assert.Equal((0xFFFu, 15L), (reader.Bits(12), reader.Position));
    }

    [Fact]
    public void A_marker_ends_a_JPEG_stream_as_the_ranges_end_does()
    {
        using RawBitReader reader = Open(Hex("12 FFD0 34 56 78 9A BC DE F0"), RawBitOrder.Bytes, isJpeg: true);

        Assert.Equal((0x1200u, 1L), (reader.Bits(16), reader.Position));
        reader.AlignAndSkip(2);
        Assert.Equal((0x3456u, 5L), (reader.Bits(16), reader.Position));
        for (int i = 0; i < 5; i++)
            reader.Bits(8);

        AssertZeros(reader, RawBitReader.Overrun);
    }

    [Theory]
    [InlineData(false, 8)]
    [InlineData(false, 11)]
    [InlineData(true, 8)]
    [InlineData(true, 11)]
    public void Past_the_range_come_sixteen_zero_bytes_and_then_a_failure(bool isWords, int length)
    {
        byte[] file = [.. Enumerable.Repeat((byte)0xFF, 64)];
        using RawBitReader reader = new(
            Source(file),
            3,
            length,
            isWords ? RawBitOrder.LittleEndianWords : RawBitOrder.Bytes,
            false,
            Context()
        );

        int ones = 0;
        for (int i = 0; i < (length + 3) / 4 * 4; i++)
            ones += int.PopCount((int)reader.Bits(8));
        Assert.Equal(length * 8, ones);
        Assert.Equal(3 + length, reader.Position);

        // A word cut by the end has taken some of the zeros, and is not given in part.
        int given = (length + 3) / 4 * 4 - length;
        AssertZeros(reader, isWords ? (RawBitReader.Overrun - given) / 4 * 4 : RawBitReader.Overrun - given);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Any_mix_of_lengths_reads_the_same_bits_over_the_ends_of_windows(int order)
    {
        const int Start = 5;
        byte[] file = Noise(3 * RawBitReader.WindowBytes + 21, order);
        byte[] stream = file[Start..^4];
        if (order == (int)RawBitOrder.LittleEndianWords)
        {
            for (int i = 0; i < stream.Length; i += 4)
                stream.AsSpan(i, 4).Reverse();
        }

        var random = new Random(7);
        using RawBitReader reader = new(Source(file), Start, stream.Length, (RawBitOrder)order, false, Context());
        for (long at = 0; at + 25 <= stream.Length * 8L; )
        {
            int count = random.Next(26);
            uint expected = 0;
            for (int i = 0; i < count; i++, at++)
                expected = expected << 1 | (uint)(stream[at / 8] >> (int)(7 - at % 8) & 1);
            Assert.Equal(expected, reader.Bits(count));

            long taken = order == (int)RawBitOrder.Bytes ? at / 8 : (at + 31) / 32 * 4;
            Assert.Equal(Start + taken, reader.Position);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(1000)]
    public void A_JPEG_stream_reads_the_same_bytes_wherever_its_FFs_lie(int distance)
    {
        byte[] data = Noise(2 * RawBitReader.WindowBytes, distance);
        for (int i = 0; i < data.Length; i += distance)
            data[i] = 0xFF;
        byte[] file = [.. data.SelectMany(value => value == 0xFF ? (byte[])[0xFF, 0] : [value])];

        using RawBitReader reader = Open(file, RawBitOrder.Bytes, isJpeg: true);
        long position = 0;
        foreach (byte value in data)
        {
            Assert.Equal(position, reader.Position);
            Assert.Equal(value, reader.Bits(8));
            position += value == 0xFF ? 2 : 1;
        }

        AssertZeros(reader, RawBitReader.Overrun);
    }

    [Fact]
    public void Codes_give_their_values_and_an_end_inside_the_longest_ones_reach_is_no_failure()
    {
        RawHuffmanTable table = RawHuffmanTable.Create(s_example);
        using RawBitReader reader = Open(s_codes, RawBitOrder.Bytes);

        Assert.Equal([4, 3, 5, 6, 2, 7, 1, 8, 9, 0, 10, 11, 255], Enumerable.Range(0, 13).Select(_ => reader.Symbol(table)));
    }

    // 0x263A is 0010 0110 0011 1010, and 0xA63A the same with a first bit of 1.
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, -1, 1)]
    [InlineData(3, -6, 5)]
    [InlineData(8, -217, 166)]
    [InlineData(16, -55749, 42554)]
    public void A_difference_that_starts_with_0_is_negative(int count, int low, int high)
    {
        using RawBitReader first = Open(Hex("263A"), RawBitOrder.Bytes);
        using RawBitReader second = Open(Hex("A63A"), RawBitOrder.Bytes);

        Assert.Equal((low, high), (first.Difference(count), second.Difference(count)));
    }

    [Fact]
    public void Seeking_counts_words_from_the_new_place()
    {
        byte[] file = Noise(200_000, 3);
        using RawBitReader reader = new(Source(file), 10, 150_000, RawBitOrder.LittleEndianWords, false, Context());

        foreach (int place in (int[])[149_000, 11, 70_000, 70_001, 10])
        {
            reader.Bits(9);
            reader.Seek(place);
            Assert.Equal(place, reader.Position);
            Assert.Equal(file[place + 3], reader.Bits(8));
        }

        Assert.Throws<MalformedFileException>(() => reader.Seek(9));
        Assert.Throws<MalformedFileException>(() => reader.Seek(150_010));
    }

    [Theory]
    [InlineData(-1, 4)]
    [InlineData(8, 4)]
    [InlineData(long.MaxValue, 4)]
    [InlineData(0, -1)]
    public void A_range_outside_the_file_is_damage(long offset, long length)
    {
        using IByteSource file = Source(new byte[8]);

        Assert.Throws<MalformedFileException>(() => new RawBitReader(file, offset, length, RawBitOrder.Bytes, false, Context()));
    }

    [Fact]
    public void A_range_is_cut_to_the_file_and_held_to_the_limit()
    {
        using IByteSource file = Source(Hex("0000000000 FF"));
        using RawBitReader reader = new(file, 5, long.MaxValue, RawBitOrder.Bytes, false, Context());
        Assert.Equal(0xFF00u, reader.Bits(16));

        DecodeLimits limits = DecodeLimits.Default with { MaxInputBytes = 5 };
        Assert.Throws<ImageLimitExceededException>(() =>
            new RawBitReader(file, 0, 6, RawBitOrder.Bytes, false, Context(limits: limits))
        );
    }

    [Fact]
    public void A_cancelled_decode_stops_at_the_next_window()
    {
        using var stop = new CancellationTokenSource();
        using RawBitReader reader = new(
            Source(new byte[RawBitReader.WindowBytes + 100]),
            0,
            long.MaxValue,
            RawBitOrder.Bytes,
            false,
            Context(token: stop.Token)
        );
        reader.Bits(8);
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
        {
            for (int i = 0; i <= RawBitReader.WindowBytes; i++)
                reader.Bits(8);
        });
    }

    private static RawBitReader Open(byte[] file, RawBitOrder order, bool isJpeg = false) =>
        new(Source(file), 0, file.Length, order, isJpeg, Context());

    private static void AssertZeros(RawBitReader reader, int count)
    {
        for (int i = 0; i < count; i++)
            Assert.Equal(0u, reader.Bits(8));
        Assert.Throws<MalformedFileException>(() => reader.Bits(8));
    }
}
