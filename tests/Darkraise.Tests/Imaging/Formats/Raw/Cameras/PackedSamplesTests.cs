using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Cameras;

public class PackedSamplesTests
{
    [Fact]
    public void Bits_without_units_are_packed_highest_first()
    {
        ushort[][] rows = Decode(Hex("EE 123456 789ABC"), new PackedLayout(1, 3, 12, 1), 2, 2);

        Assert.Equal(
            [
                [0x123, 0x456],
                [0x789, 0xABC],
            ],
            rows
        );
    }

    // Rows of three bytes in words of two: the second row starts inside the second word.
    [Fact]
    public void Units_run_on_over_the_ends_of_rows()
    {
        ushort[][] rows = Decode(Hex("3412 7856 BC9A"), new PackedLayout(0, 3, 12, 2), 2, 2);

        Assert.Equal(
            [
                [0x123, 0x456],
                [0x789, 0xABC],
            ],
            rows
        );
    }

    [Theory]
    [InlineData(4, "78563412 F0DEBC9A")]
    [InlineData(5, "9A78563412 0000F0DEBC")]
    [InlineData(8, "F0DEBC9A78563412")]
    public void Larger_units_hold_their_highest_bits_last(int unitBytes, string file)
    {
        ushort[][] rows = Decode(Hex(file), new PackedLayout(0, 10, 16, unitBytes), 4, 1);

        Assert.Equal([0x1234, 0x5678, 0x9ABC, 0xDEF0], rows[0]);
    }

    // Nikon's rows of 12 bits are filled up to 16 bytes: the first sample is the low 12 bits of three little-endian bytes.
    [Fact]
    public void A_padded_row_of_12_bits_starts_a_unit()
    {
        byte[] file = Hex("236145 89C7AB EEEEEEEEEEEEEEEEEEEE 010020 FF0F00 EEEEEEEEEEEEEEEEEEEE");

        ushort[][] rows = Decode(file, new PackedLayout(0, 16, 12, 3) { UnitsStartAtRow = true, ColumnSwap = 1 }, 4, 2);

        Assert.Equal(
            [
                [0x123, 0x456, 0x789, 0xABC],
                [0x001, 0x200, 0xFFF, 0x000],
            ],
            rows
        );
    }

    // And of 14 bits: four samples in seven little-endian bytes, the first one lowest.
    [Fact]
    public void A_padded_row_of_14_bits_starts_a_unit()
    {
        byte[] file = Hex("0180003800FDFF EEEEEEEEEEEEEEEEEE FFFFFF0F000000 EEEEEEEEEEEEEEEEEE");

        ushort[][] rows = Decode(file, new PackedLayout(0, 16, 14, 7) { UnitsStartAtRow = true, ColumnSwap = 3 }, 4, 2);

        Assert.Equal(
            [
                [0x0001, 0x2002, 0x1003, 0x3FFF],
                [0x3FFF, 0x3FFF, 0x0000, 0x0000],
            ],
            rows
        );
    }

    // Ten samples of 12 bits, a byte without one, and two samples more.
    [Theory]
    [InlineData(1, 0, "101102 103104 105106 107108 10910A FF 201202 0000 EEEEEEEE")]
    [InlineData(3, 0, "021110 043110 065110 087110 0A9110 FF 021220 0000 EEEEEEEE")]
    [InlineData(3, 1, "012110 034110 056110 078110 09A110 FF 012220 0000 EEEEEEEE")]
    [InlineData(5, 0, "3110021110 1006511004 0A91100871 FF 0000021220 EEEEEEEE")]
    public void A_byte_after_ten_samples_is_dropped_row_by_row(int unitBytes, int columnSwap, string row)
    {
        var layout = new PackedLayout(0, 25, 12, unitBytes) { ByteAfterTenSamples = true, ColumnSwap = columnSwap };

        ushort[][] rows = Decode([.. Hex(row), .. Hex(row)], layout, 12, 2);

        Assert.Equal([0x101, 0x102, 0x103, 0x104, 0x105, 0x106, 0x107, 0x108, 0x109, 0x10A, 0x201, 0x202], rows[0]);
        Assert.Equal(rows[0], rows[1]);
    }

