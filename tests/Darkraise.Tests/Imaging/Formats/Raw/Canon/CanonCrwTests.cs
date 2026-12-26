using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.Canon;

public class CanonCrwTests
{
    private const int Unused = 514;
    private const ushort RawData = 0x2005;

    // Two blocks of the third tables. The first: 6 at place 0, 10 at 1, -2 at 3; the second: 0 and nothing else. A block's
    // first difference counts from the block before.
    private const string TwoBlocks = "101 110" + "000 1010" + "111010 01" + "111111001" + "1110" + "111111001";

    [Fact]
    public void Blocks_hold_differences_of_the_even_and_the_odd_samples()
    {
        byte[] record = [.. new byte[Unused], .. Pack(TwoBlocks)];
        using RawFrame frame = CameraStream.Frame(128, 1);

        CanonCrwDecoder.Decode(CameraStream.Source(record), 0, record.Length, 7, false, frame, CameraStream.Context());

        ushort[] row = frame.Row(0).ToArray();
        Assert.Equal([518, 522, 518, 520, 518, 520], row[..6]);
        Assert.Equal([518, 520, 524, 520, 524], row[62..67]);
        Assert.Equal(520, row[127]);
    }

    [Fact]
    public void The_low_bits_come_first_the_lowest_ones_of_a_byte_for_its_first_sample()
    {
        const int LowBytes = 32;
        byte[] record = [.. new byte[Unused + LowBytes], .. Pack(TwoBlocks)];
        record[0] = 0b11_10_01_00;
        using RawFrame frame = CameraStream.Frame(128, 1);

        CanonCrwDecoder.Decode(CameraStream.Source(record), 0, record.Length, 2, true, frame, CameraStream.Context());

        Assert.Equal([518 * 4, 522 * 4 + 1, 518 * 4 + 2, 520 * 4 + 3, 518 * 4], frame.Row(0)[..5].ToArray());
    }

    // dcraw adds 2 to the values below 512 of this width alone. Its 41 whole blocks here hold 512 before the low bits, and the
    // samples behind them are black.
    [Theory]
    [InlineData(2672, 2, 5)]
    [InlineData(2676, 0, 3)]
    public void A_sensor_of_2672_columns_has_its_small_values_raised(int width, int black, int withLowBits)
    {
        const string NoDifference = "1110" + "111111001";
        const int Coded = 41 * 64;
        int lowBytes = width / 4;
        string blocks = string.Concat(Enumerable.Repeat(NoDifference, 41));
        byte[] record = [.. new byte[Unused + lowBytes], .. Pack(blocks)];
        record[Coded / 4] = 0b11_00;
        using RawFrame frame = CameraStream.Frame(width, 1);

        CanonCrwDecoder.Decode(CameraStream.Source(record), 0, record.Length, 2, true, frame, CameraStream.Context());

        ushort[] row = frame.Row(0).ToArray();
        Assert.All(row[..Coded], sample => Assert.Equal(2048, sample));
        Assert.Equal([black, withLowBits, black, black], row[Coded..(Coded + 4)].Select(sample => (int)sample));
    }

    [Fact]
    public void Samples_after_the_last_whole_block_are_black()
    {
        byte[] record = [.. new byte[Unused], .. Pack(TwoBlocks)];
        using RawFrame frame = CameraStream.Frame(130, 1);

        CanonCrwDecoder.Decode(CameraStream.Source(record), 0, record.Length, 2, false, frame, CameraStream.Context());

        Assert.Equal([520, 0, 0], frame.Row(0)[127..].ToArray());
    }

    [Theory]
    [InlineData("0102030405", true)]
    [InlineData("01FF000405", false)]
    [InlineData("01FF0004FF05", true)]
    [InlineData("01FF", true)]
    public void A_byte_of_255_before_another_than_0_is_no_compressed_one(string data, bool hasLowBits)
    {
        byte[] record = [.. new byte[Unused], .. Convert.FromHexString(data)];

        Assert.Equal(hasLowBits, CanonCrwDecoder.HasLowBits(CameraStream.Source(record), 0, record.Length));
    }

