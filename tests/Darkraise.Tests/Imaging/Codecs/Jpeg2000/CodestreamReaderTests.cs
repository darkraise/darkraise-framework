using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

// Builds codestreams by hand and finds the ones inside the corpus files.
internal static class CodestreamBytes
{
    internal static readonly byte[] End = [0xFF, 0xD9];

    internal static byte[] Join(params byte[][] parts) => [.. parts.SelectMany(part => part)];

    internal static byte[] Segment(int marker, params byte[] data) =>
        [0xFF, (byte)marker, (byte)((data.Length + 2) >> 8), (byte)(data.Length + 2), .. data];

    // SOC and a SIZ of components without subsampling, 8 bits unless precisions says otherwise.
    internal static byte[] Size(int width, int height, int tileWidth, int tileHeight, params byte[] precisions)
    {
        byte[] data = new byte[36];
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(2), width);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(6), height);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(18), tileWidth);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(22), tileHeight);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), (ushort)precisions.Length);
        return
        [
            0xFF,
            0x4F,
            .. Segment(0x51, [.. data, .. precisions.SelectMany(precision => new byte[] { (byte)(precision - 1), 1, 1 })]),
        ];
    }

    // One layer, LRCP, 5/3, blocks of 64x64.
    internal static byte[] Coding(int levels) => Segment(0x52, 0, 0, 0, 1, 0, (byte)levels, 4, 4, 0, 1);

    // Two guard bits; every exponent is the same.
    internal static byte[] Quantization(int levels, int exponent) =>
        Segment(0x5C, [0x40, .. Enumerable.Repeat((byte)(exponent << 3), 3 * levels + 1)]);

    // headers: the segments between SOT and SOD.
    internal static byte[] TilePart(int tile, int part, int parts, byte[] headers, params byte[] packets) =>
        TilePart(tile, part, parts, 14 + headers.Length + packets.Length, headers, packets);

    internal static byte[] TilePart(int tile, int part, int parts, long length, byte[] headers, params byte[] packets) =>
        [
            .. Segment(
                0x90,
                0,
                (byte)tile,
                (byte)(length >> 24),
                (byte)(length >> 16),
                (byte)(length >> 8),
                (byte)length,
                (byte)part,
                (byte)parts
            ),
            .. headers,
            0xFF,
            0x93,
            .. packets,
        ];

    // The codestream of a corpus case, and where it lies in the file: the jp2c box, whose length may pass the end.
    internal static (byte[] File, long Offset, long Length) Case(string input)
    {
        string path = File(input);
        byte[] file = Jpeg2000Assets.Bytes(path);
        if (path.EndsWith(".j2k", StringComparison.Ordinal) || path.EndsWith(".j2c", StringComparison.Ordinal))
            return (file, 0, file.Length);
        for (long box = 0; ; )
        {
            ReadOnlySpan<byte> head = file.AsSpan((int)box);
            long length = BinaryPrimitives.ReadUInt32BigEndian(head);
            int start = 8;
            if (length == 1)
            {
                length = BinaryPrimitives.ReadInt64BigEndian(head[8..]);
                start = 16;
            }
            if (length == 0)
                length = file.Length - box;
            if (head[4..8].SequenceEqual("jp2c"u8))
                return (file, box + start, length - start);
            box += length;
        }
    }

    internal static CodestreamIndex Read(byte[] file, DecodeLimits? limits = null, List<DecodeWarning>? warnings = null) =>
        CodestreamReader.Read(
            ByteSource.FromMemory(file),
            0,
            file.Length,
            limits ?? DecodeLimits.Default,
            warnings ?? [],
            CancellationToken.None
        );

    internal static CodestreamIndex ReadCase(string input, List<DecodeWarning>? warnings = null)
    {
        var (file, offset, length) = Case(input);
        return CodestreamReader.Read(
            ByteSource.FromMemory(file),
            offset,
            length,
            DecodeLimits.Default,
            warnings ?? [],
            CancellationToken.None
        );
    }

    // The tile-parts in file order, from SOT to SOT by Psot alone: where each begins, where its packets do and where it
    // ends, at the latest at end. No tile-part header of the corpus holds the bytes of a SOD marker in a segment.
    internal static List<(int Tile, long Start, long Packets, long End)> TileParts(byte[] file, long offset, long end)
    {
        var parts = new List<(int, long, long, long)>();
        long position = offset + file.AsSpan((int)offset).IndexOf((ReadOnlySpan<byte>)[0xFF, 0x90, 0x00, 0x0A]);
        while (position + 12 <= end && file[position + 1] == 0x90)
        {
            ReadOnlySpan<byte> start = file.AsSpan((int)position);
            long next = position + BinaryPrimitives.ReadUInt32BigEndian(start[6..]);
            long packets = position + start.IndexOf((ReadOnlySpan<byte>)[0xFF, 0x93]) + 2;
            parts.Add((BinaryPrimitives.ReadUInt16BigEndian(start[4..]), position, packets, Math.Min(next, end)));
            position = next;
        }
        return parts;
    }

    // What components.json holds of a case's whole decode: before the palette, for a file that has one.
    internal static JsonElement StoredDecode(string id) =>
        Jpeg2000Assets
            .Decodes.Values.Where(entry => entry.GetProperty("input").GetString() == id)
            .Where(entry => !entry.TryGetProperty("reduce", out _) && !entry.TryGetProperty("area", out _))
            .MaxBy(entry => entry.TryGetProperty("stored", out _));

    // The ids of the manifest's cases with this outcome.
    internal static IEnumerable<string> Ids(string outcome) =>
        Manifest.Value.Where(row => row.Value.GetProperty("outcome").GetString() == outcome).Select(row => row.Key);

    internal static JsonElement Row(string id) => Manifest.Value[id];

    internal static string File(string id) => "jpeg2000/" + Row(id).GetProperty("input").GetString();

    private static readonly Lazy<Dictionary<string, JsonElement>> Manifest = new(() =>
    {
        using var document = JsonDocument.Parse(Jpeg2000Assets.Bytes("jpeg2000/manifest.json"));
        return document
            .RootElement.GetProperty("cases")
            .EnumerateArray()
            .ToDictionary(row => row.GetProperty("id").GetString()!, row => row.Clone());
    });
}

