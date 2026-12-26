using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.Imaging.Formats.Raw.Nikon;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using Darkraise.Tests.Imaging.Formats.Raw.Canon;
using Darkraise.Tests.Imaging.Formats.Raw.Nikon;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.LibRaw;

// The numbers LibRaw reports for whole files (conformance/raw-vendor-full), or its source for cameras without a free file.
public class LaterFactsTests
{
    private const ushort ColorData = 0x4001;

    [Theory]
    [InlineData("Pentax", "K-1 Mark II", 4832, 3238, 0, 18, 4832, 3220)]
    [InlineData("Pentax", "K-3 Mark III", 6304, 4224, 26, 34, 6224, 4160)]
    [InlineData("Pentax", "K-3 Mark III Monochrome", 6304, 4224, 26, 34, 6224, 4160)]
    [InlineData("Samsung", "EX2F", 4176, 3058, 24, 16, 4040, 3029)]
    [InlineData("Olympus", "TG-5", 4040, 3016, 0, 0, 4014, 3016)]
    [InlineData("Olympus", "TG-6", 4040, 3016, 0, 0, 4014, 3016)]
    [InlineData("Olympus", "TG-7", 4040, 3016, 0, 0, 4014, 3016)]
    [InlineData("Fujifilm", "X-T10", 4992, 3296, 6, 0, 4934, 3296)]
    [InlineData("Fujifilm", "X-S20", 6336, 4182, 0, 6, 6252, 4176)]
    [InlineData("Fujifilm", "X-T3", 6384, 4182, 0, 6, 6246, 4170)]
    [InlineData("Fujifilm", "X-T50", 7872, 5196, 0, 6, 7752, 5178)]
    [InlineData("Fujifilm", "GFX50S II", 8472, 6210, 0, 0, 8280, 6208)]
    [InlineData("Fujifilm", "GFX100 II", 11808, 8754, 0, 2, 11662, 8746)]
    [InlineData("Hasselblad", "X1D", 8384, 6304, 48, 96, 8278, 6208)]
    [InlineData("Sony", "ILCE-7S", 2816, 1876, 0, 0, 2784, 1876)]
    [InlineData("Sony", "ILCE-7RM4", 9600, 6376, 0, 0, 9568, 6376)]
    public void A_sensor_has_its_lit_part(
        string make,
        string model,
        int width,
        int height,
        int left,
        int top,
        int across,
        int down
    ) => Assert.Equal(new RectI(left, top, across, down), LaterFacts.LitPart(make, model, width, height));

    // Twelve bits in the high ones of a word; other cameras of the same form count their levels in the twelve.
    [Theory]
    [InlineData("COOLPIX P7700", 65504)]
    [InlineData("COOLPIX P7800", 65504)]
    [InlineData("COOLPIX P330", 4095)]
    public void Two_Nikons_count_their_levels_in_whole_words(string model, double white)
    {
        byte[] row = new byte[4032 * 2];
        row[0] = 0x12;
        row[1] = 0x30;
        byte[] file = new NikonTestFile
        {
            Model = model,
            Width = 4032,
            Height = 1,
            Compression = 34713,
            Pattern = [2, 1, 1, 0],
            Strips = [row],
        }.Build();

        using RawFrame frame = new NikonReader().ReadFrame(CameraStream.Source(file), CameraStream.Context());

        Assert.Equal(white == 65504 ? 0x1230 : 0x123, frame.Row(0)[0]);
        Assert.Equal([white], frame.Facts.Levels.White);
    }

    [Theory]
    [InlineData("Sony", "ILCE-7M3", 2816, 1876)]
    [InlineData("Olympus", "TG-4", 4640, 3472)]
    [InlineData("Olympus", "TG-5", 26, 10)]
    [InlineData("Pentax", "K-1", 4832, 18)]
    public void Another_camera_or_a_picture_too_small_has_none(string make, string model, int width, int height) =>
        Assert.Null(LaterFacts.LitPart(make, model, width, height));