    [Fact]
    public void Words_are_shifted_and_cut_to_their_low_bits()
    {
        byte[] file = Hex("3412 FFFF 0080 EEEE 3412 0100 0000 EEEE");
        var words = new PackedLayout(0, 8, 12, 2) { IsWords = true };

        Assert.Equal(
            [
                [0x234, 0xFFF, 0x000],
                [0x234, 0x001, 0x000],
            ],
            Decode(file, words, 3, 2)
        );
        Assert.Equal(
            [
                [0x123, 0xFFF, 0x800],
                [0x123, 0x000, 0x000],
            ],
            Decode(file, words with { WordShift = 4 }, 3, 2)
        );
        Assert.Equal(
            [
                [0x412, 0xFFF, 0x080],
                [0x412, 0x100, 0x000],
            ],
            Decode(file, words with { BigEndianWords = true }, 3, 2)
        );
        Assert.Equal(
            [
                [0x080, 0xEEE, 0x412, 0xFFF],
                [0x000, 0xEEE, 0x412, 0x100],
            ],
            Decode(file, words with { BigEndianWords = true, ColumnSwap = 2 }, 4, 2)
        );
    }

    // The even rows' six bytes, filled up to 2,048 counted from their own start at 15; units count from each field's start.
    [Fact]
    public void Odd_rows_have_a_place_of_their_own()
    {
        const int Offset = 15;
        byte[] file = new byte[Offset + 2048 + 3];
        Hex("3412 7856 BC9A").CopyTo(file, Offset);
        Hex("300012").AsSpan().CopyTo(file.AsSpan(Offset + 2048));

        ushort[][] rows = Decode(file, new PackedLayout(Offset, 3, 12, 1) { OddRowsOffset = Offset + 2048 }, 2, 3);
        ushort[][] inWords = Decode(file, new PackedLayout(Offset, 3, 12, 2) { OddRowsOffset = Offset + 2048 }, 2, 3);

        Assert.Equal(
            [
                [0x341, 0x278],
                [0x300, 0x012],
                [0x56B, 0xC9A],
            ],
            rows
        );
        Assert.Equal(
            [
                [0x123, 0x456],
                [0x003, 0x000],
                [0x789, 0xABC],
            ],
            inWords
        );
    }

    // Of three columns the fourth has no place, and the one that would take its sample gets none.
    [Fact]
    public void Swapped_words_leave_out_the_columns_past_the_row()
    {
        byte[] file = Hex("0012 0034 0056 0078 009A 00BC 00DE");
        var words = new PackedLayout(0, 14, 16, 2) { IsWords = true, ColumnSwap = 1 };

        Assert.Equal([0x3400, 0x1200, 0x7800, 0x5600, 0xBC00, 0x9A00, 0], Decode(file, words, 7, 1)[0]);
        Assert.Equal(
            [0x4, 0x2, 0x8, 0x6, 0xC, 0xA, 0],
            Decode(file, words with { BitsPerSample = 8, WordShift = 8 }, 7, 1)[0].Select(value => value & 0xF)
        );
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Only_the_bytes_of_the_rows_are_read(bool isGrouped, bool isWords)
    {
        const int Width = 1020;
        const int Height = 32;
        int rowBytes =
            isWords ? Width * 2
            : isGrouped ? Width * 3 / 2 + Width / 10
            : Width * 3 / 2;
        var layout = new PackedLayout(0, rowBytes, 12, 1) { ByteAfterTenSamples = isGrouped, IsWords = isWords };
        var source = new CountingSource(new byte[rowBytes * Height + 100_000]);
        using RawFrame frame = Frame(Width, Height);

        PackedSamples.Decode(source, layout, frame, Context());

        Assert.Equal(rowBytes * Height, source.ReadBytes);
    }

    [Fact]
    public void Threads_are_given_up_for_the_limit_until_one_does_not_fit()
    {
        const int Width = 1000;
        const int Height = 64;
        const int FrameBytes = Width * Height * 2;
        const int RowBytes = Width * 3 / 2;
        byte[] file = Noise(RowBytes * Height, 3);
        var layout = new PackedLayout(0, RowBytes, 12, 1);
        DecodeLimits one = DecodeLimits.Default with { MaxDecompressedBytes = FrameBytes + 2 * RowBytes };
        long requested = 0;
        using RawFrame frame = Frame(Width, Height);
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            PackedSamples.Decode(Source(file), layout, frame, Context(workers: 8, one));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, RowBytes, 2 * RowBytes);
        Assert.Equal(Decode(file, layout, Width, Height)[63], frame.Row(63).ToArray());
        Assert.Throws<ImageLimitExceededException>(() =>
            Decode(file, layout, Width, Height, 8, one with { MaxDecompressedBytes = FrameBytes })
        );
    }

