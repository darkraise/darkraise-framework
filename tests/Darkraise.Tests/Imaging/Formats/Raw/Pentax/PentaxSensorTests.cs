using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Pentax;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Pentax;

public class PentaxSensorTests
{
    // dcraw's identify; the K-3 II's, the K-70's and the KF's lit columns and rows as their files show them; the last three are
    // LibRaw's.
    [Theory]
    [InlineData("K10D", 3936, 2624, 0, 0, 3896, 2616, "0,1,1,2")]
    [InlineData("GX20", 4864, 3136, 0, 0, 4688, 3124, "2,1,1,0")]
    [InlineData("K-x", 4352, 2868, 0, 0, 4309, 2868, "2,1,1,0")]
    [InlineData("K-7", 4736, 3136, 0, 2, 4684, 3122, "2,1,1,0")]
    [InlineData("K-5 II s", 4992, 3284, 10, 0, 4950, 3284, "2,1,1,0")]
    [InlineData("K-50", 4992, 3300, 0, 12, 4952, 3288, "0,1,1,2")]
    [InlineData("K-S1", 5632, 3664, 0, 0, 5492, 3664, "0,1,1,2")]
    [InlineData("K-3", 6080, 4032, 4, 0, 6040, 4032, "0,1,1,2")]
    [InlineData("K-3 II", 6080, 4032, 4, 0, 6040, 4032, "0,1,1,2")]
    [InlineData("KP", 6112, 4060, 52, 28, 6032, 4032, "0,1,1,2")]
    [InlineData("K-1", 7392, 4950, 4, 18, 7380, 4932, "0,1,1,2")]
    [InlineData("645D", 7424, 5552, 48, 29, 7328, 5502, "1,0,2,1")]
    [InlineData("*ist D", 3040, 2024, 0, 0, 3040, 2024, "0,1,1,2")]
    [InlineData("*ist DS", 3040, 2024, 0, 0, 3040, 2022, "0,1,1,2")]
    [InlineData("*ist DL", 3040, 2024, 0, 0, 3040, 2024, "0,1,1,2")]
    [InlineData("K-70", 6080, 4064, 56, 28, 6024, 4024, "0,1,1,2")]
    [InlineData("KF", 6080, 4064, 56, 28, 6024, 4024, "0,1,1,2")]
    [InlineData("K-1 Mark II", 4832, 3238, 0, 18, 4832, 3220, "0,1,1,2")]
    [InlineData("K-3 Mark III", 6304, 4224, 26, 34, 6224, 4160, "0,1,1,2")]
    [InlineData("K-3 Mark III Monochrome", 6304, 4224, 26, 34, 6224, 4160, "0,1,1,2")]
    public void A_sensor_has_its_lit_part_and_colours(
        string model,
        int width,
        int height,
        int left,
        int top,
        int across,
        int down,
        string colors
    )
    {
        (RectI area, RawMosaic mosaic) = PentaxSensor.Find(model, width, height);

        Assert.Equal(new RectI(left, top, across, down), area);
        Assert.Equal(colors, string.Join(',', mosaic.Colors));
    }
}
