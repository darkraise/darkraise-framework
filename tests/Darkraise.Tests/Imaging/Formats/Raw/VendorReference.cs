using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Fujifilm;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw;

// What a reader says of a file against the facts LibRaw 0.22.1 states for the same bytes, or, for a GPR, the file's own tags.
// The exceptions are the files whose own statements are the better source, and the numbers LibRaw has from no file.
internal static class VendorReference
{
    // Canon sensors without a row in dcraw's table: LibRaw leaves out the last column and row that the file states.
    private static readonly HashSet<string> s_wholeAreas = ["canon-eos-5ds", "canon-eos-r5", "canon-eos-r6"];

    // The files state a matrix of their own; LibRaw has one of its table, rounded to four digits.
    private static readonly HashSet<string> s_ownMatrices = ["hasselblad-h3d", "hasselblad-x1d"];

    public static void AssertFacts(VendorCase item, RawFrame frame)
    {
        RawFrameFacts facts = frame.Facts;
        JsonElement stated = item.Facts;
        string decoder = stated.GetProperty("decoder").GetString()!;
        if (decoder == "vc5")
        {
            Assert.Equal(Numbers(stated, "pattern"), facts.Mosaic!.Colors.Select(color => (double)color));
            Assert.Equal(Numbers(stated, "black"), facts.Levels.Black);
            Assert.Equal(Numbers(stated, "white"), facts.Levels.White);
            return;
        }

        // LibRaw's area and levels of a Foveon file come from a table, and it states no colours; SigmaCorpusTests has them.
        if (decoder == "x3f_load_raw()")
            return;

        AssertColor(item, facts.Color);
        if (stated.TryGetProperty("superCcd", out _))
        {
            AssertSuperCcd(item, frame);
            return;
        }

        AssertUpright(item, frame);
        Assert.Equal(facts.Crop, RectI.Intersect(facts.Crop, facts.ActiveArea with { X = 0, Y = 0 }));
    }

    private static void AssertUpright(VendorCase item, RawFrame frame)
    {
        RawFrameFacts facts = frame.Facts;
        JsonElement stated = item.Facts;
        Assert.Equal(AreaOf(item, frame), facts.ActiveArea);
        if (stated.TryGetProperty("phaseOne", out JsonElement back))
        {
            // Black comes off with the first stored correction. Formats 3, 5 and 8 are shifted left by two.
            int whitest = back.GetProperty("format").GetInt32() is 3 or 5 or 8 ? 65_532 : 65_535;
            Assert.Equal([0], facts.Levels.Black);
            Assert.Equal([whitest - back.GetProperty("black").GetInt32()], facts.Levels.White);
        }
        else
        {
            double white = stated.GetProperty("white").GetDouble();
            Assert.All(facts.Levels.White, level => Assert.Equal(white, level));
            if (facts.Mosaic is not null)
            {
                int side = facts.Mosaic.Columns;
                Assert.Equal(item.Black(side, side), Places(facts.Levels, side));
            }
        }

        if (facts.Mosaic is { Columns: 6 } mosaic)
            Assert.Equal(Numbers(stated, "xtrans"), mosaic.Colors.Select(color => (double)color));
        else if (facts.Mosaic is { } bayer)
            Assert.Equal(Bayer(Whole(item).Facts), bayer.Colors);
        else
            Assert.Equal(stated.GetProperty("colors").GetInt32(), frame.Channels);
    }

