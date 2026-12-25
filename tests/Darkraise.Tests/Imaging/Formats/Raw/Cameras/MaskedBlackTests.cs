using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Cameras;

public class MaskedBlackTests
{
    // Four columns are covered; the lit part starts at an odd column and row, and the pattern with it.
    [Fact]
    public void Each_place_of_the_pattern_has_the_mean_of_its_samples_rounded_down()
    {
        using RawFrame frame = Frame(9, 5, 5000);
        ushort[][] covered =
        [
            [1, 2, 3, 4],
            [10, 20, 31, 41],
            [100, 200, 301, 402],
            [12, 22, 30, 40],
        ];
        for (int y = 0; y < covered.Length; y++)
            covered[y].CopyTo(frame.Row(y));

        // Rows 1 and 3 are the pattern's first, columns 1 and 3 its first.
        int[]? black = MaskedBlack.Measure(frame, new RectI(5, 1, 4, 4), [new RectI(0, 0, 4, 4)]);

        Assert.Equal((int[])[30, 20, 152, 101], black);
    }

    [Fact]
    public void Areas_add_up_and_are_cut_to_the_frame()
    {
        using RawFrame frame = Frame(8, 8, 300);
        for (int y = 0; y < 8; y++)
            frame.Row(y)[..2].Fill(100);

        Assert.Equal((int[])[100, 100, 100, 100], MaskedBlack.Measure(frame, new RectI(2, 0, 6, 8), [new RectI(-5, -5, 7, 100)]));
        Assert.Equal(
            (int[])[200, 200, 200, 200],
            MaskedBlack.Measure(frame, new RectI(2, 0, 4, 8), [new RectI(0, 0, 2, 8), new RectI(6, 0, 90, 90)])
        );
    }

    [Fact]
    public void Areas_without_samples_of_every_place_measure_nothing()
    {
        using RawFrame frame = Frame(8, 8);
        var active = new RectI(2, 0, 6, 8);

        Assert.Null(MaskedBlack.Measure(frame, active, []));
        Assert.Null(MaskedBlack.Measure(frame, active, [new RectI(0, 0, 1, 8)]));
        Assert.Null(MaskedBlack.Measure(frame, active, [new RectI(0, 3, 8, 1)]));
        Assert.Null(MaskedBlack.Measure(frame, active, [new RectI(8, 0, 4, 8)]));
    }

    [Fact]
    public void Pixels_that_were_never_read_out_measure_nothing()
    {
        using RawFrame frame = Frame(4, 8, 512);
        RectI all = new(0, 0, 4, 8);

        frame.Row(0).Clear();
        frame.Row(1)[..3].Clear();
        Assert.NotNull(MaskedBlack.Measure(frame, all, [all]));
        frame.Row(1).Clear();
        Assert.Null(MaskedBlack.Measure(frame, all, [all]));
    }
}
