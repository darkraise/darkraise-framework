using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class CodestreamWriterTests
{
    // Regions and progression changes, which the writer has no segment for.
    private static readonly string[] Unwritten = ["progression-change", "roi", "roi-lossy"];

    public static TheoryData<string> CompressedCases =>
        [
            .. CodestreamBytes
                .Ids("decode")
                .Where(id => CodestreamBytes.Row(id).GetProperty("input").GetString()!.EndsWith(".j2k", StringComparison.Ordinal))
                .Except(Unwritten),
        ];

    [Theory]
    [MemberData(nameof(CompressedCases))]
    public void The_main_header_of_opj_compress_comes_back_byte_for_byte(string id)
    {
        byte[] file = CodestreamBytes.Case(id).File;
        CodestreamIndex index = CodestreamBytes.ReadCase(id);
        var tileParts = CodestreamBytes.TileParts(file, 0, file.Length);
        bool hasLengths = id == "markers-plt-tlm";

        using var output = new MemoryStream();
        CodestreamWriter.WriteMainHeader(
            output,
            index.Header,
            index.MainCoding,
            hasLengths ? [.. tileParts.Select(part => (part.Tile, (uint)(part.End - part.Start)))] : [],
            "darkraise"
        );
        Assert.Equal(file[..(int)tileParts[0].Start], output.ToArray());
    }

    [Theory]
    [InlineData("markers-plt-tlm")]
    [InlineData("tile-parts-r")]
    [InlineData("tile-parts-l")]
    [InlineData("tile-parts-c")]
    [InlineData("tiles-offset")]
    public void The_tile_part_headers_of_opj_compress_come_back_byte_for_byte(string id)
    {
        byte[] file = CodestreamBytes.Case(id).File;
        CodestreamIndex index = CodestreamBytes.ReadCase(id);
        var written = new Dictionary<int, int>();
        foreach (var (tile, start, packets, end) in CodestreamBytes.TileParts(file, 0, file.Length))
        {
            int part = written.GetValueOrDefault(tile);
            written[tile] = part + 1;
            using var output = new MemoryStream();
            uint length = CodestreamWriter.WriteTilePartHeader(
                output,
                tile,
                part,
                index.Tiles[tile].Parts.Count,
                end - packets,
                PacketLengths(file.AsSpan((int)start, (int)(packets - start)))
            );
            Assert.Equal(file[(int)start..(int)packets], output.ToArray());
            Assert.Equal(end - start, length);
        }
    }

    [Fact]
    public void Components_that_differ_from_the_first_get_their_own_segments()
    {
        var first = new ComponentCoding
        {
            Levels = 1,
            BlockWidthLog2 = 6,
            BlockHeightLog2 = 5,
            Style = BlockStyle.None,
            Reversible = false,
            Precincts = [(15, 15), (15, 15)],
            Quantization = QuantizationStyle.ScalarExpounded,
            GuardBits = 2,
            Steps = [new(9, 0x123), new(8, 0), new(8, 1), new(7, 0x7FF)],
        };
        ComponentCoding second = first with
        {
            Levels = 0,
            Style = BlockStyle.SegmentationSymbols,
            Precincts = [(3, 4)],
            Quantization = QuantizationStyle.ScalarDerived,
            GuardBits = 1,
            Steps = [new(10, 2)],
        };
        ComponentCoding third = first with
        {
            Reversible = true,
            Quantization = QuantizationStyle.None,
            Steps = [new(8, 0), new(9, 0), new(9, 0), new(10, 0)],
        };
        var coding = new TileCoding
        {
            Progression = Jpeg2000Progression.PositionComponent,
            Layers = 0x102,
            MultiComponentTransform = false,
            StartMarkers = true,
            EndMarkers = true,
            Components = [first, second, first with { }, third],
        };
        var header = new CodestreamHeader(
            new RectI(3, 4, 5, 6),
            new RectI(1, 2, 7, 9),
            [new(1, 1, 8, false), new(2, 1, 12, true), new(1, 1, 8, false), new(1, 2, 1, false)]
        );

        using var output = new MemoryStream();
        CodestreamWriter.WriteMainHeader(output, header, coding, [(0, 0x0A0B0C0D), (1, 1)], "\u00E9");

        string expected = string.Concat(
            "FF4F",
            "FF510032" + "0000" + "000000080000000A" + "0000000300000004" + "0000000700000009" + "0000000100000002",
            "0004" + "070101" + "8B0201" + "070101" + "000102",
            "FF52000C" + "06030102" + "00" + "0104030000",
            "FF5C000B" + "42" + "4923" + "4000" + "4001" + "3FFF",
            "FF53000A" + "01" + "01" + "0004032000" + "43",
            "FF530009" + "03" + "00" + "0104030001",
            "FF5D0006" + "01" + "21" + "5002",
            "FF5D0008" + "03" + "40" + "40484850",
            "FF55000E" + "0050" + "000A0B0C0D" + "0100000001",
            "FF640005" + "0001" + "E9"
        );
        Assert.Equal(expected, Convert.ToHexString(output.ToArray()));
    }

    // opj_compress -n 2 writes them out with -c [32768,32768],[32768,32768] and leaves them out without it.
    [Fact]
    public void Precincts_of_the_largest_size_are_written_when_they_were_given()
    {
        var header = new CodestreamHeader(new RectI(0, 0, 40, 24), new RectI(0, 0, 40, 24), [new(1, 1, 8, false)]);
        ComponentCoding coding = Coding() with { Levels = 1, Precincts = [(15, 15), (15, 15)], Steps = new QuantizationStep[4] };
        string Defaults(ComponentCoding component)
        {
            using var output = new MemoryStream();
            CodestreamWriter.WriteMainHeader(output, header, Coding([component]), [], "");
            // SOC and SIZ take 45 bytes, SOC and the marker of QCD follow COD.
            string written = Convert.ToHexString(output.ToArray());
            return written[(2 * 45)..written.IndexOf("FF5C", StringComparison.Ordinal)];
        }

        Assert.Equal("FF52000C00000001000104040001", Defaults(coding));
        Assert.Equal("FF52000E01000001000104040001FFFF", Defaults(coding with { WritesPrecincts = true }));
    }

    [Fact]
    public void Component_and_tile_numbers_take_two_bytes_when_there_are_many()
    {
        ComponentCoding first = Coding();
        ComponentCoding last = first with { BlockWidthLog2 = 4, Steps = [new(9, 0)] };
        var header = new CodestreamHeader(
            new RectI(0, 0, 8, 8),
            new RectI(0, 0, 8, 8),
            [.. Enumerable.Repeat(new CodestreamComponent(1, 1, 8, false), 257)]
        );
        TileCoding coding = Coding([.. Enumerable.Repeat(first, 256), last]);
        using var output = new MemoryStream();
        CodestreamWriter.WriteMainHeader(output, header, coding, [.. Enumerable.Repeat((7, 9u), 256)], "");

        string written = Convert.ToHexString(output.ToArray());
        // SOC, 2 + 38 + 3 * 257 bytes of SIZ, COD and QCD.
        string rest = written[(2 * (2 + 2 + 38 + 771 + 14 + 6))..];
        Assert.StartsWith("FF53000A" + "0100" + "00" + "0002040001" + "FF5D0006" + "0100" + "40" + "48" + "FF5506040060", rest);
        Assert.Equal(string.Concat(Enumerable.Repeat("000700000009", 256)), rest[^(256 * 12)..]);
    }

    [Fact]
    public void What_does_not_fit_a_segment_is_refused()
    {
        var header = new CodestreamHeader(new RectI(0, 0, 8, 8), new RectI(0, 0, 8, 8), [new(1, 1, 8, false)]);
        TileCoding coding = Coding([Coding()]);
        void Write(int tileParts, int comment) =>
            CodestreamWriter.WriteMainHeader(Stream.Null, header, coding, new (int, uint)[tileParts], new string('a', comment));

        Write(10921, 65531);
        Assert.Throws<ArgumentException>(() => Write(10922, 0));
        Assert.Throws<ArgumentException>(() => Write(0, 65532));
        Assert.Equal(uint.MaxValue, CodestreamWriter.WriteTilePartHeader(Stream.Null, 0, 0, 1, uint.MaxValue - 14L, []));
        Assert.Throws<ArgumentException>(() =>
            CodestreamWriter.WriteTilePartHeader(Stream.Null, 0, 0, 1, uint.MaxValue - 13L, [])
        );
    }

    [Fact]
    public void Packet_lengths_are_written_seven_bits_a_byte()
    {
        using var output = new MemoryStream();
        uint length = CodestreamWriter.WriteTilePartHeader(output, 0x102, 3, 4, 100, [0, 127, 128, 16383, 16384, int.MaxValue]);
        CodestreamWriter.WriteEnd(output);

        Assert.Equal(
            "FF90000A"
                + "0102"
                + "00000085"
                + "0304"
                + "FF580011"
                + "00"
                + "00"
                + "7F"
                + "8100"
                + "FF7F"
                + "818000"
                + "87FFFFFF7F"
                + "FF93"
                + "FFD9",
            Convert.ToHexString(output.ToArray())
        );
        Assert.Equal(0x85u, length);
    }

    [Fact]
    public void Packet_lengths_go_on_in_a_new_segment_when_one_is_full()
    {
        // Three bytes a length: 3 + 21,844 * 3 = 65,535 is the longest segment.
        using var output = new MemoryStream();
        CodestreamWriter.WriteTilePartHeader(output, 0, 0, 1, 0, [.. Enumerable.Repeat(16384, 21845)]);
        byte[] written = output.ToArray();
        Assert.Equal("FF58FFFF00818000", Convert.ToHexString(written, 12, 8));
        Assert.Equal("FF58000601818000FF93", Convert.ToHexString(written, 12 + 2 + 65535, written.Length - 65549));

        int[] most = [.. Enumerable.Repeat(16384, 256 * 21844)];
        CodestreamWriter.WriteTilePartHeader(Stream.Null, 0, 0, 1, 0, most);
        Assert.Throws<ArgumentException>(() => CodestreamWriter.WriteTilePartHeader(Stream.Null, 0, 0, 1, 0, [.. most, 16384]));
    }

    private static ComponentCoding Coding() =>
        new()
        {
            Levels = 0,
            BlockWidthLog2 = 6,
            BlockHeightLog2 = 6,
            Style = BlockStyle.None,
            Reversible = true,
            Precincts = [(15, 15)],
            Quantization = QuantizationStyle.None,
            GuardBits = 2,
            Steps = [new(8, 0)],
        };

    private static TileCoding Coding(IReadOnlyList<ComponentCoding> components) =>
        new()
        {
            Progression = Jpeg2000Progression.LayerResolution,
            Layers = 1,
            MultiComponentTransform = false,
            Components = components,
        };

    // The lengths the PLT segments of a tile-part header list.
    private static int[] PacketLengths(ReadOnlySpan<byte> header)
    {
        var lengths = new List<int>();
        for (int position = 12; header[position + 1] == 0x58; )
        {
            int end = position + 2 + BinaryPrimitives.ReadUInt16BigEndian(header[(position + 2)..]);
            int value = 0;
            for (int i = position + 5; i < end; i++)
            {
                value = value << 7 | header[i] & 0x7F;
                if (header[i] >= 0x80)
                    continue;
                lengths.Add(value);
                value = 0;
            }
            position = end;
        }
        return [.. lengths];
    }
}