public class CodestreamReaderTests
{
    private static readonly byte[] TwoTiles = CodestreamBytes.Join(
        CodestreamBytes.Size(16, 8, 8, 8, 8),
        CodestreamBytes.Coding(1),
        CodestreamBytes.Quantization(1, 8)
    );

    public static TheoryData<string> DecodedCases => [.. CodestreamBytes.Ids("decode")];

    [Theory]
    [MemberData(nameof(DecodedCases))]
    public void A_corpus_file_gives_the_components_OpenJPEG_reads(string id)
    {
        JsonElement decode = CodestreamBytes.StoredDecode(id);
        CodestreamIndex index = CodestreamBytes.ReadCase(id);

        int[] image = [.. decode.GetProperty("image").EnumerateArray().Select(value => value.GetInt32())];
        Assert.Equal(new RectI(image[0], image[1], image[2] - image[0], image[3] - image[1]), index.Header.Image);
        JsonElement[] expected = [.. decode.GetProperty("components").EnumerateArray()];
        Assert.Equal(expected.Length, index.Header.Components.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            CodestreamComponent component = index.Header.Components[i];
            Assert.Equal(expected[i].GetProperty("dx").GetInt32(), component.Dx);
            Assert.Equal(expected[i].GetProperty("dy").GetInt32(), component.Dy);
            Assert.Equal(expected[i].GetProperty("prec").GetInt32(), component.Precision);
            Assert.Equal(expected[i].GetProperty("sgnd").GetInt32() != 0, component.Signed);
        }
    }

    [Theory]
    [MemberData(nameof(DecodedCases))]
    public void Every_tile_part_of_a_corpus_file_is_indexed(string id)
    {
        var (file, offset, length) = CodestreamBytes.Case(id);
        long end = Math.Min(file.Length, offset + length);
        CodestreamIndex index = CodestreamBytes.ReadCase(id);

        ILookup<int, TilePart> expected = CodestreamBytes
            .TileParts(file, offset, end)
            .ToLookup(part => part.Tile, part => new TilePart(part.Packets, part.End - part.Packets));
        for (int i = 0; i < index.Tiles.Count; i++)
            Assert.Equal(expected[i], index.Tiles[i].Parts);
        Assert.Equal(index.Header.TilesWide * index.Header.TilesHigh, index.Tiles.Count);
    }

    [Theory]
    [MemberData(nameof(DecodedCases))]
    public void Only_a_cut_corpus_file_is_reported(string id)
    {
        var warnings = new List<DecodeWarning>();
        CodestreamIndex index = CodestreamBytes.ReadCase(id, warnings);

        string[] expected =
        [
            .. CodestreamBytes.Row(id).GetProperty("warnings").EnumerateArray().Select(code => code.GetString()!),
        ];
        Assert.Equal(expected, warnings.Select(warning => warning.Code));
        Assert.Equal(expected.Contains(Jpeg2000Warnings.Truncated), index.Truncated);
    }

    [Theory]
    [InlineData("refuse-cod-block")]
    [InlineData("refuse-cod-levels")]
    [InlineData("refuse-cod-transform")]
    [InlineData("refuse-header-only")]
    [InlineData("refuse-no-tile-part")]
    [InlineData("refuse-siz-dx-zero")]
    [InlineData("refuse-siz-no-components")]
    [InlineData("refuse-siz-short")]
    [InlineData("refuse-siz-zero-tile")]
    public void A_refused_corpus_file_is_malformed(string id)
    {
        Assert.Equal("MalformedFileException", CodestreamBytes.Row(id).GetProperty("exception").GetString());
        Assert.Throws<MalformedFileException>(() => CodestreamBytes.ReadCase(id));
    }

    // MCT, MCC, MCO and CBD, in the main header and in the first tile-part's.
    [Theory]
    [InlineData(0x74)]
    [InlineData(0x75)]
    [InlineData(0x77)]
    [InlineData(0x78)]
    public void A_component_transform_of_Part_2_is_not_supported(int marker)
    {
        byte[] segment = CodestreamBytes.Segment(marker, 0, 0, 0, 0);
        byte[] main = CodestreamBytes.Join(TwoTiles, segment, CodestreamBytes.TilePart(0, 0, 1, []));
        byte[] tile = CodestreamBytes.Join(TwoTiles, CodestreamBytes.TilePart(0, 0, 1, segment));
        Assert.Throws<UnsupportedFormatException>(() => CodestreamBytes.Read(main));
        Assert.Throws<UnsupportedFormatException>(() => CodestreamBytes.Read(tile));
    }

