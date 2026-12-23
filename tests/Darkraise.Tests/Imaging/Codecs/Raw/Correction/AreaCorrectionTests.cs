using static Darkraise.Tests.Imaging.Codecs.Raw.Correction.CorrectionFrames;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Correction;

// Opcodes 7 to 13 by hand on 16-bit pictures; the corpus holds them against dng_validate.
public class AreaCorrectionTests
{
    private static readonly ushort[] s_flat = [.. Enumerable.Repeat((ushort)1000, 16)];

    // The specification gives deltas in the logical range, 0.0-1.0; dng_validate adds them to 16-bit pictures as they are.
    [Theory]
    [InlineData(10u, new ushort[] { 3621, 3621, 3621, 3621, 1000, 1000, 1000, 1000, 344, 344, 344, 344, 1000, 1000, 1000, 1000 })]
    [InlineData(11u, new ushort[] { 3621, 1000, 344, 1000, 3621, 1000, 344, 1000, 3621, 1000, 344, 1000, 3621, 1000, 344, 1000 })]
    public void A_delta_of_the_second_list_is_a_part_of_white(uint opcode, ushort[] expected)
    {
        byte[] parameters =
        [
            .. opcode == 10 ? Area(0, 0, 4, 4, rowPitch: 2) : Area(0, 0, 4, 4, columnPitch: 2),
            .. Numbers(2u, 0.04f, -0.01001f),
        ];

        Assert.Equal(expected, Run(Picture(4, 4, 1, s_flat), 2, List((opcode, 0, parameters))));
    }

    // The logical range of the first list is that of the samples: checked with dng_validate for both.
    [Fact]
    public void The_first_list_counts_in_samples()
    {
        byte[] delta = [.. Area(0, 0, 1, 4), .. Numbers(1u, 700f)];
        byte[] polynomial = [.. Area(1, 0, 2, 4), .. Numbers(2u, 5.0, 0.5, 0.001)];

        ushort[] samples = Run(Picture(4, 4, 1, s_flat), 1, List((10, 0, delta), (8, 0, polynomial)));

        Assert.Equal([1700, 1505, 1000, 1000], [samples[0], samples[4], samples[8], samples[12]]);
    }

    [Fact]
    public void Values_are_clipped_after_each_opcode()
    {
        byte[] Delta(float delta) => [.. Area(0, 0, 4, 4, rowPitch: 4), .. Numbers(1u, delta)];

        ushort[] up = Run(Picture(4, 4, 1, s_flat), 2, List((10, 0, Delta(1f)), (10, 0, Delta(-0.5f))));
        ushort[] down = Run(Picture(4, 4, 1, s_flat), 2, List((10, 0, Delta(-1f)), (10, 0, Delta(0.5f))));

        Assert.Equal((32768, 32768), (up[0], down[0]));
    }

    [Fact]
    public void A_sample_beyond_the_table_takes_its_last_entry()
    {
        ushort[] samples = [0, 1, 2, 3, 65535, 1, 1, 1];
        byte[] parameters = [.. Area(0, 0, 1, 8), .. Numbers(3u, (ushort)9, (ushort)8, (ushort)7)];

        Assert.Equal([9, 8, 7, 7, 7, 8, 8, 8], Run(Picture(8, 1, 1, samples), 2, List((7, 0, parameters))));
    }

    [Fact]
    public void Plane_and_planes_choose_the_channels_and_may_reach_past_the_last()
    {
        ushort[] samples = [100, 200, 300, 400, 500, 600];
        byte[] middle = [.. Area(0, 1, 1, 2, plane: 1, planes: 1), .. Numbers(1u, 2f)];
        byte[] rest = [.. Area(0, 0, 1, 1, plane: 1, planes: 9), .. Numbers(1u, 3f)];
        byte[] none = [.. Area(0, 0, 1, 2, plane: 3, planes: uint.MaxValue), .. Numbers(1u, 5f)];

        Assert.Equal(
            [100, 600, 900, 400, 1000, 600],
            Run(Picture(2, 1, 3, samples), 3, List((12, 0, middle), (12, 0, rest), (12, 0, none)))
        );
    }