    // LibRaw's facts are those of the picture turned upright: the stored part is dcraw's `fuji_width` columns, twice as many
    // where the columns and not the rows are shifted, and the height less the same margin above and below.
    private static void AssertSuperCcd(VendorCase item, RawFrame frame)
    {
        RawFrameFacts facts = frame.Facts;
        double[] grid = Numbers(item.Facts, "superCcd");
        RectI area = item.Area("area");
        int columns = (int)grid[0] << (grid[1] == 0 ? 1 : 0);
        Assert.Equal(new RectI(area.X, area.Y, columns, frame.Height - 2 * area.Y), facts.ActiveArea);
        Assert.IsType<SuperCcdDiamondCorrection>(Assert.Single(facts.LinearCorrections));

        double common = item.Facts.GetProperty("black").GetDouble();
        double[] byColor = Numbers(item.Facts, "cblack")[..4];
        double[][] blacks =
        [
            [common + byColor[0]],
            [common + byColor[1], common + byColor[3]],
            [common + byColor[2]],
        ];
        RawMosaic mosaic = facts.Mosaic!;
        for (int place = 0; place < mosaic.Colors.Length; place++)
        {
            (int row, int column) = Math.DivRem(place, mosaic.Columns);
            RawLevels levels = facts.Levels;
            double black = levels.Black[row % levels.BlackRows * levels.BlackColumns + column % levels.BlackColumns];
            Assert.Contains(black, blacks[mosaic.Colors[place]]);
        }

        Assert.Equal([item.Facts.GetProperty("white").GetDouble()], facts.Levels.White);
    }

    private static void AssertColor(VendorCase item, RawCameraColor color)
    {
        if (item.Facts.GetProperty("colors").GetInt32() == 1)
        {
            // LibRaw keeps the first column of a matrix that a sensor without filters does not have.
            Assert.Equal([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], color.RgbCam);
            return;
        }

        double[] gains = Numbers(item.Facts, "camMul");
        if (item.Id == "nikon-d4s")
        {
            // The camera has applied the gains that LibRaw states, and the samples are sRGB's colours.
            Assert.Equal([1, 1, 1], color.CamMul[..3]);
            Assert.Equal([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], color.RgbCam);
            return;
        }

        // LibRaw's -1 and 0 stand for a file that states no gains.
        if (gains[0] <= 0)
            Assert.Equal([0, 0, 0], color.CamMul[..3]);
        else
        {
            Assert.Equal(gains[0] / gains[1], color.CamMul[0] / color.CamMul[1], 1e-5);
            Assert.Equal(gains[2] / gains[1], color.CamMul[2] / color.CamMul[1], 1e-5);
        }

        if (!LaterFolder.IsPresent)
            return;
        // An FFF's own matrix; LibRaw takes its table's row for the sensor, which differs by up to 0.2.
        if (item.Id == "hasselblad-h4d-40")
            return;
        double tolerance = s_ownMatrices.Contains(item.Id) ? 5e-4 : 1e-5;
        double[] matrix = Numbers(item.Facts, "rgbCam");
        for (int i = 0; i < matrix.Length; i++)
            Assert.Equal(matrix[i], color.RgbCam[i], tolerance);
    }

    private static RectI AreaOf(VendorCase item, RawFrame frame)
    {
        RectI area = Whole(item).Area("area");
        if (s_wholeAreas.Contains(item.Id))
            area = area with { Width = area.Width + 1, Height = area.Height + 1 };
        return RectI.Intersect(area, new RectI(0, 0, frame.Width, frame.Height));
    }

    // LibRaw knows a Hasselblad's borders by the columns and the rows, so it finds them in the whole file alone.
    private static VendorCase Whole(VendorCase item) =>
        item.Id.StartsWith("hasselblad", StringComparison.Ordinal)
            ? VendorCase.Load("full").Single(whole => whole.Id == item.Id)
            : item;

    private static int[] Places(RawLevels levels, int side) =>
        [
            .. Enumerable
                .Range(0, side * side)
                .Select(place =>
                    (int)levels.Black[place / side % levels.BlackRows * levels.BlackColumns + place % side % levels.BlackColumns]
                ),
        ];

    // Two bits a place, the second green as 3.
    private static byte[] Bayer(JsonElement facts)
    {
        uint filters = facts.GetProperty("filters").GetUInt32();
        return
        [
            .. Enumerable
                .Range(0, 4)
                .Select(place => (byte)(filters >> place * 2 & 3) is var color && color == 3 ? (byte)1 : color),
        ];
    }

    private static double[] Numbers(JsonElement facts, string name) =>
        [.. facts.GetProperty(name).EnumerateArray().Select(value => value.GetDouble())];
}
