using System.Text.Json;
using Darkraise.Imaging.Codecs.Heic.Hevc.Intra;
using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// intra.json: HM's xPredIntraPlanar, xPredIntraAng and xDCPredFiltering for all 35 modes, luma at 4 to 32 (boundary
// filters on) and chroma at 4 to 16, depths 8 and 10, from smooth and random unfiltered references, at every width. Substitution,
// reference filtering and the chroma mode table are checked against values worked out from H.265 by hand.
public sealed class IntraVectorTests
{
    public static TheoryData<int> IntraCases => HevcVectors.Indexes("intra");

    [Theory]
    [MemberData(nameof(IntraCases))]
    public void Prediction_matches_HM(int index)
    {
        JsonElement vector = HevcVectors.Load("intra")[index];
        JsonElement input = vector.GetProperty("in");
        int size = input.GetProperty("size").GetInt32();
        int[] above = HevcVectors.Int16s(input.GetProperty("above"));
        int[] left = HevcVectors.Int16s(input.GetProperty("left"));
        ushort[] line = new ushort[HevcIntraReferences.Length(size)];
        line[2 * size] = (ushort)input.GetProperty("corner").GetInt32();
        for (int i = 0; i < 2 * size; i++)
        {
            line[(2 * size) - 1 - i] = (ushort)left[i];
            line[(2 * size) + 1 + i] = (ushort)above[i];
        }

        // A stride wider than the block, so a row written past its width or a column/row swap shows.
        int stride = size + 3;
        int[] expected = HevcVectors.Int16s(vector.GetProperty("out").GetProperty("predicted"));
        foreach (SimdWidth width in HevcVectors.Widths)
        {
            ushort[] target = new ushort[stride * size];
            using (HevcSimd.Force(width))
            {
                HevcIntraPredictor.Predict(
                    line,
                    target,
                    stride,
                    int.Log2(size),
                    input.GetProperty("mode").GetInt32(),
                    input.GetProperty("chroma").GetInt32() == 0,
                    input.GetProperty("depth").GetInt32()
                );
            }

            int[] predicted = new int[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                    predicted[(y * size) + x] = target[(y * stride) + x];
                Assert.All(target.AsSpan((y * stride) + size, 3).ToArray(), v => Assert.Equal(0, v));
            }

            Assert.True(expected.AsSpan().SequenceEqual(predicted), $"the {width} path differs from HM");
        }
    }

    [Fact]
    public void Intra_vectors_cover_every_mode_size_channel_and_depth()
    {
        var seen = HevcVectors
            .Load("intra")
            .Select(v => v.GetProperty("in"))
            .Select(i =>
                (
                    i.GetProperty("size").GetInt32(),
                    i.GetProperty("chroma").GetInt32(),
                    i.GetProperty("mode").GetInt32(),
                    i.GetProperty("depth").GetInt32()
                )
            )
            .ToHashSet();
        for (int mode = 0; mode < HevcIntraPredictor.Modes; mode++)
        {
            foreach (int depth in (int[])[8, 10])
            {
                foreach (int size in (int[])[4, 8, 16, 32])
                    Assert.Contains((size, 0, mode, depth), seen);
                foreach (int size in (int[])[4, 8, 16])
                    Assert.Contains((size, 1, mode, depth), seen);
            }
        }
    }

    // 8.4.4.2.2: the first sample takes the first available one; each later gap takes its predecessor.
    [Fact]
    public void Substitution_fills_gaps_in_line_order()
    {
        ushort[] line = [0, 0, 7, 0, 9, 0, 0, 0, 3];
        bool[] available = [false, false, true, false, true, false, false, false, true];

        HevcIntraReferences.Substitute(line, available, 8);

        Assert.Equal([7, 7, 7, 7, 9, 9, 9, 9, 3], line);
    }

    [Theory]
    [InlineData(8, 128)]
    [InlineData(10, 512)]
    public void Substitution_without_neighbours_is_mid_grey(int depth, int expected)
    {
        ushort[] line = new ushort[17];
        line[3] = 99;

        HevcIntraReferences.Substitute(line, new bool[17], depth);

        Assert.All(line, v => Assert.Equal(expected, v));
    }