    [Fact]
    public void An_area_that_leaves_the_picture_is_cut_and_its_numbers_still_count_from_its_corner()
    {
        byte[] over = [.. Area(2, 2, 7, 99, columnPitch: 5), .. Numbers(5u, 2f, 3f, 4f, 5f, 6f)];
        byte[] outside = [.. Area(uint.MaxValue - 1, 0, uint.MaxValue, 4), .. Numbers(1u, 9f)];

        ushort[] samples = Run(Picture(4, 4, 1, s_flat), 2, List((12, 0, over), (12, 0, outside)));

        Assert.Equal([1000, 1000, 2000, 1000, 1000, 1000, 3000, 1000], samples[8..]);
        Assert.Equal(s_flat[..8], samples[..8]);
    }

    // A phone's list has one map for each colour of the mosaic, each on every second row and column.
    [Fact]
    public void Two_gain_maps_each_touch_their_own_samples()
    {
        byte[] red = [.. Area(0, 0, 4, 4, rowPitch: 2, columnPitch: 2), .. Numbers(1u, 1u, 1.0, 1.0, 0.0, 0.0, 1u, 2f)];
        byte[] green = [.. Area(0, 1, 4, 4, rowPitch: 2, columnPitch: 2), .. Numbers(1u, 1u, 1.0, 1.0, 0.0, 0.0, 1u, 0.5f)];

        ushort[] samples = Run(Picture(4, 4, 1, s_flat), 2, List((9, 0, red), (9, 0, green)));

        Assert.Equal([2000, 500, 2000, 500, 1000, 1000, 1000, 1000], samples[..8]);
    }

    // Points at 0.25 and 0.75 of a width of 4: the middles of the pixels lie at 0.125, 0.375, 0.625 and 0.875.
    [Fact]
    public void A_gain_is_interpolated_between_the_points_and_held_outside_them()
    {
        byte[] parameters =
        [
            .. Area(0, 0, 1, 4, planes: 3),
            .. Numbers(1u, 2u, 1.0, 0.5, 0.0, 0.25, 2u),
            .. Numbers(1f, 2f, 3f, 4f),
        ];
        ushort[] samples = [.. Enumerable.Repeat((ushort)1000, 12)];

        // The third channel takes the map's last plane.
        Assert.Equal(
            [1000, 2000, 2000, 1500, 2500, 2500, 2500, 3500, 3500, 3000, 4000, 4000],
            Run(Picture(4, 1, 3, samples), 3, List((9, 0, parameters)))
        );
    }

    // A map of one point. dng_validate gives the area's first channel the plane of its own number, not the map's first.
    [Fact]
    public void A_gain_map_has_a_plane_for_each_channel_of_the_picture_not_of_the_area()
    {
        byte[] parameters =
        [
            .. Area(0, 0, 1, 1, plane: 1, planes: 2),
            .. Numbers(1u, 1u, 1.0, 1.0, 0.0, 0.0, 3u),
            .. Numbers(2f, 3f, 4f),
        ];

        Assert.Equal([1000, 3000, 4000], Run(Picture(1, 1, 3, [1000, 1000, 1000]), 3, List((9, 0, parameters))));
    }

    [Fact]
    public void After_a_trim_an_area_counts_from_the_new_corner()
    {
        ushort[] samples = [.. Enumerable.Range(0, 16).Select(value => (ushort)(value * 10))];
        byte[] double0 = [.. Area(0, 0, 1, 1), .. Numbers(1u, 2f)];

        Assert.Equal(
            [100, 60, 90, 100],
            Run(Picture(4, 4, 1, samples), 2, List((6, 0, Numbers(1u, 1u, 3u, 3u)), (12, 0, double0)))
        );
    }
}
