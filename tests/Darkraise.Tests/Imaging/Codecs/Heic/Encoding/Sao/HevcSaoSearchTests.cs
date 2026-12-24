using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;
using Darkraise.Imaging.Codecs.Heic.Hevc.Syntax;
using Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Residual;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Sao;

public class HevcSaoSearchTests
{
    public static TheoryData<string> Traced() => HeicEncodeCorpus.Ids(row => row.Ctus is not null);

    [Theory]
    [MemberData(nameof(Traced))]
    public void Every_CTU_is_deblocked_and_offset_as_in_the_trace(string id)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        IReadOnlyList<HevcCtuRecord> records = HevcEncodeTrace.Ctus(row.Ctus!);
        HevcKernelTraces.AtEveryWidth(() =>
        {
            var picture = new HevcEncoderPicture(HeicEncodeCorpus.Input(row), row.Settings);
            HevcSaoReplay.Check(picture, records);
            Assert.Equal(row.Reconstruction, HeicEncodeCorpus.Hash(row, HevcSaoReplay.Reconstruct(picture)));
        });
    }

    // 64 samples of one band and one error. An offset o changes the squared error by 64 * o * o - 128 * o * error and
    // costs 14 bits, "off" costs 1; lambda is 0.57 * 2^((QP - 12) / 3).
    [Theory]
    [InlineData(22, 100, 103, HevcSaoParameters.Band, 9, 0, 0, 0, 1)] // -320 + 80 against 6; an offset of 3 would give -576
    [InlineData(22, 100, 98, HevcSaoParameters.Band, 9, 0, 0, 0, -1)] // (-128 + 32) / 64 = -1; -192 + 80
    [InlineData(22, 100, 99, HevcSaoParameters.Off, 0, 0, 0, 0, 0)] // (-64 + 32) / 64 = 0
    [InlineData(22, 4, 7, HevcSaoParameters.Band, 0, 1, 0, 0, 0)]
    [InlineData(22, 244, 247, HevcSaoParameters.Band, 27, 0, 0, 0, 1)]
    [InlineData(22, 252, 255, HevcSaoParameters.Off, 0, 0, 0, 0, 0)] // no position that is tried reaches band 31
    [InlineData(26, 100, 102, HevcSaoParameters.Band, 9, 0, 0, 0, 1)] // -192 + 203 against 14; 15 bits would cost 217
    [InlineData(30, 100, 104, HevcSaoParameters.Off, 0, 0, 0, 0, 0)] // -448 + 511 against 36; 13 bits would cost 474
    public void A_flat_block_gets_a_band_offset_of_one_at_most(
        int qp,
        int reconstruction,
        int source,
        int type,
        int position,
        int offset0,
        int offset1,
        int offset2,
        int offset3
    )
    {
        HevcSaoParameters p = SearchBlock(qp, (_, _) => reconstruction, (_, _) => source);
        Assert.Equal((type, position, 0), (p.Type, p.BandPosition, p.EdgeClass));
        Assert.Equal((offset0, offset1, offset2, offset3), (p.Offset0, p.Offset1, p.Offset2, p.Offset3));
    }

    // Four single samples that stand out, or six rows of a step, are off by 11 at QP 29 (lambda 28.96). The largest offset
    // changes four samples' squared error by 4 * 49 - 14 * 44 = -420; 15 bits cost 434 and "off" 29, where 16 would cost
    // 463. An error the other way asks for an offset that would sharpen the edge.
    [Theory]
    [InlineData("peaks", 0, 0, 0, -7)]
    [InlineData("valleys", 7, 0, 0, 0)]
    [InlineData("step", 0, 7, -7, 0)]
    public void An_edge_offset_only_smooths(string shape, int offset0, int offset1, int offset2, int offset3)
    {
        HevcSaoParameters p = SearchBlock(29, Sample, (x, y) => Sample(x, y) + Error(x, y));
        Assert.Equal((HevcSaoParameters.Edge, 0, 0), (p.Type, p.BandPosition, p.EdgeClass));
        Assert.Equal((offset0, offset1, offset2, offset3), (p.Offset0, p.Offset1, p.Offset2, p.Offset3));

        Assert.Equal(HevcSaoParameters.Off, SearchBlock(29, Sample, (x, y) => Sample(x, y) - Error(x, y)).Type);

        int Sample(int x, int y) =>
            shape switch
            {
                "peaks" => IsSingle(x, y) ? 112 : 100,
                "valleys" => IsSingle(x, y) ? 88 : 100,
                _ => x < 4 ? 100 : 112,
            };

        int Error(int x, int y) =>
            shape switch
            {
                "peaks" => IsSingle(x, y) ? -11 : 0,
                "valleys" => IsSingle(x, y) ? 11 : 0,
                _ => x switch
                {
                    3 => 11,
                    4 => -11,
                    _ => 0,
                },
            };
    }

    // Four samples of another band than the rest have an error of -2: an edge offset and a band offset of -1 each change
    // the squared error by 4 - 16. At QP 0 (lambda 0.0356) neither's bits cost anything.
    [Fact]
    public void An_edge_offset_is_taken_before_an_equal_band_offset()
    {
        HevcSaoParameters p = SearchBlock(0, (x, y) => IsSingle(x, y) ? 112 : 100, (x, y) => IsSingle(x, y) ? 110 : 100);
        Assert.Equal((HevcSaoParameters.Edge, 0, 0), (p.Type, p.BandPosition, p.EdgeClass));
        Assert.Equal((0, 0, 0, -1), (p.Offset0, p.Offset1, p.Offset2, p.Offset3));
    }

    // At QP 0 no flag costs anything, so a CTU without an error merges with either neighbour at the cost of its own choice.
    [Fact]
    public void Of_two_equal_neighbours_the_upper_one_is_merged_with()
    {
        ushort[] samples = new ushort[72 * 72];
        HevcEncoderPicture picture = Picture(0, 72, 72, samples, samples, []);
        var search = new HevcSaoSearch(picture);
        var ctu = new HevcCtu();
        var merges = new List<(int, int, bool, bool)>();
        foreach ((int x, int y) in ((int, int)[])[(0, 0), (64, 0), (0, 64), (64, 64)])
        {
            (ctu.X, ctu.Y) = (x, y);
            search.Search(ctu, new byte[HevcContexts.Count]);
            merges.Add((x, y, ctu.MergeLeft, ctu.MergeUp));
        }

        Assert.Equal([(0, 0, false, false), (64, 0, true, false), (0, 64, false, true), (64, 64, false, true)], merges);
    }

    // Luma's QP of 40 gives chroma 36, whose tC is 5; 40 itself would give 7. The step of 40 asks for a change of 15.
    [Fact]
    public void A_chroma_edge_is_filtered_at_the_chroma_QP()
    {
        ushort[] step = [.. Enumerable.Range(0, 16 * 4).Select(i => (ushort)(i % 16 < 8 ? 100 : 140))];
        ushort[] back = [.. step.Select(sample => (ushort)(240 - sample))];
        ushort[] luma = new ushort[32 * 8];
        HevcEncoderPicture picture = Picture(40, 32, 8, luma, luma, [step, back]);
        new HevcSaoSearch(picture).Search(new HevcCtu(), new byte[HevcContexts.Count]);
        ushort[] filtered = [100, 100, 100, 100, 100, 100, 100, 105, 135, 140, 140, 140, 140, 140, 140, 140];
        for (int y = 0; y < 4; y++)
        {
            Assert.Equal(filtered, picture.Deblocked[1][(16 * y)..(16 * (y + 1))]);
            Assert.Equal(filtered.Select(sample => (ushort)(240 - sample)), picture.Deblocked[2][(16 * y)..(16 * (y + 1))]);
        }
    }

    private static bool IsSingle(int x, int y) => x is 2 or 5 && y is 2 or 5;

    // The search's choice for a gray 8x8 picture, whose only edges are the picture's and not filtered. State 0 of a context
    // costs one bit for either value.
    private static HevcSaoParameters SearchBlock(int qp, Func<int, int, int> reconstruction, Func<int, int, int> source)
    {
        var ctu = new HevcCtu();
        new HevcSaoSearch(Picture(qp, 8, 8, Samples(source), Samples(reconstruction), [])).Search(
            ctu,
            new byte[HevcContexts.Count]
        );
        Assert.Equal((false, false), (ctu.MergeLeft, ctu.MergeUp));
        return ctu.Sao[0];

        static ushort[] Samples(Func<int, int, int> at) => [.. Enumerable.Range(0, 64).Select(i => (ushort)at(i % 8, i / 8))];
    }

    // An 8-bit picture of coding units of 8 samples, whose chroma is coded without an error.
    private static HevcEncoderPicture Picture(
        int qp,
        int width,
        int height,
        ushort[] source,
        ushort[] reconstruction,
        ushort[][] chroma
    )
    {
        var picture = new HevcEncoderPicture(
            HevcEncoderInput.Whole(width, height, source, chroma.ElementAtOrDefault(0), chroma.ElementAtOrDefault(1)),
            new HevcEncoderSettings(8, qp, HevcSearchEffort.Slow)
        );
        reconstruction.CopyTo(picture.Unfiltered[0], 0);
        for (int c = 0; c < chroma.Length; c++)
            chroma[c].CopyTo(picture.Unfiltered[c + 1], 0);
        picture.Cells.AsSpan().Fill(new HevcCell { Depth = 3, TransformDepth = 3 });
        return picture;
    }
}
