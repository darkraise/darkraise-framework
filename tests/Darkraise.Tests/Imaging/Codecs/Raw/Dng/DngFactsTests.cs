using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Codecs.Tiff;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Dng;

public class DngFactsTests
{
    // Halves round up, as in the size of the picture dng_validate renders.
    [Theory]
    [InlineData(2_4999, 0, 3_4000, 2_5000, 2, 0, 3, 3)]
    [InlineData(2_5000, 1_5000, 2_5000, 3_4900, 3, 2, 3, 3)]
    [InlineData(0, 0, 7_5000, 5_5000, 0, 0, 8, 6)]
    public void A_fractional_crop_is_rounded_to_the_nearest_sample(
        int left,
        int top,
        int width,
        int height,
        int x,
        int y,
        int w,
        int h
    ) => Assert.Equal(new RectI(x, y, w, h), Facts(raw => raw.Rationals(50719, left, top).Rationals(50720, width, height)).Crop);

    // Xiaoyi cameras write the origin 0 as 0/0.
    [Fact]
    public void An_origin_of_nought_over_nought_is_zero() =>
        Assert.Equal(new RectI(0, 0, 5, 4), Facts(raw => raw.Set(50719, 5, 0, 0).Set(50720, 4, 5, 4)).Crop);

    [Fact]
    public void A_crop_past_the_active_area_is_cut_to_it()
    {
        RawFrameFacts facts = Facts(raw => raw.Set(50829, 4, 1, 1, 6, 7).Set(50719, 4, 2, 1));

        Assert.Equal(new RectI(1, 1, 6, 5), facts.ActiveArea);
        Assert.Equal(new RectI(2, 1, 4, 4), facts.Crop);
    }

    [Fact]
    public void One_level_stands_for_every_channel_and_cell()
    {
        RawLevels linear = Facts(raw => Linear(raw).Long(50714, 100).Long(50717, 5000)).Levels;
        RawLevels pattern = Facts(raw => raw.Short(50713, 2, 3).Long(50714, 100)).Levels;

        Assert.Equal([100, 100, 100], linear.Black);
        Assert.Equal([5000, 5000, 5000], linear.White);
        Assert.Equal((2, 3), (pattern.BlackRows, pattern.BlackColumns));
        Assert.Equal([100, 100, 100, 100, 100, 100], pattern.Black);
    }

    [Fact]
    public void The_levels_of_deep_integers_are_the_files_own()
    {
        RawLevels levels = Facts(raw =>
            raw.Set(258, 3, 20)
                .Long(50714, 1600)
                .Rationals(50715, [.. Enumerable.Repeat(8_0000, 8)])
                .Rationals(50716, [.. Enumerable.Repeat(-16_0000, 6)])
        ).Levels;

        Assert.Equal([1600], levels.Black);
        Assert.Equal(Enumerable.Repeat(8.0, 8), levels.BlackDeltaColumns);
        Assert.Equal(Enumerable.Repeat(-16.0, 6), levels.BlackDeltaRows);
        Assert.Equal([1048575], levels.White);
    }

    // dng_validate counts white from 6000 here, the largest black that a sample has: the 5000 of the even rows meet only the
    // cell of 1000.
    [Theory]
    [InlineData(50713, 2, 1, 50716, 6)]
    [InlineData(50713, 1, 2, 50715, 8)]
    public void White_lies_above_the_largest_black_of_one_sample(ushort size, int rows, int columns, ushort deltas, int count)
    {
        byte[] File(int white) =>
            DngTestFile.Build(raw =>
                raw.Short(size, rows, columns)
                    .Long(50714, 1000, 2000)
                    .Long(50717, (uint)white)
                    .Rationals(deltas, [.. Enumerable.Range(0, count).Select(i => i % 2 == 0 ? 5000_0000 : 0)])
            );

        Assert.Equal([6001], DngTestFile.Structure(File(6001)).Facts.Levels.White);
        Assert.Throws<MalformedFileException>(() => DngTestFile.Structure(File(6000)));
    }

    // dng_validate too takes 2^bits - 1 for a file with a table and no white level.
    [Fact]
    public void A_table_does_not_change_the_default_white()
    {
        RawLevels levels = Facts(raw => raw.Set(258, 3, 8).Short(50712, 0, 300, 600)).Levels;

        Assert.Equal([0, 300, 600], levels.Table);
        Assert.Equal([255], levels.White);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(8, 8)]
    [InlineData(9, 1)]
    public void An_unknown_orientation_is_the_normal_one(int stored, int expected) =>
        Assert.Equal(expected, Facts(raw => raw.Short(274, stored)).Orientation);

    [Fact]
    public void The_orientation_of_the_first_directory_counts() =>
        Assert.Equal(
            6,
            DngTestFile
                .Structure(DngTestFile.BuildWithPreview((_, first) => first.Short(274, 6), raw => raw.Short(274, 3)))
                .Facts.Orientation
        );

