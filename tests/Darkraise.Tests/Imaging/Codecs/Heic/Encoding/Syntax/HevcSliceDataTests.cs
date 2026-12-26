using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Syntax;

public class HevcSliceDataTests
{
    public static TheoryData<string> Traced() => HeicEncodeCorpus.Ids(row => row.Ctus is not null);

    [Theory]
    [MemberData(nameof(Traced))]
    public void The_traced_decisions_code_the_reference_slice(string id)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        HevcEncoderInput input = HeicEncodeCorpus.Input(row);
        var picture = new HevcEncoderPicture(input, row.Settings);
        var output = new HevcBitWriter();
        HevcParameterSets.WriteSliceHeader(output, input, row.Settings);
        byte[] contexts = new byte[HevcContexts.Count];
        HevcContexts.Initialize(contexts, row.Qp);
        var writer = new HevcCabacWriter(output, contexts);
        var ctu = new HevcCtu();

        IReadOnlyList<HevcCtuRecord> records = HevcEncodeTrace.Ctus(row.Ctus!);
        Assert.Equal(picture.WidthInCtus * picture.HeightInCtus, records.Count);
        for (int i = 0; i < records.Count; i++)
        {
            Fill(picture, ctu, records[i]);
            HevcEncoderSyntax.CodingTreeUnit(ref writer, picture, ctu);
            writer.Terminate(i == records.Count - 1 ? 1 : 0);
            Assert.True(Match(records[i].ContextsAfter, contexts), $"The contexts differ after CTU {i} at {ctu.X}, {ctu.Y}.");
        }

