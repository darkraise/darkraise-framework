using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Samsung;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;
using static Darkraise.Tests.Imaging.Formats.Raw.CompactMakers;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Samsung;

public class SamsungSensorTests
{
    // dcraw's identify; the NX mini's first lit row and the EX2F's area are LibRaw's. The pattern of the files here is blue, green, green, red.
    [Theory]
    [InlineData("NX10", 4704, 3124, 12, 8, 8, 4688, 3116, "2,1,1,0")]
    [InlineData("NX300", 5546, 3714, 12, 0, 0, 5536, 3696, "1,0,2,1")]
    [InlineData("NX2000", 5600, 3714, 12, 64, 18, 5536, 3696, "1,0,2,1")]
    [InlineData("NX1000", 5632, 3714, 12, 0, 0, 5536, 3696, "1,0,2,1")]
    [InlineData("NX200", 5632, 3696, 12, 44, 2, 5530, 3694, "2,1,1,0")]
    [InlineData("NX200", 5632, 3696, 14, 46, 2, 5528, 3694, "2,1,1,0")]
    [InlineData("NX mini", 5664, 3710, 12, 96, 18, 5544, 3692, "0,1,1,2")]
    [InlineData("NX500", 6496, 4336, 12, 0, 0, 6496, 4336, "1,0,2,1")]
    [InlineData("EX1", 3688, 2780, 14, 0, 2, 3682, 2760, "2,1,1,0")]
    [InlineData("EX1", 3736, 2810, 14, 0, 8, 3684, 2780, "2,1,1,0")]
    [InlineData("WB2000", 3728, 2781, 14, 0, 2, 3718, 2778, "2,1,1,0")]
    [InlineData("WB2000", 3784, 2809, 14, 0, 8, 3718, 2778, "2,1,1,0")]
    [InlineData("EX2F", 4176, 3058, 12, 24, 16, 4040, 3029, "0,1,1,2")]
    [InlineData("WB550", 3688, 2776, 12, 0, 0, 3688, 2776, "2,1,1,0")]
    public void A_sensor_has_its_lit_part_and_colours(
        string model,
        int width,
        int height,
        int bits,
        int left,
        int top,
        int across,
        int down,
        string colors
    )
    {
        var file = new TiffTestFile();
        file.Add(file.NewDirectory().Bytes(33422, 1, [2, 1, 1, 0]).Ascii(271, "SAMSUNG").Ascii(272, model));
        VendorTiff tiff = VendorTiff.Open(Source(file.Build()), 0, Context());

        (RectI area, RawMosaic mosaic) = SamsungSensor.Find(tiff, tiff.Directories[0], width, height, bits);

        Assert.Equal(new RectI(left, top, across, down), area);
        Assert.Equal(colors, string.Join(',', mosaic.Colors));
    }

    // The NX300 states a crop of 5448 columns for pictures of 5472.
    [Theory]
    [InlineData("samsung-nx-mini", 132 - 96, 40 - 18, 5472, 0)]
    [InlineData("samsung-nx300", 0, 0, 5546, 32)]
    [InlineData("samsung-nx500", 0, 0, 6480, 436)]
    [InlineData("samsung-nx10", 21 - 8, 14 - 8, 4592, 18)]
    public void The_crop_counts_when_it_is_as_wide_as_the_picture(string id, int left, int top, int width, int height)
    {
        using IByteSource source = Case(id).Open();
        using RawFrame frame = ReaderOf(source).ReadFrame(source, Context());

        // The NX mini's cut ends above the crop.
        RectI expected = height == 0 ? frame.Facts.ActiveArea with { X = 0, Y = 0 } : new RectI(left, top, width, height);
        Assert.Equal(expected, frame.Facts.Crop);
    }

    // The note's black, for a sensor whose covered columns were not read out.
    [Fact]
    public void Black_is_measured_and_else_the_note_s()
    {
        byte[] file = Bytes("samsung-nx10");
        using (IByteSource source = Source(file))
        using (RawFrame frame = ReaderOf(source).ReadFrame(source, Context()))
            Assert.Equal([5.0, 4, 4, 3], frame.Facts.Levels.Black);

        const int Strip = 6521584;
        const int RowBytes = 7056;
        for (int y = 0; y < 32; y++)
        {
            file.AsSpan(Strip + y * RowBytes, 12).Clear();
            file.AsSpan(Strip + (y + 1) * RowBytes - 12, 12).Clear();
        }

        using (IByteSource source = Source(file))
        using (RawFrame frame = ReaderOf(source).ReadFrame(source, Context()))
            Assert.Equal([3.0, 3, 3, 3], frame.Facts.Levels.Black);
    }
}
