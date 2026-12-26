using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using Darkraise.Tests.Imaging.Formats.Raw.Canon;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

public class CrxCorpusTests
{
    private static readonly IReadOnlyList<VendorCase> s_cases =
    [
        .. VendorCase.Load("crx"),
        .. VendorCase.Load("libraw").Where(item => item.Extension == ".cr3"),
    ];

    public static TheoryData<string> Cases => [.. s_cases.Select(item => item.Id)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_samples_are_those_of_the_reference_with_any_number_of_workers(string id)
    {
        VendorCase item = s_cases.Single(each => each.Id == id);
        using IByteSource source = item.Open();
        var file = CrxFile.Read(source);

        foreach (int workers in new[] { 1, 8 })
        {
            using RawFrame frame = file.Decode(source, workers);
            item.AssertSamples(frame);
        }
    }

    [Theory]
    [InlineData("canon-eos-250d")]
    [InlineData("canon-eos-r5-mark-ii")]
    public void A_worker_takes_at_most_a_megabyte(string id)
    {
        const int Workers = 8;
        VendorCase item = s_cases.Single(each => each.Id == id);
        using IByteSource source = item.Open();
        var file = CrxFile.Read(source);

        long asked = 0;
        CodecBuffers.AcquiredForTests = size => asked += size;
        try
        {
            using RawFrame frame = file.Decode(source, Workers);
            long frameBytes = (long)frame.Width * frame.Height * sizeof(ushort);
            Assert.InRange(asked - frameBytes, 1, Workers << 20);
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }
    }

    [Fact]
    public void A_CR3_larger_than_its_table_rents_no_frame()
    {
        using IByteSource inner = s_cases.Single(each => each.Id == "canon-powershot-sx70-hs").Open();
        byte[] head = new byte[64 * 1024];
        inner.ReadAt(0, head);
        int header = head.AsSpan().LastIndexOf("CMP1"u8) + 4;
        byte[] side = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(side, 16384);
        (long, byte)[] changes =
        [
            .. side.Select((value, i) => ((long)(header + 8 + i), value)),
            .. side.Select((value, i) => ((long)(header + 12 + i), value)),
        ];
        using var source = new CanonFiles.Damaged(inner, inner.Length, changes);

        long requested = CompactMakers.Requested(() =>
            Assert.Throws<MalformedFileException>(() => new CanonCr3Reader().ReadFrame(source, CameraStream.Context()))
        );

        Assert.InRange(requested, 0, 1 << 20);
    }

    [Fact]
    public void A_picture_without_the_quantizer_table_its_bands_need_is_damaged()
    {
        (CrxFile file, byte[] bytes) = WithTable("two");
        bytes.AsSpan((int)file.Stream.Offset + TableSize, sizeof(uint)).Clear();

        Assert.Throws<MalformedFileException>(() => file.Decode(ByteSource.FromMemory(bytes), 1));
    }

    [Theory]
    [InlineData("two")]
    [InlineData("three")]
    public void A_negative_number_in_a_quantizer_table_is_damaged(string levels)
    {
        (CrxFile file, byte[] bytes) = WithTable(levels);
        int steps = StepsOf(file);
        // Nine zeros and a one: 5 less than the 4 a table begins from.
        (bytes[steps], bytes[steps + 1]) = (0x00, 0x40);

        var refusal = Assert.Throws<MalformedFileException>(() => file.Decode(ByteSource.FromMemory(bytes), 1));

        Assert.Equal("The quantiser table of a CRX tile holds a negative number.", refusal.Message);
    }

    [Fact]
    public void A_quantizer_table_without_its_last_byte_is_damaged()
    {
        (CrxFile file, byte[] bytes) = WithTable("two");
        // 6 columns by 24 rows: 142 times no change in a bit each, one of 4 in nine bits, and one of -1, whose second and
        // last bit is alone in the twentieth byte.
        byte[] table = [.. Enumerable.Repeat((byte)0xFF, 17), 0xFC, 0x03, 0x80];
        table.CopyTo(bytes, StepsOf(file));
        Span<byte> size = bytes.AsSpan((int)file.Stream.Offset + TableSize);
        int room = BinaryPrimitives.ReadInt32BigEndian(size);

        State(size, table.Length);
        file.Decode(ByteSource.FromMemory(bytes), 1).Dispose();

        State(size, table.Length - 1);
        var refusal = Assert.Throws<MalformedFileException>(() => file.Decode(ByteSource.FromMemory(bytes), 1));

        Assert.Equal("A CRX band or quantiser table ends before its picture.", refusal.Message);

        // The bytes of the table, and those between it and the first band.
        void State(Span<byte> entry, int used)
        {
            BinaryPrimitives.WriteInt32BigEndian(entry, used);
            BinaryPrimitives.WriteUInt16BigEndian(entry[sizeof(int)..], (ushort)(room - used));
        }
    }

    // The stream's own table, its quantiser table, and all of it by turns.
    [Theory]
    [InlineData("two")]
    [InlineData("three")]
    public void Damage_to_a_picture_with_a_quantizer_table_fails_only_with_a_format_exception(string levels)
    {
        (CrxFile file, byte[] bytes) = WithTable(levels);
        int start = (int)file.Stream.Offset;
        int steps = StepsOf(file);
        int stepsEnd = steps + BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(start + TableSize));
        (int, int)[] parts = [(start, steps), (steps, stepsEnd), (start, start + (int)file.Stream.Length)];
        var random = new Random(levels.Length);
        int failures = 0;
        for (int round = 0; round < 200; round++)
        {
            (int from, int to) = parts[round % parts.Length];
            int at = random.Next(from, to);
            byte sound = bytes[at];
            bytes[at] = (byte)random.Next(256);
            try
            {
                file.Decode(ByteSource.FromMemory(bytes), 1).Dispose();
            }
            catch (FileFormatException)
            {
                failures++;
            }

            bytes[at] = sound;
        }

        Assert.InRange(failures, 50, 200);
    }

    // Where the first tile's entry holds the size of its quantiser table, which lies behind the stream's own table.
    private const int TableSize = 12;

    private static int StepsOf(CrxFile file) =>
        (int)file.Stream.Offset + BinaryPrimitives.ReadInt32BigEndian(file.Header.AsSpan(28));

    private static (CrxFile File, byte[] Bytes) WithTable(string levels)
    {
        using IByteSource source = s_cases.Single(each => each.Id == $"canon-powershot-sx70-hs--{levels}-levels-table").Open();
        byte[] bytes = new byte[source.Length];
        source.ReadAt(0, bytes);
        return (CrxFile.Read(source), bytes);
    }
}