    [Theory]
    [InlineData(5344, 3950, 98, 18, 5246, 3932, 2, 70)] // PowerShot SX70 HS
    [InlineData(5376, 3574, 258, 162, 5118, 3412, 130, 124)] // EOS R5 Mark II, cropped
    public void Two_Canon_sensors_are_known_by_their_size(
        int width,
        int height,
        int left,
        int top,
        int litWidth,
        int litHeight,
        int coveredLeft,
        int coveredWidth
    )
    {
        CanonMargins margins = CanonMargins.Of(width, height, 0, new CanonCamera { Model = "" });

        Assert.Equal(new RectI(left, top, litWidth, litHeight), margins.ActiveArea);
        Assert.Equal(new RectI(coveredLeft, top, coveredWidth, litHeight), margins.Covered[0]);
        Assert.Equal([0, 1, 1, 2], margins.Mosaic.Colors);
    }

    // Red, green, green and blue at the places of LibRaw's layouts, in a table of the numbers of the places.
    [Theory]
    [InlineData(582, 0, 0x19, 0xA6)]
    [InlineData(653, 0, 0x22, 0x11E)]
    [InlineData(796, 1, 0x3F, 0xC4)]
    [InlineData(692, 3, 0x3F, 0xE7)]
    [InlineData(1227, 5, 0x3F, 0x2B4)]
    [InlineData(1250, 6, 0x3F, 0x2CB)]
    [InlineData(1346, 9, 0x3F, 0x2CF)]
    [InlineData(1273, 10, 0x3F, 0x1DF)]
    [InlineData(1312, 10, 0x3F, 0x1F8)]
    [InlineData(1506, 11, 0x3F, 0x2D8)]
    [InlineData(1560, 12, 0x3F, 0x30A)]
    [InlineData(1353, 14, 0x3F, 0x22C)]
    [InlineData(5120, 0xFFFC, 0x47, 0x14D)]
    [InlineData(5120, 0xFFFD, 0x47, 0x108)]
    [InlineData(1816, 18, 0x47, 0x318)]
    [InlineData(3656, 33, 0x55, 0x326)]
    [InlineData(3778, 48, 0x69, 0x27C)]
    [InlineData(3778, 66, 0x69, 0x290)]
    [InlineData(4528, 64, 0x69, 0x290)]
    public void Each_layout_of_the_colour_data_has_its_places(int length, int version, int gains, int black)
    {
        long[] data = [.. Enumerable.Range(0, length).Select(i => (long)i)];
        data[0] = version;

        CanonCamera camera = Read((ColorData, data));

        Assert.Equal([gains, gains + 1, gains + 3], camera.Gains);
        Assert.Equal([black, black + 1, black + 2, black + 3], camera.Black);
    }

    [Fact]
    public void A_black_of_zeros_gives_way_to_the_other_place()
    {
        long[] data = new long[1816];
        for (int i = 0; i < 4; i++)
            data[0x149 + i] = 500 + i;

        Assert.Equal([500, 501, 502, 503], Read((ColorData, data)).Black);
        Assert.Empty(Read((ColorData, new long[1816])).Black);
    }

    [Theory]
    [InlineData("S7000", 167, 119, 150, 105)]
    [InlineData("S2Pro", 163, 125, 146, 110)]
    [InlineData("S5000", 163, 125, 146, 110)]
    [InlineData("S20Pro", 163, 125, 146, 110)]
    [InlineData("F700", 146, 110, 131, 97)]
    [InlineData("S3Pro", 163, 125, 163, 125)]
    public void Five_Fujifilm_cameras_state_red_and_blue_too_high(
        string model,
        int statedRed,
        int statedBlue,
        int red,
        int blue
    ) => Assert.Equal([red, 80, blue], LaterFacts.FujifilmGains(model, [statedRed, 80, statedBlue]));

    [Fact]
    public void Kodaks_gains_are_whole_numbers() => Assert.Equal([333, 1000, 1428], LaterFacts.KodakGains(3000, 1000, 700)!);

    private static CanonCamera Read(params (ushort Tag, long[] Values)[] entries) =>
        CanonCamera.Read("EOS", CanonFiles.Note(entries), null);
}