        writer.Finish();
        Assert.Equal(HeicEncodeCorpus.Slice(row), output.ToNalUnit(HevcNalTypes.IdrWRadl));
    }

    // The last CU of a picture of 32x32, 16 samples a side, whose left neighbour is deeper: split_cu_flag with one deeper
    // neighbour, then a mode outside the candidates 26, 0 and 1: 20 less the two below it. No block has a level.
    [Fact]
    public void A_unit_codes_the_split_flag_by_its_neighbours_and_a_remaining_mode()
    {
        HevcEncoderPicture picture = Picture(32, 32, 8, true);
        Set(picture, 0, 0, 16, 2, 0);
        Set(picture, 16, 0, 16, 2, 0);
        Set(picture, 0, 16, 16, 3, 26);
        Set(picture, 16, 16, 16, 2, 20);
        Assert.Equal(["3:0", "10:0", "18/5", "11:0", "21:0", "21:0", "17:0"], Bins(picture, new HevcCtu())[^7..]);
    }

    [Fact]
    public void A_block_past_the_picture_edge_codes_no_split_flag()
    {
        HevcEncoderPicture picture = Picture(8, 8, 8, false);
        Set(picture, 0, 0, 8, 3, 1);
        Assert.Equal(["1:0", "6:1", "10:1", "2/2", "17:0"], Bins(picture, new HevcCtu()));
    }

    // The four units of an NxN CU at the picture's corner, modes 26, 26, 1 and 34. Their candidates are {0, 1, 26},
    // {26, 1, 0}, {1, 26, 0} and {1, 26, 0}.
    [Fact]
    public void The_flags_of_four_units_come_before_their_indexes()
    {
        HevcEncoderPicture picture = Picture(8, 8, 8, true);
        int[] modes = [26, 26, 1, 34];
        for (int i = 0; i < 4; i++)
        {
            picture.CellAt((i & 1) * 4, (i >> 1) * 4) = new HevcCell
            {
                Depth = 3,
                TransformDepth = 4,
                IsSplit = true,
                LumaMode = (byte)modes[i],
            };
        }

        Assert.Equal(
            ["6:0", "10:1", "10:1", "10:1", "10:0", "3/2", "0/1", "0/1", "31/5", "11:0"],
            Bins(picture, new HevcCtu()).SkipWhile(bin => bin != "6:0").Take(10)
        );
    }

    [Theory]
    [InlineData(6, 1, "10:0,4/5")]
    [InlineData(0, 1, "10:1,2/2")]
    public void One_unit_codes_its_flag_and_its_index_together(int mode, int other, string expected)
    {
        var sink = new HevcRecordingSink();
        HevcEncoderSyntax.LumaMode(ref sink, mode, [26, 0, other]);
        Assert.Equal(expected.Split(','), sink.Bins);
    }

    // The CU of an 8x8 picture follows its SAO syntax with the part mode 6:1. Offsets -6, 0, 7 and 1, their signs, band 21.
    [Theory]
    [InlineData(8, "126/7,0/1,127/7,2/2")]
    [InlineData(10, "126/7,0/1,254/8,2/2")]
    public void A_band_offset_ends_with_a_zero_below_the_depths_maximum(int depth, string offsets)
    {
        HevcEncoderPicture picture = Picture(8, 8, depth, false);
        Set(picture, 0, 0, 8, 3, 1);
        var ctu = new HevcCtu();
        ctu.Sao[0] = new HevcSaoParameters
        {
            Type = HevcSaoParameters.Band,
            BandPosition = 21,
            Offset0 = -6,
            Offset2 = 7,
            Offset3 = 1,
        };
        Assert.Equal(
            ["1:1", "0/1", .. offsets.Split(','), "1/1", "0/1", "0/1", "21/5"],
            Bins(picture, ctu).TakeWhile(bin => bin != "6:1")
        );
    }

    [Fact]
    public void Edge_offsets_code_no_signs_and_the_second_chroma_component_no_type_or_class()
    {
        HevcEncoderPicture picture = Picture(8, 8, 8, true);
        Set(picture, 0, 0, 8, 3, 1);
        var ctu = new HevcCtu();
        for (int c = 1; c < 3; c++)
        {
            ctu.Sao[c] = new HevcSaoParameters
            {
                Type = HevcSaoParameters.Edge,
                EdgeClass = 2,
                Offset0 = c,
                Offset3 = -2,
            };
        }

        Assert.Equal(
            ["1:0", "1:1", "1/1", "2/2", "0/1", "0/1", "6/3", "2/2", "6/3", "0/1", "0/1", "6/3"],
            Bins(picture, ctu).TakeWhile(bin => bin != "6:1")
        );
    }

    [Theory]
    [InlineData(true, false, "0:1")]
    [InlineData(false, true, "0:0,0:1")]
    public void A_merged_CTU_codes_its_merge_flags_alone(bool left, bool up, string expected)
    {
        HevcEncoderPicture picture = Picture(128, 128, 8, true);
        Set(picture, 64, 64, 64, 1, 1);
        var ctu = new HevcCtu
        {
            X = 64,
            Y = 64,
            MergeLeft = left,
            MergeUp = up,
        };
        Assert.Equal(expected.Split(','), Bins(picture, ctu).TakeWhile(bin => bin.StartsWith("0:", StringComparison.Ordinal)));
    }

    // Every record's cells and choices, at their place in the picture.
    private static void Fill(HevcEncoderPicture picture, HevcCtu ctu, HevcCtuRecord record)
    {
        ctu.X = record.X;
        ctu.Y = record.Y;
        ctu.MergeLeft = record.MergeLeft;
        ctu.MergeUp = record.MergeUp;
        record.Sao.CopyTo(ctu.Sao, 0);
        short[][] levels = [ctu.LevelsY, ctu.LevelsCb, ctu.LevelsCr];
        for (int c = 0; c < record.Levels.Length; c++)
            record.Levels[c].CopyTo(levels[c], 0);
        for (int i = 0; i < record.Cells.Length; i++)
        {
            int perRow = record.Width / 4;
            picture.CellAt(record.X + (i % perRow * 4), record.Y + (i / perRow * 4)) = record.Cells[i];
        }
    }

    // The trace holds 0xff for the states an intra slice of Kvazaar does not have.
    private static bool Match(byte[] traced, byte[] contexts) =>
        traced.Zip(contexts).All(pair => pair.First == 0xff || pair.First == pair.Second);

    private static HevcEncoderPicture Picture(int width, int height, int depth, bool hasChroma)
    {
        ushort[]? chroma = hasChroma ? new ushort[width * height / 4] : null;
        return new HevcEncoderPicture(
            HevcEncoderInput.Whole(width, height, new ushort[width * height], chroma, chroma),
            new HevcEncoderSettings(depth, 26, HevcSearchEffort.Fast)
        );
    }

    private static void Set(HevcEncoderPicture picture, int x, int y, int size, byte depth, byte mode)
    {
        for (int dy = 0; dy < size; dy += 4)
        {
            for (int dx = 0; dx < size; dx += 4)
            {
                picture.CellAt(x + dx, y + dy) = new HevcCell
                {
                    Depth = depth,
                    TransformDepth = depth,
                    LumaMode = mode,
                };
            }
        }
    }

    private static List<string> Bins(HevcEncoderPicture picture, HevcCtu ctu)
    {
        var sink = new HevcRecordingSink();
        HevcEncoderSyntax.CodingTreeUnit(ref sink, picture, ctu);
        return sink.Bins;
    }
}