    [Fact]
    public void Samples_over_31_bits_and_mixed_block_coders_are_not_supported()
    {
        byte[] deep = CodestreamBytes.Size(8, 8, 8, 8, 32);
        Assert.Throws<UnsupportedFormatException>(() => CodestreamBytes.Read(deep));
        foreach (byte style in new byte[] { 0x80, 0xC0 })
        {
            byte[] mixed = CodestreamBytes.Join(
                CodestreamBytes.Size(8, 8, 8, 8, 8),
                CodestreamBytes.Segment(0x52, 0, 0, 0, 1, 0, 1, 4, 4, style, 1)
            );
            Assert.Throws<UnsupportedFormatException>(() => CodestreamBytes.Read(mixed));
        }
    }

    // One flipped bit makes a comment an MCT and a PLT a CBD; the last has both block coders.
    [Theory]
    [InlineData(0x74, new byte[] { 0, 1, 2 })]
    [InlineData(0x78, new byte[] { 0, 1, 2 })]
    [InlineData(0x52, new byte[] { 0, 0, 0, 1, 0, 1, 4, 4, 0xC0, 1 })]
    public void What_is_not_supported_is_damage_once_a_tile_part_is_read(int marker, byte[] data)
    {
        var warnings = new List<DecodeWarning>();
        CodestreamIndex index = CodestreamBytes.Read(
            CodestreamBytes.Join(
                TwoTiles,
                CodestreamBytes.TilePart(0, 0, 1, [], 1, 2),
                CodestreamBytes.TilePart(1, 0, 1, CodestreamBytes.Segment(marker, data)),
                CodestreamBytes.End
            ),
            warnings: warnings
        );
        Assert.Equal(2, Assert.Single(index.Tiles[0].Parts).Length);
        Assert.Empty(index.Tiles[1].Parts);
        Assert.Equal(Jpeg2000Warnings.Damaged, Assert.Single(warnings).Code);
    }

    // ITU-T T.800 A.6: tile COC, tile COD, main COC, main COD, whatever stands first in its header.
    [Fact]
    public void A_component_takes_the_nearest_of_the_coding_segments()
    {
        byte[] BlockSegment(byte component, byte levels) => CodestreamBytes.Segment(0x53, component, 0, levels, 4, 4, 0, 1);
        byte[] StepSegment(byte component, byte exponent) =>
            CodestreamBytes.Segment(0x5D, component, 0x40, (byte)(exponent << 3));

        byte[] main = CodestreamBytes.Join(
            CodestreamBytes.Size(16, 24, 16, 8, 8, 8, 8),
            BlockSegment(1, 2),
            StepSegment(1, 12),
            CodestreamBytes.Coding(1),
            CodestreamBytes.Quantization(0, 11)
        );
        byte[] file = CodestreamBytes.Join(
            main,
            CodestreamBytes.TilePart(0, 0, 1, []),
            CodestreamBytes.TilePart(
                1,
                0,
                1,
                CodestreamBytes.Join(
                    BlockSegment(2, 4),
                    StepSegment(2, 14),
                    CodestreamBytes.Coding(3),
                    CodestreamBytes.Quantization(0, 13)
                )
            ),
            CodestreamBytes.TilePart(2, 0, 1, CodestreamBytes.Join(BlockSegment(0, 5), StepSegment(0, 15))),
            CodestreamBytes.End
        );
        CodestreamIndex index = CodestreamBytes.Read(file);

        int[][] levels =
        [
            [1, 2, 1],
            [3, 3, 4],
            [5, 2, 1],
        ];
        int[][] exponents =
        [
            [11, 12, 11],
            [13, 13, 14],
            [15, 12, 11],
        ];
        for (int tile = 0; tile < 3; tile++)
        {
            IReadOnlyList<ComponentCoding> components = index.Tiles[tile].Coding.Components;
            Assert.Equal(levels[tile], components.Select(component => component.Levels));
            Assert.Equal(exponents[tile], components.Select(component => component.Steps[0].Exponent));
        }
        Assert.Same(index.MainCoding, index.Tiles[0].Coding);
        Assert.Same(index.MainCoding.Components[0], index.MainCoding.Components[2]);
        Assert.Equal(1, index.LeastLevels);
    }

    [Fact]
    public void A_tiles_region_shift_and_progression_changes_replace_the_main_ones()
    {
        byte[] Change(byte progression) => CodestreamBytes.Segment(0x5F, 0, 0, 0, 1, 33, 0, progression);
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(16, 8, 8, 8, 8, 8),
            CodestreamBytes.Coding(1),
            CodestreamBytes.Quantization(1, 8),
            CodestreamBytes.Segment(0x5E, 0, 0, 3),
            CodestreamBytes.Segment(0x5E, 1, 0, 4),
            Change(2),
            CodestreamBytes.TilePart(0, 0, 1, []),
            CodestreamBytes.TilePart(1, 0, 2, CodestreamBytes.Join(CodestreamBytes.Segment(0x5E, 1, 0, 9), Change(3))),
            CodestreamBytes.TilePart(1, 1, 2, Change(4)),
            CodestreamBytes.End
        );
        CodestreamIndex index = CodestreamBytes.Read(file);