    // filterFlag: luma only, never DC or 4x4; minDistVerHor > intraHorVerDistThres (8x8: 7, 16x16: 1, 32x32: 0).
    [Theory]
    [InlineData(0, 3, true, true)]
    [InlineData(0, 2, true, false)]
    [InlineData(1, 4, true, false)]
    [InlineData(2, 3, true, true)]
    [InlineData(18, 3, true, true)]
    [InlineData(17, 3, true, false)]
    [InlineData(9, 4, true, false)]
    [InlineData(8, 4, true, true)]
    [InlineData(10, 5, true, false)]
    [InlineData(25, 5, true, true)]
    [InlineData(0, 3, false, false)]
    [InlineData(2, 5, false, false)]
    public void Filter_decision_follows_the_distance_thresholds(int mode, int log2Size, bool luma, bool expected) =>
        Assert.Equal(expected, HevcIntraReferences.ShouldFilter(mode, log2Size, luma));

    [Fact]
    public void Normal_filter_is_1_2_1_with_both_ends_kept()
    {
        ushort[] line = [10, 20, 40, 0, 100, 60, 30, 30, 90, 0, 0, 0, 0, 0, 0, 0, 255];
        ushort[] filtered = new ushort[line.Length];

        HevcIntraReferences.Filter(line, filtered, 2, strong: false);

        Assert.Equal(10, filtered[0]);
        Assert.Equal((10 + 40 + 40 + 2) >> 2, filtered[1]);
        Assert.Equal((0 + 200 + 60 + 2) >> 2, filtered[4]);
        Assert.Equal((30 + 60 + 90 + 2) >> 2, filtered[7]);
        Assert.Equal((0 + 0 + 255 + 2) >> 2, filtered[15]);
        Assert.Equal(255, filtered[16]);
    }

    // biIntFlag and the strong filter for 32x32: two straight lines from the corner to p[-1][63] and p[63][-1].
    [Fact]
    public void Strong_smoothing_interpolates_from_the_corner()
    {
        const int Size = 32;
        ushort[] line = new ushort[HevcIntraReferences.Length(Size)];
        for (int i = 0; i <= 2 * Size; i++)
            line[i] = (ushort)(300 - (2 * i));
        for (int x = 0; x < 2 * Size; x++)
            line[(2 * Size) + 1 + x] = (ushort)(172 + (3 * (x + 1)) + (x % 2));

        Assert.True(HevcIntraReferences.UseStrongSmoothing(line, 5, 10));
        Assert.False(HevcIntraReferences.UseStrongSmoothing(line, 4, 10));
        line[Size] += 32;
        Assert.False(HevcIntraReferences.UseStrongSmoothing(line, 5, 10));
        line[Size] -= 32;

        ushort[] filtered = new ushort[line.Length];
        HevcIntraReferences.Filter(line, filtered, 5, strong: true);

        int corner = line[2 * Size];
        int bottomLeft = line[0];
        int topRight = line[4 * Size];
        for (int y = 0; y < (2 * Size) - 1; y++)
            Assert.Equal(((63 - y) * corner + ((y + 1) * bottomLeft) + 32) >> 6, filtered[(2 * Size) - 1 - y]);
        for (int x = 0; x < (2 * Size) - 1; x++)
            Assert.Equal(((63 - x) * corner + ((x + 1) * topRight) + 32) >> 6, filtered[(2 * Size) + 1 + x]);
        Assert.Equal(corner, filtered[2 * Size]);
        Assert.Equal(bottomLeft, filtered[0]);
        Assert.Equal(topRight, filtered[4 * Size]);
    }

    // Table 8-2 for 4:2:0.
    [Theory]
    [InlineData(0, 5, 0)]
    [InlineData(0, 0, 34)]
    [InlineData(1, 5, 26)]
    [InlineData(1, 26, 34)]
    [InlineData(2, 5, 10)]
    [InlineData(2, 10, 34)]
    [InlineData(3, 5, 1)]
    [InlineData(3, 1, 34)]
    [InlineData(4, 17, 17)]
    [InlineData(4, 0, 0)]
    public void Chroma_mode_follows_table_8_2(int chromaPredMode, int lumaMode, int expected) =>
        Assert.Equal(expected, HevcIntraPredictor.ChromaMode(chromaPredMode, lumaMode));
}