    [Fact]
    public void Every_layout_is_the_same_with_any_number_of_workers()
    {
        byte[] file = Noise(420_000, 11);
        foreach (
            PackedLayout layout in (PackedLayout[])
                [
                    new(17, 1530, 12, 4) { ColumnSwap = 1 },
                    new(17, 1785, 14, 7) { ColumnSwap = 3, UnitsStartAtRow = true },
                    new(17, 1700, 12, 5) { ByteAfterTenSamples = true },
                    new(17, 1530, 12, 1) { OddRowsOffset = 200_001 },
                    new(17, 2041, 16, 2) { IsWords = true },
                ]
        )
        {
            ushort[][] expected = Decode(file, layout, 1020, 200);
            ushort[][] actual = Decode(file, layout, 1020, 200, 8);

            Assert.Equal(expected, actual);
            Assert.True(expected[199].Distinct().Count() > 100);
        }
    }

    [Fact]
    public void What_a_short_file_lacks_is_0_when_half_of_the_rows_are_there()
    {
        byte[] file = Hex("111111 222222 3333");

        Assert.Equal(
            [
                [0x111, 0x111],
                [0x222, 0x222],
                [0x333, 0x300],
                [0, 0],
            ],
            Decode(file, new PackedLayout(0, 3, 12, 1), 2, 4)
        );
        Assert.Throws<MalformedFileException>(() => Decode(file, new PackedLayout(0, 3, 12, 1), 2, 5));
        Assert.Equal(
            [
                [0x111, 0x111],
                [0x333, 0x300],
                [0x222, 0x222],
                [0, 0],
            ],
            Decode(file, new PackedLayout(0, 3, 12, 1) { OddRowsOffset = 6 }, 2, 4)
        );
        Assert.Equal(
            [
                [0x111, 0x111],
                [0, 0],
            ],
            Decode(file, new PackedLayout(0, long.MaxValue, 12, 1), 2, 2)
        );
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(0, -3)]
    [InlineData(-1, 3)]
    [InlineData(12, 3)]
    [InlineData(long.MaxValue, 3)]
    public void Rows_outside_the_file_or_too_short_for_their_samples_are_damage(long offset, long rowBytes) =>
        Assert.Throws<MalformedFileException>(() => Decode(new byte[12], new PackedLayout(offset, rowBytes, 12, 1), 2, 2));

    [Fact]
    public void An_unknown_depth_and_more_bytes_than_the_limit_are_refused()
    {
        byte[] file = new byte[64];
        DecodeLimits limits = DecodeLimits.Default with { MaxInputBytes = 5 };

        Assert.Throws<UnsupportedFormatException>(() => Decode(file, new PackedLayout(0, 8, 17, 1), 2, 2));
        Assert.Throws<UnsupportedFormatException>(() => Decode(file, new PackedLayout(0, 8, 0, 1), 2, 2));
        Assert.Throws<UnsupportedFormatException>(() =>
            Decode(file, new PackedLayout(0, 8, 14, 1) { ByteAfterTenSamples = true }, 2, 2)
        );
        Assert.Throws<ImageLimitExceededException>(() => Decode(file, new PackedLayout(0, 8, 12, 1), 2, 2, 1, limits));
    }

    [Fact]
    public void A_cancelled_decode_stops()
    {
        using RawFrame frame = Frame(2, 2);
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            PackedSamples.Decode(Source(new byte[6]), new PackedLayout(0, 3, 12, 1), frame, Context(token: stop.Token))
        );
    }

    private sealed class CountingSource(byte[] bytes) : IByteSource
    {
        public long ReadBytes { get; private set; }

        public long Length => bytes.Length;

        public int ReadAt(long offset, Span<byte> buffer)
        {
            int count = (int)Math.Clamp(bytes.Length - offset, 0, buffer.Length);
            bytes.AsSpan((int)offset, count).CopyTo(buffer);
            ReadBytes += count;
            return count;
        }

        public void Dispose() { }
    }

    private static ushort[][] Decode(
        byte[] file,
        PackedLayout layout,
        int width,
        int height,
        int workers = 1,
        DecodeLimits? limits = null
    )
    {
        using RawFrame frame = Frame(width, height);
        PackedSamples.Decode(Source(file), layout, frame, Context(workers, limits));
        return [.. Enumerable.Range(0, height).Select(y => frame.Row(y).ToArray())];
    }
}