    // The 10D's rows are in another order than the balances: 6 has the eighth, 8 the third. The D60's are not.
    [Theory]
    [InlineData(41, 0, new double[] { 1, 2, 4 })]
    [InlineData(41, 6, new double[] { 29, 30, 32 })]
    [InlineData(41, 8, new double[] { 9, 10, 12 })]
    [InlineData(33, 6, new double[] { 25, 26, 28 })]
    public void The_EOS_10D_and_D60_have_a_row_of_gains_for_each_balance(int length, int balance, double[] gains)
    {
        CrwFile file = CrwFile
            .Of("EOS 10D", 3152, 2068)
            .Add(0x102A, Shot(balance))
            .Add(0x10A9, CrwFile.Shorts([.. Enumerable.Range(0, length)]));

        Assert.Equal(gains, Gains(file));
    }

    [Fact]
    public void The_EOS_D30_stores_the_reciprocals()
    {
        int[] table = new int[384];
        (table[36], table[37], table[39]) = (512, 1024, 256);
        CrwFile file = CrwFile.Of("EOS D30", 2224, 1456).Add(0x0032, CrwFile.Shorts(table));

        Assert.Equal([2, 1, 4], Gains(file.Add(0x102A, Shot(1))));
        Assert.Equal([0, 0, 0], Gains(file.Add(0x102A, Shot(0))));
    }

    [Fact]
    public void The_PowerShot_G2_has_green_first()
    {
        int[] table = new int[64];
        (table[50], table[51], table[52]) = (10, 20, 30);

        Assert.Equal([20, 10, 30], Gains(CrwFile.Of("PowerShot G2", 2376, 1728).Add(0x102C, CrwFile.Shorts(table))));
    }

    // Balance 1 is in row 2 and 3 of the tables for the G3 and for the G6, whose numbers are encoded.
    [Theory]
    [InlineData(0, 40 + 2 * 4)]
    [InlineData(0x410, 40 + 3 * 4)]
    public void Later_PowerShots_have_a_table_that_may_be_encoded(int first, int place)
    {
        int[] table = new int[200];
        table[0] = first;
        (int even, int odd) = first == 0 ? (0, 0) : (0x410, 0x45F3);
        (table[place], table[place + 1], table[place + 2]) = (100 ^ even, 200 ^ odd, 300 ^ even);
        CrwFile file = CrwFile.Of("PowerShot G6", 3160, 2344).Add(0x0032, CrwFile.Shorts(table));

        Assert.Equal([200, 100, 300], Gains(file.Add(0x102A, Shot(1))));
        Assert.Equal([0, 0, 0], Gains(file.Add(0x102A, Shot(0))));
    }

