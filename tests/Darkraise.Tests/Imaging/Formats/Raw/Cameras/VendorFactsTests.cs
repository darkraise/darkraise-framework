using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Tests.Imaging.Formats.Raw.Cameras;

// The models are ones whose levels both camera tables state alike, so that the file of LibRaw's rows does not change them.
public class VendorFactsTests
{
    [Fact]
    public void The_tables_matrix_counts_before_the_files()
    {
        RawCameraColor color = VendorFacts.Color("Canon", "EOS 5D Mark II", [2016, 1024, 2335], [1, 0, 0, 0, 1, 0, 0, 0, 1]);

        Assert.Equal([2016, 1024, 2335, 0], color.CamMul);
        // LibRaw's numbers for this camera (conformance/raw-vendor-canon).
        Assert.Equal([2.39137888f, 0.929149151f, 1.28917396f, 0], color.PreMul, (a, b) => Math.Abs(a - b) < 1e-5);
        Assert.Equal(2.06817508f, color.RgbCam[0], 1e-5f);
        Assert.Equal(("Canon", "EOS 5D Mark II"), (color.Make, color.Model));
    }

    [Fact]
    public void A_camera_without_a_row_has_the_files_matrix_or_none()
    {
        // The matrix from XYZ to sRGB: a camera that sees as a screen shows.
        double[] matrix = [3.2404542, -1.5371385, -0.4985314, -0.9692660, 1.8760108, 0.0415560, 0.0556434, -0.2040259, 1.0572252];

        RawCameraColor stated = VendorFacts.Color("Acme", "One", [], matrix);
        RawCameraColor none = VendorFacts.Color("Acme", "One", [2, 1, 1.5]);

        Assert.Equal([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], stated.RgbCam, (a, b) => Math.Abs(a - b) < 1e-5);
        Assert.Equal([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], none.RgbCam);
        Assert.Equal([2, 1, 1.5f, 0], none.CamMul);
    }

    // The matrix answers white with 1, 1 and 1: it is from samples that are balanced already.
    [Fact]
    public void A_matrix_from_balanced_channels_takes_the_as_shot_gains_for_daylight()
    {
        double[] matrix = [1.0999, 0.0354, -0.0742, -0.4590, 1.3342, 0.0937, -0.1060, 0.2166, 0.8120];

        RawCameraColor color = VendorFacts.Color("Acme", "One", [6400, 2000, 2600], matrix);

        Assert.Equal([3.2f, 1, 1.3f, 0], color.PreMul, (a, b) => Math.Abs(a - b) < 1e-3);
        // The colours are those without the gains.
        Assert.Equal(VendorFacts.Color("Acme", "One", [], matrix).RgbCam, color.RgbCam, (a, b) => Math.Abs(a - b) < 1e-5);
        Assert.Equal([1, 1, 1, 0], VendorFacts.Color("Acme", "One", [], matrix).PreMul, (a, b) => Math.Abs(a - b) < 1e-3);
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, double.NaN, 1)]
    [InlineData(1, 1, double.PositiveInfinity)]
    [InlineData(-1, 1, 1)]
    [InlineData(1e300, 1, 1)]
    [InlineData(1, 1e-300, 1)]
    public void Gains_that_are_none_count_as_not_stated(double red, double green, double blue) =>
        Assert.Equal([0, 0, 0, 0], VendorFacts.Color("Acme", "One", [red, green, blue]).CamMul);

    [Fact]
    public void White_is_the_decoders_then_the_tables_then_the_files_then_the_depths()
    {
        var file = new FileLevels { Bits = 14, White = 15000 };

        // 13584 is the sensor's; a picture scaled by its decoder has another.
        Assert.Equal([16383], VendorFacts.Levels("Canon", "EOS 7D", file with { DecodedWhite = 16383 }).White);
        Assert.Equal([13584], VendorFacts.Levels("Canon", "EOS 7D", file).White);
        Assert.Equal([15000], VendorFacts.Levels("Canon", "EOS 1500D", file).White);
        Assert.Equal([16383], VendorFacts.Levels("Canon", "EOS 1500D", file with { White = 0 }).White);
        Assert.Equal([4095], VendorFacts.Levels("Acme", "One", file with { White = 0, Bits = 12 }).White);
    }

    [Fact]
    public void Black_is_the_tables_unless_that_is_a_fallback_then_the_files()
    {
        var file = new FileLevels { Bits = 12, Black = [1, 2, 3, 4] };

        // 853 is the camera's; 15 only what a Leica of Panasonic's making lacks when its file says nothing.
        Assert.Equal([853], VendorFacts.Levels("Canon", "EOS C500", file).Black);
        Assert.Equal([1, 2, 3, 4], VendorFacts.Levels("Canon", "EOS C500", file with { DecodedWhite = 4000 }).Black);
        Assert.Equal([0], VendorFacts.Levels("Canon", "EOS C500", file with { DecodedWhite = 4000, Black = [] }).Black);
        Assert.Equal([1, 2, 3, 4], VendorFacts.Levels("Leica", "C (Typ 112)", file).Black);
        Assert.Equal([15], VendorFacts.Levels("Leica", "C (Typ 112)", file with { Black = [0, 0, 0, 0] }).Black);
        Assert.Equal([15], VendorFacts.Levels("Leica", "C (Typ 112)", file with { Black = [] }).Black);
        Assert.Equal([0], VendorFacts.Levels("Acme", "One", file with { Black = [] }).Black);
    }

    [Theory]
    [InlineData(2, 2, 1)]
    [InlineData(6, 6, 1)]
    [InlineData(4, 2, 1)]
    [InlineData(2, 4, 1)]
    [InlineData(1, 1, 3)]
    public void A_pattern_keeps_its_form(int columns, int rows, int channels)
    {
        int[] black = [.. Enumerable.Range(100, columns * rows * channels)];
        ushort[] table = [0, 1];

        RawLevels levels = VendorFacts.Levels(
            "Acme",
            "One",
            new FileLevels
            {
                Bits = 12,
                Channels = channels,
                Black = black,
                BlackColumns = columns,
                BlackRows = rows,
                Table = table,
            }
        );

        Assert.Equal((columns, rows), (levels.BlackColumns, levels.BlackRows));
        Assert.Equal(black.Select(level => (double)level), levels.Black);
        Assert.Equal([.. Enumerable.Repeat(4095.0, channels)], levels.White);
        Assert.Same(table, levels.Table);
    }

    [Fact]
    public void A_white_that_is_not_above_black_is_damage()
    {
        var file = new FileLevels { Bits = 12, Black = [0, 0, 4095, 0] };

        Assert.Throws<MalformedFileException>(() => VendorFacts.Levels("Acme", "One", file));
        Assert.Throws<MalformedFileException>(() => VendorFacts.Levels("Acme", "One", file with { Black = [], White = -1 }));
    }
}
