using Darkraise.Imaging.Formats.Raw.Canon;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Canon;

// The numbers are those LibRaw reports for whole files (conformance/raw-vendor-full).
public class CanonMarginsTests
{
    private static readonly byte[] s_rggb = [0, 1, 1, 2];

    [Theory]
    [InlineData(2224, 1456, 48, 6, 2176, 1448)] // EOS D30
    [InlineData(3152, 2068, 64, 12, 3088, 2056)] // EOS 10D
    [InlineData(8896, 5920, 160, 64, 8736, 5856)] // EOS 5DS
    [InlineData(6288, 4056, 264, 36, 6024, 4020)] // EOS 250D
    [InlineData(5344, 3950, 98, 18, 5246, 3932)] // PowerShot SX70 HS
    [InlineData(5376, 3574, 258, 162, 5118, 3412)] // EOS R5 Mark II, cropped
    [InlineData(2496, 1662, 0, 0, 2496, 1662)] // EOS-1D, which has no row
    public void A_sensor_is_known_by_its_size(int width, int height, int left, int top, int litWidth, int litHeight)
    {
        CanonMargins margins = CanonMargins.Of(width, height, 0, new CanonCamera { Model = "" });

        Assert.Equal(new RectI(left, top, litWidth, litHeight), margins.ActiveArea);
        Assert.Equal(s_rggb, margins.Mosaic.Colors);
    }

    [Fact]
    public void An_odd_corner_moves_to_the_next_even_one_and_the_pattern_with_it()
    {
        CanonMargins margins = CanonMargins.Of(5792, 3804, 0, new CanonCamera { Model = "EOS 5D Mark II" });

        Assert.Equal(new RectI(158, 52, 5634, 3752), margins.ActiveArea);
        Assert.Equal([1, 2, 0, 1], margins.Mosaic.Colors);
        Assert.Equal(new RectI(2, 52, 154, 3752), margins.Covered[0]);
        Assert.True(margins.Covered[1].IsEmpty);
    }

    [Fact]
    public void Black_is_measured_two_columns_inside_the_covered_ones()
    {
        CanonMargins margins = CanonMargins.Of(5376, 3574, 0, new CanonCamera { Model = "" });

        Assert.Equal(new RectI(130, 162, 124, 3412), margins.Covered[0]);
    }

    // dcraw starts the columns at the left where it starts those at the right, whatever the sensor's row says of them: 16 for
    // the first and 14 for the second.
    [Theory]
    [InlineData(3152, 2068, 2, 12, 60, 2056)]
    [InlineData(3984, 2622, 2, 20, 72, 2600)]
    public void The_left_columns_of_two_sensors_start_at_the_third(
        int width,
        int height,
        int left,
        int top,
        int across,
        int down
    ) =>
        Assert.Equal(
            new RectI(left, top, across, down),
            CanonMargins.Of(width, height, 0, new CanonCamera { Model = "" }).Covered[0]
        );

    [Fact]
    public void The_EOS_80D_has_two_rows_more_than_others_of_its_size()
    {
        RectI area = CanonMargins.Of(6288, 4056, 0, new CanonCamera { Model = "", Id = 0x8000_0350 }).ActiveArea;

        Assert.Equal(new RectI(264, 34, 6024, 4022), area);
    }

    // The EOS R5 cropped to 1.6: 144, 108 to 5231, 3499, the last ones included. LibRaw leaves those out, and the picture
    // would then be smaller than the crop of 5,088 by 3,392 the same file states.
    [Fact]
    public void A_sensor_without_a_row_has_the_area_its_file_states()
    {
        var sensor = new CanonSensor(5248, 3510, new RectI(144, 108, 5088, 3392), default);
        var camera = new CanonCamera { Model = "EOS R5", Sensor = sensor };

        CanonMargins margins = CanonMargins.Of(5248, 3510, 0, camera);

        Assert.Equal(new RectI(144, 108, 5088, 3392), margins.ActiveArea);
        Assert.Empty(margins.Covered);
    }

    [Fact]
    public void A_stated_area_of_a_sensor_of_another_size_does_not_count()
    {
        var sensor = new CanonSensor(5248, 3510, new RectI(144, 108, 5088, 3392), default);
        var camera = new CanonCamera { Model = "EOS R5", Sensor = sensor };

        Assert.Equal(new RectI(0, 0, 5000, 3000), CanonMargins.Of(5000, 3000, 0, camera).ActiveArea);
    }

    [Fact]
    public void A_stated_area_ends_with_the_picture()
    {
        CanonMargins Of(RectI picture) =>
            CanonMargins.Of(100, 60, 0, new CanonCamera { Model = "", Sensor = new CanonSensor(100, 60, picture, default) });

        Assert.Equal(new RectI(10, 4, 90, 56), Of(new RectI(10, 4, 65_000, 65_000)).ActiveArea);
        Assert.Equal(new RectI(0, 0, 100, 60), Of(new RectI(100, 60, 20, 20)).ActiveArea);
    }

    [Theory]
    [InlineData(1, new byte[] { 1, 0, 2, 1 })]
    [InlineData(2, new byte[] { 1, 2, 0, 1 })]
    [InlineData(3, new byte[] { 2, 1, 1, 0 })]
    public void A_pattern_the_file_states_counts(int layout, byte[] colors) =>
        Assert.Equal(colors, CanonMargins.Of(100, 100, layout, new CanonCamera { Model = "" }).Mosaic.Colors);

    [Theory]
    [InlineData(0x0270_0000u, 8, 16)]
    [InlineData(0x0272_0000u, 8, 16)]
    [InlineData(0x0273_0000u, 52, 12)]
    public void The_G11_and_the_S90_have_margins_of_their_own(uint id, int left, int top)
    {
        RectI area = CanonMargins.Of(3744, 2784, 0, new CanonCamera { Model = "", Id = id }).ActiveArea;

        Assert.Equal(new RectI(left, top, 3684, 2760), area);
    }

    [Fact]
    public void Margins_of_a_model_that_do_not_fit_its_size_stay_in_the_picture()
    {
        RectI area = CanonMargins.Of(1944, 1416, 0, new CanonCamera { Model = "", Id = 0x0272_0000 }).ActiveArea;

        Assert.Equal(new RectI(8, 16, 1896, 1400), area);
    }
}