    [Theory]
    [InlineData("PowerShot G1")]
    [InlineData("PowerShot Pro90 IS")]
    public void A_sensor_of_four_colours_is_refused_by_name(string model)
    {
        using IByteSource source = CrwFile.Of(model, 2144, 1560).Add(RawData, new byte[2_000_000]).Open();
        var reader = new CanonCrwReader();
        RawDecodeContext context = CameraStream.Context();

        Assert.Contains(model, Assert.Throws<UnsupportedFormatException>(() => reader.ReadFrame(source, context)).Message);
        Assert.Contains(model, Assert.Throws<UnsupportedFormatException>(() => reader.ReadSize(source, context)).Message);
        Assert.Contains(model, Assert.Throws<UnsupportedFormatException>(() => reader.ReadColor(source, context)).Message);
        Assert.Empty(reader.ReadPreviews(source, context));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(90, 6)]
    [InlineData(180, 3)]
    [InlineData(270, 8)]
    [InlineData(-90, 8)]
    public void A_turn_is_in_degrees(int degrees, int orientation)
    {
        byte[] image = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(12), degrees);
        CrwFile inner = new CrwFile().Add(0x1810, image);
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xC0, 0, 11, 8, 0, 30, 0, 40, 1, 1, 0x11, 0, 0];
        using IByteSource source = CrwFile.Of("EOS 10D", 3152, 2068).AddHeap(0x300A, inner).Add(0x2007, jpeg).Open();

        RawPreview preview = Assert.Single(new CanonCrwReader().ReadPreviews(source, CameraStream.Context()));

        Assert.Equal(
            (RawPreviewKind.Jpeg, 40, 30, orientation),
            (preview.Kind, preview.Width, preview.Height, preview.Orientation)
        );
        Assert.Equal(jpeg.Length, preview.Length);
    }

    [Fact]
    public void Records_in_the_table_itself_are_read()
    {
        byte[] id = [0x68, 0x01, 0, 0x80, 0, 0, 0, 0];
        using IByteSource source = CrwFile.Of("EOS Kiss", 3152, 2068).Add(0x5834, id).Open();

        Assert.Equal("EOS 10D", new CanonCrwReader().ReadColor(source, CameraStream.Context()).Model);
    }

    [Fact]
    public void A_record_outside_its_heap_is_left_out()
    {
        byte[] file = CrwFile.Of("EOS 10D", 3152, 2068).Add(0x102C, new byte[200]).ToArray();

        // The last record's length, before the four bytes with the table's place.
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(file.Length - 12), 100_000);
        CiffFile read = CiffFile.Open(CameraStream.Source(file), CameraStream.Context());

        Assert.Equal((0, 0), read.Locate(0x102C));
        Assert.Equal(6, read.Bytes(0x1031).Length);
    }

    [Fact]
    public void Heaps_in_heaps_end()
    {
        CrwFile heap = CrwFile.Of("EOS 10D", 3152, 2068);
        for (int i = 0; i < 100; i++)
            heap = new CrwFile().AddHeap(0x3000, heap);
        CiffFile read = CiffFile.Open(heap.Open(), CameraStream.Context());

        Assert.Equal((0, 0), read.Locate(0x1031));
    }

    // Every heap names one heap a hundred times, five deep: ten thousand million records.
    [Fact]
    public void Heaps_that_multiply_are_refused()
    {
        byte[] inner = new CrwFile().Add(0x0805, []).Heap();
        for (int level = 0; level < 5; level++)
        {
            var outer = new CrwFile().Add(0x3000, inner);
            for (int i = 1; i < 100; i++)
                outer.Add(0x3000, []);
            byte[] heap = outer.Heap();
            int table = inner.Length + 2;
            for (int i = 1; i < 100; i++)
                heap.AsSpan(table, 10).CopyTo(heap.AsSpan(table + i * 10));
            inner = heap;
        }

        byte[] file = [.. "II"u8, 14, 0, 0, 0, .. "HEAPCCDR"u8, .. inner];

        Assert.Throws<ImageLimitExceededException>(() => CiffFile.Open(CameraStream.Source(file), CameraStream.Context()));
    }

    [Fact]
    public void A_short_record_is_refused_before_its_frame_is_made()
    {
        using IByteSource source = CrwFile.Of("EOS 10D", 3152, 2068).Add(RawData, new byte[Unused + 1000]).Open();

        Assert.Throws<MalformedFileException>(() => new CanonCrwReader().ReadFrame(source, CameraStream.Context()));
    }

    private static byte[] Shot(int balance) => CrwFile.Shorts(66, 0, 0, 0, 0, 0, 0, balance, 0);

    private static double[] Gains(CrwFile file)
    {
        using IByteSource source = file.Open();
        float[] gains = new CanonCrwReader().ReadColor(source, CameraStream.Context()).CamMul;
        return [gains[0], gains[1], gains[2]];
    }

    // Bits to bytes, a zero after each 255.
    private static byte[] Pack(string bits)
    {
        bits = bits.Replace(" ", "", StringComparison.Ordinal);
        bits = bits.PadRight((bits.Length + 7) / 8 * 8, '0');
        var bytes = new List<byte>();
        for (int i = 0; i < bits.Length; i += 8)
        {
            bytes.Add(Convert.ToByte(bits.Substring(i, 8), 2));
            if (bytes[^1] == 0xFF)
                bytes.Add(0);
        }

        return [.. bytes];
    }
}