        Assert.Equal([3, 4], index.Tiles[0].Coding.Components.Select(component => component.RoiShift));
        Assert.Equal([3, 9], index.Tiles[1].Coding.Components.Select(component => component.RoiShift));
        // A component end of 0 stands for the one its byte cannot hold.
        Assert.Equal(
            [new ProgressionChange(0, 0, 1, 33, 16384, Jpeg2000Progression.ResolutionPosition)],
            index.Tiles[0].Coding.Changes
        );
        Assert.Equal(
            [Jpeg2000Progression.PositionComponent, Jpeg2000Progression.ComponentPosition],
            index.Tiles[1].Coding.Changes.Select(change => change.Progression)
        );
    }

    [Fact]
    public void A_derived_step_loses_one_exponent_a_halving()
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(16, 16, 16, 16, 8),
            CodestreamBytes.Segment(0x52, 0, 0, 0, 1, 0, 3, 4, 4, 0, 0),
            // Guard bits 1, exponent 1, mantissa 0x123.
            CodestreamBytes.Segment(0x5C, 0x21, 0x09, 0x23),
            CodestreamBytes.TilePart(0, 0, 1, []),
            CodestreamBytes.End
        );
        ComponentCoding coding = CodestreamBytes.Read(file).MainCoding.Components[0];

        Assert.Equal(QuantizationStyle.ScalarDerived, coding.Quantization);
        Assert.Equal(1, coding.GuardBits);
        Assert.Equal([1, 1, 1, 1, 0, 0, 0, 0, 0, 0], coding.Steps.Select(step => step.Exponent));
        Assert.All(coding.Steps, step => Assert.Equal(0x123, step.Mantissa));
    }

    [Fact]
    public void Packed_headers_of_the_main_header_go_to_their_tile_parts()
    {
        // Three pieces: 5 bytes, none and 2 bytes, cut inside a piece and inside the length of the last.
        byte[] pieces = [0, 0, 0, 5, 1, 2, 3, 4, 5, 0, 0, 0, 0, 0, 0, 0, 2, 6, 7];
        byte[] file = CodestreamBytes.Join(
            TwoTiles,
            CodestreamBytes.Segment(0x60, [7, .. pieces[15..]]),
            CodestreamBytes.Segment(0x60, [0, .. pieces[..6]]),
            CodestreamBytes.Segment(0x60, [3, .. pieces[6..15]]),
            CodestreamBytes.TilePart(1, 0, 2, [], 0x80),
            CodestreamBytes.TilePart(0, 0, 1, []),
            CodestreamBytes.TilePart(1, 1, 2, []),
            CodestreamBytes.End
        );
        CodestreamIndex index = CodestreamBytes.Read(file);

        Assert.Equal([], index.Tiles[0].PackedHeaders!);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], index.Tiles[1].PackedHeaders!);

        byte[] cut = CodestreamBytes.Join(
            TwoTiles,
            CodestreamBytes.Segment(0x60, 0, 0, 0, 0, 5, 1, 2),
            CodestreamBytes.TilePart(0, 0, 1, [])
        );
        Assert.Throws<MalformedFileException>(() => CodestreamBytes.Read(cut));
    }

    [Fact]
    public void Packed_headers_of_tile_parts_are_joined_by_their_index()
    {
        byte[] file = CodestreamBytes.Join(
            TwoTiles,
            CodestreamBytes.TilePart(
                0,
                0,
                2,
                CodestreamBytes.Join(CodestreamBytes.Segment(0x61, 4, 3, 4), CodestreamBytes.Segment(0x61, 1, 1, 2))
            ),
            CodestreamBytes.TilePart(0, 1, 2, CodestreamBytes.Segment(0x61, 0, 5)),
            CodestreamBytes.TilePart(1, 0, 1, []),
            CodestreamBytes.End
        );
        CodestreamIndex index = CodestreamBytes.Read(file);

        Assert.Equal([1, 2, 3, 4, 5], index.Tiles[0].PackedHeaders!);
        Assert.Null(index.Tiles[1].PackedHeaders);
    }

    [Fact]
    public void A_last_tile_part_of_no_length_runs_to_the_end_marker()
    {
        byte[] whole = CodestreamBytes.Join(
            TwoTiles,
            CodestreamBytes.TilePart(0, 0, 1, []),
            CodestreamBytes.TilePart(1, 0, 1, 0L, [], 1, 2, 3),
            CodestreamBytes.End
        );
        CodestreamIndex index = CodestreamBytes.Read(whole);
        Assert.Equal([new TilePart(whole.Length - 5, 3)], index.Tiles[1].Parts);
        Assert.False(index.Truncated);

        index = CodestreamBytes.Read(whole[..^2]);
        Assert.Equal([new TilePart(whole.Length - 5, 3)], index.Tiles[1].Parts);
        Assert.True(index.Truncated);
    }

    // A line feed, padding, and more of it than is looked at together.
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4094)]
    [InlineData(4095)]
    [InlineData(20_000)]
    public void Bytes_behind_the_end_marker_are_no_truncation(int count)
    {
        var warnings = new List<DecodeWarning>();
        byte[] whole = CodestreamBytes.Join(
            TwoTiles,
            CodestreamBytes.TilePart(0, 0, 1, []),
            // The comment's end marker is not the codestream's.
            CodestreamBytes.TilePart(1, 0, 1, 0L, CodestreamBytes.Segment(0x64, 0, 1, 0xFF, 0xD9), 1, 2, 3),
            CodestreamBytes.End
        );
        CodestreamIndex index = CodestreamBytes.Read([.. whole, .. new byte[count]], warnings: warnings);
        Assert.Equal([new TilePart(whole.Length - 5, 3)], index.Tiles[1].Parts);
        Assert.Empty(warnings);

        index = CodestreamBytes.Read([.. whole[..^2], .. new byte[count]]);
        Assert.Equal([new TilePart(whole.Length - 5, 3 + count)], index.Tiles[1].Parts);
        Assert.True(index.Truncated);
    }

    // The last byte of each pair is TNsot: 0 says nothing, and 1 for two tile-parts is a known writer's mistake.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 2)]
    [InlineData(1, 1)]
    public void The_announced_tile_parts_need_not_be_right(int first, int second)
    {
        byte[] file = CodestreamBytes.Join(
            TwoTiles,
            CodestreamBytes.TilePart(0, 0, first, [], 1),
            CodestreamBytes.TilePart(1, 0, 1, []),
            CodestreamBytes.TilePart(0, 1, second, [], 2),
            CodestreamBytes.End
        );
        var warnings = new List<DecodeWarning>();
        CodestreamIndex index = CodestreamBytes.Read(file, warnings: warnings);
        Assert.Equal([1L, 1L], index.Tiles[0].Parts.Select(part => part.Length));
        Assert.Empty(warnings);
    }

    [Fact]
    public void Missing_tile_parts_are_a_truncation_and_a_missing_end_marker_is_none()
    {
        byte[] first = CodestreamBytes.Join(TwoTiles, CodestreamBytes.TilePart(0, 0, 2, [], 1));
        byte[] second = CodestreamBytes.TilePart(1, 0, 1, []);
        byte[] last = CodestreamBytes.TilePart(0, 1, 2, []);

        Assert.False(CodestreamBytes.Read(CodestreamBytes.Join(first, second, last)).Truncated);
        Assert.True(CodestreamBytes.Read(CodestreamBytes.Join(first, second, CodestreamBytes.End)).Truncated);
        Assert.True(CodestreamBytes.Read(CodestreamBytes.Join(first, last, CodestreamBytes.End)).Truncated);
        // Cut in the header of the last tile-part, and in its packets.
        Assert.Single(CodestreamBytes.Read(CodestreamBytes.Join(first, second, last[..13])).Tiles[0].Parts);
        CodestreamIndex index = CodestreamBytes.Read(first[..^1]);
        Assert.True(index.Truncated);
        Assert.Equal(0, Assert.Single(index.Tiles[0].Parts).Length);
    }

    public static TheoryData<string, byte[]> DamagedTileParts =>
        new()
        {
            { "a tile the picture does not have", CodestreamBytes.TilePart(2, 0, 1, []) },
            { "a tile-part out of turn", CodestreamBytes.TilePart(1, 1, 2, []) },
            { "a tile-part shorter than its header", CodestreamBytes.TilePart(1, 0, 1, 13L, []) },
            { "a tile-part that ends inside a segment", CodestreamBytes.TilePart(1, 0, 1, 16L, [0xFF, 0x64, 0, 9, 1]) },
            { "a tile-part without packets or their marker", CodestreamBytes.TilePart(1, 0, 1, 18L, [0xFF, 0x64, 0, 4, 0, 0]) },
            { "a coding segment that is too short", CodestreamBytes.TilePart(1, 0, 1, CodestreamBytes.Segment(0x52, 0)) },
            { "a main header's segment", CodestreamBytes.TilePart(1, 0, 1, CodestreamBytes.Segment(0x60, 0, 0, 0, 0, 0)) },
            {
                "the same packed headers twice",
                CodestreamBytes.TilePart(
                    1,
                    0,
                    1,
                    CodestreamBytes.Join(CodestreamBytes.Segment(0x61, 0, 1), CodestreamBytes.Segment(0x61, 0, 1))
                )
            },
            { "no marker", [0x12, 0x34, 0x56] },
        };

    [Theory]
    [MemberData(nameof(DamagedTileParts))]
    public void Damage_ends_the_reading_and_keeps_the_tiles_before_it(string what, byte[] damaged)
    {
        byte[] whole = CodestreamBytes.TilePart(0, 0, 1, [], 1, 2);
        var warnings = new List<DecodeWarning>();
        CodestreamIndex index = CodestreamBytes.Read(
            CodestreamBytes.Join(TwoTiles, whole, damaged, CodestreamBytes.End, new byte[16]),
            warnings: warnings
        );
        Assert.Equal(2, Assert.Single(index.Tiles[0].Parts).Length);
        Assert.True(index.Tiles[1].Parts.Count == 0, what);
        Assert.Equal(Jpeg2000Warnings.Damaged, Assert.Single(warnings).Code);

        Assert.Throws<MalformedFileException>(() =>
            CodestreamBytes.Read(CodestreamBytes.Join(TwoTiles, damaged, CodestreamBytes.End, new byte[16]))
        );
    }

    [Fact]
    public void Skipped_segments_cost_nothing_and_their_contents_do_not_matter()
    {
        byte[] skipped = CodestreamBytes.Join(
            CodestreamBytes.Segment(0x64, [0, 1, .. new byte[5000]]),
            CodestreamBytes.Segment(0x63, 1),
            CodestreamBytes.Segment(0x55, 9),
            CodestreamBytes.Segment(0x57, 9),
            CodestreamBytes.Segment(0x58, 9),
            CodestreamBytes.Segment(0x50, 9),
            CodestreamBytes.Segment(0x59, 9),
            CodestreamBytes.Segment(0x6F, 9),
            [0xFF, 0x30]
        );
        byte[] file = CodestreamBytes.Join(
            TwoTiles,
            skipped,
            CodestreamBytes.TilePart(0, 0, 1, skipped),
            CodestreamBytes.TilePart(1, 0, 1, []),
            CodestreamBytes.End
        );
        var warnings = new List<DecodeWarning>();
        CodestreamIndex index = CodestreamBytes.Read(file, new DecodeLimits { MaxMetadataBytes = 0 }, warnings);
        Assert.Empty(warnings);
        Assert.All(index.Tiles, tile => Assert.Single(tile.Parts));
    }

    public static TheoryData<string, byte[], byte[]> KeptSegments =>
        new()
        {
            { "PPM", CodestreamBytes.Segment(0x60, 0, 0, 0, 0, 0), [] },
            { "POC", CodestreamBytes.Segment(0x5F, 0, 0, 0, 1, 1, 1, 0), [] },
            { "COC", CodestreamBytes.Segment(0x53, 0, 0, 1, 4, 4, 0, 1), [] },
            { "QCC", CodestreamBytes.Segment(0x5D, 0, 0x40, 8, 8, 8, 8), [] },
            { "RGN", CodestreamBytes.Segment(0x5E, 0, 0, 1), [] },
            { "PPT", [], CodestreamBytes.Segment(0x61, 0, 0) },
            { "a tile's COD", [], CodestreamBytes.Coding(1) },
            { "a tile's QCD", [], CodestreamBytes.Quantization(1, 8) },
        };

    [Theory]
    [MemberData(nameof(KeptSegments))]
    public void Kept_segments_are_held_to_the_metadata_limit(string what, byte[] main, byte[] tile)
    {
        byte[] file = CodestreamBytes.Join(
            TwoTiles,
            main,
            CodestreamBytes.TilePart(0, 0, 1, tile),
            CodestreamBytes.TilePart(1, 0, 1, []),
            CodestreamBytes.End
        );
        Assert.True(CodestreamBytes.Read(file, new DecodeLimits { MaxMetadataBytes = 1000 }).Tiles.Count == 2, what);
        Assert.Throws<ImageLimitExceededException>(() => CodestreamBytes.Read(file, new DecodeLimits { MaxMetadataBytes = 50 }));
    }

    [Fact]
    public void A_tiles_own_coding_is_charged_for_every_component()
    {
        // 16,384 components: the two references a tile's COD needs a component, 131,072 bytes, are not in the file.
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(16, 8, 8, 8, [.. Enumerable.Repeat((byte)8, 16384)]),
            CodestreamBytes.Coding(1),
            CodestreamBytes.Quantization(1, 8),
            CodestreamBytes.TilePart(0, 0, 1, CodestreamBytes.Coding(1)),
            CodestreamBytes.TilePart(1, 0, 1, []),
            CodestreamBytes.End
        );
        Assert.Equal(16384, CodestreamBytes.Read(file).Tiles[0].Coding.Components.Count);
        Assert.Throws<ImageLimitExceededException>(() =>
            CodestreamBytes.Read(file, new DecodeLimits { MaxMetadataBytes = 100_000 })
        );
    }

    // The index holds about 500 bytes for each such tile, whose segment has 7 in the file.
    [Fact]
    public void A_tiles_own_coding_is_charged_for_what_holds_it()
    {
        byte[] file = CodestreamBytes.Join([
            CodestreamBytes.Size(100, 100, 10, 10, 8),
            CodestreamBytes.Coding(1),
            CodestreamBytes.Quantization(1, 8),
            .. Enumerable
                .Range(0, 100)
                .Select(tile => CodestreamBytes.TilePart(tile, 0, 1, CodestreamBytes.Segment(0x5E, 0, 0, 1))),
            CodestreamBytes.End,
        ]);
        Assert.Equal(100, CodestreamBytes.Read(file, new DecodeLimits { MaxMetadataBytes = 100_000 }).Tiles.Count);
        Assert.Throws<ImageLimitExceededException>(() =>
            CodestreamBytes.Read(file, new DecodeLimits { MaxMetadataBytes = 100 * 500 })
        );
    }

    [Fact]
    public void Packed_headers_in_many_tile_parts_are_joined_once()
    {
        const int Parts = 200;
        const int Bytes = 10_000;
        byte[] file = CodestreamBytes.Join([
            CodestreamBytes.Size(8, 8, 8, 8, 8),
            CodestreamBytes.Coding(1),
            CodestreamBytes.Quantization(1, 8),
            .. Enumerable
                .Range(0, Parts)
                .Select(part =>
                    CodestreamBytes.TilePart(
                        0,
                        part,
                        0,
                        CodestreamBytes.Segment(0x61, [0, .. Enumerable.Repeat((byte)part, Bytes)])
                    )
                ),
            CodestreamBytes.End,
        ]);
        long before = GC.GetAllocatedBytesForCurrentThread();
        CodestreamIndex index = CodestreamBytes.Read(file);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(Enumerable.Range(0, Parts * Bytes).Select(i => (byte)(i / Bytes)), index.Tiles[0].PackedHeaders!);
        // Each segment as it is read and all of them together.
        Assert.InRange(allocated, 0, 3L * Parts * Bytes);
    }

    [Fact]
    public void The_pictures_size_is_checked_before_its_components()
    {
        byte[] header = CodestreamBytes.Size(300, 200, 300, 200, [.. Enumerable.Repeat((byte)8, 16384)]);
        Refuse();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Refuse();
        // Twice the segment's bytes; the 16384 components would take 262144.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 2 * header.Length);

        void Refuse() =>
            Assert.Throws<ImageLimitExceededException>(() => CodestreamBytes.Read(header, new DecodeLimits { MaxWidth = 299 }));
    }

    [Fact]
    public void Tiles_wider_than_an_int_cover_the_picture_once()
    {
        byte[] file = CodestreamBytes.Join(
            CodestreamBytes.Size(20, 30, -1, -1, 8),
            CodestreamBytes.Coding(0),
            CodestreamBytes.Quantization(0, 8),
            CodestreamBytes.TilePart(0, 0, 1, []),
            CodestreamBytes.End
        );
        CodestreamHeader header = CodestreamBytes.Read(file).Header;
        Assert.Equal((1, 1), (header.TilesWide, header.TilesHigh));
        Assert.Equal(new RectI(0, 0, 20, 30), header.TileArea(0));
    }

    [Fact]
    public void More_than_65535_tiles_and_a_misplaced_first_tile_are_malformed()
    {
        Assert.Throws<MalformedFileException>(() => CodestreamBytes.Read(CodestreamBytes.Size(256, 256, 1, 1, 8)));
        byte[] outside = CodestreamBytes.Size(20, 20, 8, 8, 8);
        // XTOsiz is past XOsiz.
        outside[37] = 1;
        Assert.Throws<MalformedFileException>(() => CodestreamBytes.Read(outside));
    }

    // 9,361 changes are the most of one segment; OpenJPEG takes 31 in all.
    [Fact]
    public void Progression_changes_are_bounded_by_the_metadata_limit_alone()
    {
        byte[] change = [0, 0, 0, 1, 1, 1, 0];
        byte[] segment = CodestreamBytes.Segment(0x5F, [.. Enumerable.Repeat(change, 9361).SelectMany(entry => entry)]);
        byte[] file = CodestreamBytes.Join(TwoTiles, segment, CodestreamBytes.TilePart(0, 0, 1, segment));
        CodestreamIndex index = CodestreamBytes.Read(file);
        Assert.Equal(9361, index.MainCoding.Changes.Count);
        Assert.Equal(9361, index.Tiles[0].Coding.Changes.Count);
        // Each is held as six numbers of four bytes.
        Assert.Throws<ImageLimitExceededException>(() =>
            CodestreamBytes.Read(file, new DecodeLimits { MaxMetadataBytes = 2 * 9361 * 24 })
        );
    }

    // 16,384 components of 33 resolutions: 540,672 in a tile, and 2^24 are 31 such tiles.
    [Fact]
    public void Tiles_times_components_times_resolutions_are_bounded()
    {
        byte[] File(int tiles, int levels = 32) =>
            CodestreamBytes.Join([
                CodestreamBytes.Size(8, 4, 1, 1, [.. Enumerable.Repeat((byte)8, 16384)]),
                CodestreamBytes.Coding(levels),
                CodestreamBytes.Quantization(levels, 8),
                .. Enumerable.Range(0, tiles).Select(tile => CodestreamBytes.TilePart(tile, 0, 1, [], 0)),
            ]);
        Assert.Equal(32, CodestreamBytes.Read(File(31)).LeastLevels);
        Assert.Throws<ImageLimitExceededException>(() => CodestreamBytes.Read(File(32)));
        // A caller's lower limit on pixels bounds them too, but not to under 65,536.
        Assert.Throws<ImageLimitExceededException>(() =>
            CodestreamBytes.Read(File(2), new DecodeLimits { MaxPixels = 16 * 1_000_000 })
        );
        Assert.Equal(0, CodestreamBytes.Read(File(4, 0), new DecodeLimits { MaxPixels = 32 }).LeastLevels);
        Assert.Throws<ImageLimitExceededException>(() => CodestreamBytes.Read(File(5, 0), new DecodeLimits { MaxPixels = 32 }));
    }

    [Fact]
    public void The_resolutions_of_a_tiles_own_coding_and_its_changes_count()
    {
        byte[] change = [0, 0, 0, 0, 1, 1, 0, 0, 0];
        byte[] File(int levels, int changes) =>
            CodestreamBytes.Join(
                CodestreamBytes.Size(8, 8, 8, 8, [.. Enumerable.Repeat((byte)8, 16384)]),
                CodestreamBytes.Coding(0),
                CodestreamBytes.Quantization(0, 8),
                CodestreamBytes.TilePart(
                    0,
                    0,
                    1,
                    [
                        .. CodestreamBytes.Coding(levels),
                        .. CodestreamBytes.Segment(0x5F, [.. Enumerable.Repeat(change, changes).SelectMany(entry => entry)]),
                    ]
                )
            );
        // 128 changes count as laying the tile out once more, and as 16 resolutions besides.
        Assert.Equal(3967, CodestreamBytes.Read(File(31, 3967)).Tiles[0].Coding.Changes.Count);
        Assert.Throws<ImageLimitExceededException>(() => CodestreamBytes.Read(File(32, 3967)));
        Assert.Throws<ImageLimitExceededException>(() => CodestreamBytes.Read(File(31, 3968)));
    }

    // Every tile goes over all of them, whether they select any of its packets or not: these name a resolution no tile has.
    [Fact]
    public void Progression_changes_count_in_every_tile()
    {
        byte[] change = [1, 0, 0, 1, 2, 1, 0];
        byte[] tiles = CodestreamBytes.Join([
            .. Enumerable
                .Range(0, 255 * 255)
                .Select(tile =>
                {
                    byte[] part = CodestreamBytes.TilePart(0, 0, 1, [], 0);
                    BinaryPrimitives.WriteUInt16BigEndian(part.AsSpan(4), (ushort)tile);
                    return part;
                }),
        ]);
        byte[] File(int changes) =>
            CodestreamBytes.Join(
                CodestreamBytes.Size(255, 255, 1, 1, 8),
                CodestreamBytes.Coding(0),
                CodestreamBytes.Quantization(0, 8),
                CodestreamBytes.Segment(0x5F, [.. Enumerable.Repeat(change, changes).SelectMany(entry => entry)]),
                tiles
            );
        // 2^24 are 258 resolutions a tile, of which it has one; 128 changes count as 17.
        Assert.Equal(1942, CodestreamBytes.Read(File(1942)).Tiles[^1].Coding.Changes.Count);
        Assert.Throws<ImageLimitExceededException>(() => CodestreamBytes.Read(File(1943)));
    }

    // The second tile's coding is read before the damage behind it.
    [Fact]
    public void The_levels_of_a_tile_that_is_lost_do_not_hold_the_others_back()
    {
        CodestreamIndex index = CodestreamBytes.Read(
            CodestreamBytes.Join(
                TwoTiles,
                CodestreamBytes.TilePart(0, 0, 1, []),
                CodestreamBytes.TilePart(
                    1,
                    0,
                    1,
                    CodestreamBytes.Join(CodestreamBytes.Coding(0), CodestreamBytes.Segment(0x5C, 0x43))
                )
            )
        );
        Assert.Equal(1, index.LeastLevels);
    }

    [Fact]
    public void A_codestream_inside_a_file_is_read_where_it_stands()
    {
        byte[] stream = CodestreamBytes.Join(
            TwoTiles,
            CodestreamBytes.TilePart(0, 0, 1, [], 7),
            CodestreamBytes.TilePart(1, 0, 1, [], 8),
            CodestreamBytes.End
        );
        byte[] file = CodestreamBytes.Join(new byte[100], stream, new byte[50]);
        CodestreamIndex Read(long length) =>
            CodestreamReader.Read(ByteSource.FromMemory(file), 100, length, DecodeLimits.Default, [], default);

        Assert.Equal(8, file[Assert.Single(Read(stream.Length).Tiles[1].Parts).Offset]);
        Assert.False(Read(long.MaxValue).Truncated);
        Assert.True(Read(stream.Length - 3).Truncated);
        Assert.Equal(0, Assert.Single(Read(stream.Length - 3).Tiles[1].Parts).Length);
    }

    [Fact]
    public void Every_segment_is_a_checkpoint()
    {
        byte[] file = CodestreamBytes.Join(
            TwoTiles,
            CodestreamBytes.TilePart(0, 0, 1, CodestreamBytes.Segment(0x64, 0)),
            CodestreamBytes.TilePart(1, 0, 1, []),
            CodestreamBytes.End
        );
        using var cancellation = new CancellationTokenSource();
        var values = new List<long>();
        long cancelAt = long.MaxValue;
        Jpeg2000Checkpoints.Hook = (checkpoint, value) =>
        {
            Assert.Equal(Jpeg2000Checkpoint.Marker, checkpoint);
            values.Add(value);
            if (value == cancelAt)
                cancellation.Cancel();
        };
        try
        {
            CodestreamBytes.Read(file);
            // SIZ, COD, QCD, the first SOT ends them; SOT, COM, SOD; SOT, SOD; EOC.
            Assert.Equal(Enumerable.Range(0, 10).Select(value => (long)value), values);

            values.Clear();
            cancelAt = 5;
            Assert.Throws<OperationCanceledException>(() =>
                CodestreamReader.Read(ByteSource.FromMemory(file), 0, file.Length, DecodeLimits.Default, [], cancellation.Token)
            );
            Assert.Equal(6, values.Count);
        }
        finally
        {
            Jpeg2000Checkpoints.Hook = null;
        }
    }

    [Theory]
    [InlineData("order-rpcl-subsampled")]
    [InlineData("progression-change")]
    [InlineData("markers-plt-tlm")]
    [InlineData("tile-parts-r")]
    [InlineData("roi")]
    public void Damaged_headers_fail_only_as_format_errors(string id)
    {
        byte[] file = CodestreamBytes.Case(id).File;
        int headers = file.AsSpan().LastIndexOf((ReadOnlySpan<byte>)[0xFF, 0x90, 0x00, 0x0A]) + 40;
        var random = new Random(headers);
        for (int position = 0; position < Math.Min(headers, 1500); position++)
        {
            byte[] damaged = [.. file];
            damaged[position] = position % 3 == 0 ? (byte)0xFF : (byte)random.Next(256);
            ReadTolerantly(damaged);
            ReadTolerantly(file[..position]);
        }

        static void ReadTolerantly(byte[] file)
        {
            try
            {
                CodestreamIndex index = CodestreamBytes.Read(file);
                Assert.Contains(index.Tiles, tile => tile.Parts.Count > 0);
                foreach (TilePart part in index.Tiles.SelectMany(tile => tile.Parts))
                    Assert.True(part.Offset >= 0 && part.Length >= 0 && part.Offset + part.Length <= file.Length);
            }
            catch (FileFormatException) { }
        }
    }
}