    [Theory]
    [InlineData(new byte[] { 1, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 1, 1, 0, 0 }, false)]
    public void Files_before_version_1_1_give_category_16_its_bits(byte[] version, bool expected) =>
        Assert.Equal(expected, Layout(raw => raw.Remove(50706).Bytes(50706, 1, version)).Category16HasBits);

    [Fact]
    public void The_way_segments_are_stored_is_handed_on()
    {
        RawSegmentLayout layout = Layout(raw =>
            raw.Set(322, 4, 16)
                .Set(323, 4, 4)
                .Segments([new byte[8], new byte[9]], tiles: true)
                .Set(50974, 3, 2, 4)
                .Set(50975, 3, 2)
        );

        Assert.Equal((16, 4), (layout.SegmentWidth, layout.SegmentHeight));
        Assert.Equal([8, 9], layout.ByteCounts);
        Assert.Equal((2, 4), (layout.BlockRows, layout.BlockColumns));
        Assert.Equal((2, 1), (layout.RowInterleave, layout.ColumnInterleave));
    }

    [Fact]
    public void Strips_longer_than_the_picture_end_with_it()
    {
        RawSegmentLayout layout = Layout(raw => raw.Set(278, 4, uint.MaxValue).Set(50975, 4, 1000));

        Assert.Equal((8, 6), (layout.SegmentWidth, layout.SegmentHeight));
        Assert.Equal(6, layout.RowInterleave);
    }

    [Fact]
    public void The_largest_raw_directory_is_the_picture()
    {
        byte[] file = Tree(tiff => [Sized(tiff, 4, 4, 0), Sized(tiff, 8, 6, 0), Sized(tiff, 6, 6, 0)]);
        Assert.Equal(new SizeI(8, 6), DngTestFile.Size(file));

        // An enhanced picture, a reduced one, a mask and a depth map are not the raw, however large.
        file = Tree(tiff =>
            [
                Sized(tiff, 64, 48, 16),
                Sized(tiff, 64, 48, 1),
                Sized(tiff, 64, 48, 4),
                Sized(tiff, 64, 48, 8),
                Sized(tiff, 8, 6, 0),
            ]
        );
        Assert.Equal(new SizeI(8, 6), DngTestFile.Size(file));
    }

    [Fact]
    public void The_raw_picture_may_lie_one_level_deeper()
    {
        byte[] file = Tree(tiff => [tiff.Page(4, 3).Long(254, 1).Pointer(330, Sized(tiff, 8, 6, 0))]);

        Assert.Equal(new SizeI(8, 6), DngTestFile.Size(file));
    }

    // Row, column, bottom and right of what remains; every trim counts from the corner the one before it left.
    [Fact]
    public void The_size_leaves_out_what_the_lists_trim()
    {
        byte[] file = DngTestFile.Build(raw =>
            raw.Set(50829, 4, 0, 0, 5, 8)
                .Set(50720, 4, 6, 6)
                .Opcodes(51008, (6, [1, 1, 5, 8]))
                .Opcodes(51009, (99, [7]), (6, [0, 1, 4, 7]))
                .Opcodes(51022, (6, [1, 0, 4, 6]), (6, [0, 0, 3, 5]))
        );

        Assert.Equal(new SizeI(5, 3), DngTestFile.Size(file));
    }

    internal static TiffTestDirectory Linear(TiffTestDirectory raw) =>
        raw.Set(262, 3, 34892).Set(258, 3, 16, 16, 16).Set(277, 3, 3).Remove(33421).Remove(33422);

    private static RawFrameFacts Facts(Action<TiffTestDirectory> change) =>
        DngTestFile.Structure(DngTestFile.Build(change)).Facts;

    private static RawSegmentLayout Layout(Action<TiffTestDirectory> change) => DngTestFile.Layout(DngTestFile.Build(change));

    private static TiffTestDirectory Sized(TiffTestFile tiff, uint width, uint height, uint type) =>
        DngTestFile.RawDirectory(tiff).Set(256, 4, width).Set(257, 4, height).Set(278, 4, height).Set(254, 4, type);

    // The directories as the SubIFDs of a first one, a preview.
    private static byte[] Tree(Func<TiffTestFile, TiffTestDirectory[]> children)
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory first = tiff.Add(tiff.Page(4, 3)).Long(254, 1).Bytes(50706, 1, [1, 4, 0, 0]);
        TiffTestDirectory[] all = [.. children(tiff).Select(tiff.Add)];

        // The first build says where they lie; the offsets take the same room whatever they are.
        first.Set(330, 4, new ulong[all.Length]);
        tiff.Build();
        first.Set(330, 4, [.. all.Select(child => (ulong)child.Offset)]);
        return tiff.Build();
    }
}
