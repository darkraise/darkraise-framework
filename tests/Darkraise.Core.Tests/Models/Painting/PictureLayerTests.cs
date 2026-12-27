using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Painting;
using Darkraise.Tests.Models.Building;
using Darkraise.Tests.Models.Comparing;

namespace Darkraise.Tests.Models.Painting;

/// <summary>Paint taken out of pictures that are drawn here, so that it is known where it has to land.</summary>
public sealed class PictureLayerTests
{
    private static readonly (double, double, double) Red = (220, 30, 40);
    private static readonly (double, double, double) Dark = (30, 30, 60);

    [Fact]
    public void AnArea_LandsWhereTheViewShowsItAndNotOnTheBack()
    {
        PaintedFigure figure = SeenFigure.Paint(
            SeenFigure.Plain().Patch(10, 120, 20, 130, Red),
            Black("""{ "kind": "picture", "view": "front", "from": [5, 115], "to": [25, 135], "edge": 1 }""")
        );

        IsNear(Red, figure.At("a", 15, -20, 125));
        IsNear((200, 200, 210), figure.At("a", 7.5, -20, 125));
        IsNear((0, 0, 0), figure.At("a", 15, 20, 125));
        IsNear((0, 0, 0), figure.At("a", -15, -20, 125));
        IsNear((0, 0, 0), figure.At("a", 15, -20, 140));
        IsNear((0, 0, 0), figure.At("a", 0, -20, 125));
    }

    [Fact]
    public void AnArea_IsLaidOnAsTheViewerSawItFromNearBy()
    {
        // From 100 dots away, what lies 20 dots before the middle is drawn a quarter larger round the eye at row 100.
        PaintedFigure figure = SeenFigure.PaintFrom(
            """ "distance": 100, "eyeRow": 100 """,
            SeenFigure.Plain().Patch(4, 129, 7, 134, Red),
            Black("""{ "kind": "picture", "view": "front", "from": [-30, 105], "to": [30, 175] }""")
        );

        IsNear(Red, figure.At("a", 4.4, -20, 125));
        IsNear((200, 200, 210), figure.At("a", 0, -20, 125));
        IsNear((200, 200, 210), figure.At("a", 4.4, -20, 131));
    }

    [Fact]
    public void TheWallBehind_IsNotSeenAndNotPainted()
    {
        PaintedFigure figure = SeenFigure.Paint(
            SeenFigure.Plain(),
            Black(
                """{ "kind": "picture", "view": "front", "from": [-25, 110], "to": [25, 170] }""",
                """, "lids": false, "modifiers": [{ "kind": "thickness", "by": 3 }]"""
            )
        );

        IsNear((200, 200, 210), figure.At("a", 0, -20, 140));
        IsNear((0, 0, 0), figure.At("a", 0, 16.9, 140));
    }

    [Fact]
    public void OnlyMarks_LeavesTheColourOfTheGroundAlone()
    {
        // The skin of the picture is darker towards one side, and of another colour than the part.
        DrawnPicture front = SeenFigure
            .Plain()
            .Draw((x, y) => x > 60 && x < 140 && y > 90 && y < 190, (x, _) => (310 - x, 270 - x, 250 - x, 255))
            .Patch(-5, 130, 5, 140, Dark)
            .Patch(8, 130, 12, 140, (255, 255, 255));
        string part = Black("""{ "kind": "picture", "view": "front", "from": [-25, 110], "to": [25, 170], "onlyMarks": true }""")
            .Replace("#000000", "#C8DCB4", StringComparison.Ordinal);
        PaintedFigure figure = SeenFigure.Paint(front, part);

        foreach (double x in new double[] { -20, -8, 0, 8, 20 })
            IsNear((200, 220, 180), figure.At("a", x, -20, 160), 5);
        IsNear(Dark, figure.At("a", 0, -20, 135));
        IsNear((255, 255, 255), figure.At("a", 10, -20, 135));
        Assert.InRange(figure.Figure.Sheet!.CopiedShare, 0.005, 0.03);
    }

    [Fact]
    public void OnlyMarks_OfAPictureThatIsClearRoundIts_TakesAllItShows()
    {
        DrawnPicture print = new DrawnPicture(40, 40).Draw(
            (x, y) => x > 10 && x < 30 && y > 10 && y < 30,
            (_, _) => (20, 20, 20, 255)
        );
        string part = Black(
                """{ "kind": "picture", "picture": "print.png", "turn": 0, "from": [-10, 130], "to": [10, 150], "onlyMarks": true }"""
            )
            .Replace("#000000", "#E8C09A", StringComparison.Ordinal);
        PaintedFigure figure = PaintedFigure.Read(PaintedFigure.Text(part), _ => ByteSource.FromMemory(print.Png()));

        IsNear((20, 20, 20), figure.At("a", 0, -20, 140));
        IsNear((232, 192, 154), figure.At("a", 8, -20, 132));
    }

    [Fact]
    public void ASkinTheViewerLooksDownOn_IsPaintedFromNearBy()
    {
        // The eye is 100 dots above the lid and 300 away, so that it sees the lid at a slant.
        PaintedFigure figure = SeenFigure.PaintFrom(
            """ "distance": 300, "eyeRow": 0 """,
            SeenFigure.Plain(220, 30, 40),
            Black("""{ "kind": "picture", "view": "front", "from": [-40, 60], "to": [40, 199], "edge": 0 }""")
        );

        IsNear(Red, figure.At("a", 0, 0, 100));
        IsNear((0, 0, 0), figure.At("a", 0, 0, 180));
    }

    [Fact]
    public void Mirror_PutsItOnTheOtherSideTooTurnedRound()
    {
        PaintedFigure figure = SeenFigure.Paint(
            SeenFigure.Plain().Patch(5, 115, 15, 135, Red).Patch(15, 115, 25, 135, Dark),
            Black("""{ "kind": "picture", "view": "front", "from": [4, 114], "to": [26, 136], "mirror": true }""")
        );

        IsNear(Red, figure.At("a", 10, -20, 125));
        IsNear(Dark, figure.At("a", 20, -20, 125));
        IsNear(Red, figure.At("a", -10, -20, 125));
        IsNear(Dark, figure.At("a", -20, -20, 125));
        IsNear((0, 0, 0), figure.At("a", 10, 20, 125));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePartAMirrorMade_GetsWhatThePictureShowsOfItself(bool mirror)
    {
        DrawnPicture front = SeenFigure.Plain().Patch(-30, 110, 0, 170, Red).Patch(0, 110, 30, 170, Dark);
        string more = mirror
            ? """, "from": [0, 100], "to": [35, 180], "mirror": true"""
            : """, "from": [-35, 100], "to": [35, 180]""";
        PaintedFigure figure = SeenFigure.Paint(
            front,
            $$"""
            { "name": "arm.L", "shape": "tube", "colour": "#000000", "path": [[20, 0, 100, 8], [20, 0, 180, 8]],
              "paint": [{ "kind": "picture", "view": "front"{{more}} }], "modifiers": [{ "kind": "mirror" }] }
            """
        );

        IsNear(Dark, figure.At("arm.L", 20, -8, 140));
        IsNear(mirror ? Dark : Red, figure.At("arm.R", -20, -8, 140));
        IsNear((0, 0, 0), figure.At("arm.R", -20, 8, 140));
    }

    [Fact]
    public void AnotherPicture_IsLaidOnWithItsCropAndLetsThroughWhereItIsClear()
    {
        // Ten of its pixels to a dot; fine lines have to be mixed, not picked.
        DrawnPicture badge = new DrawnPicture(300, 200)
            .Draw((x, _) => x > 100 && x < 200, (x, _) => x % 2 == 0 ? (255, 255, 255, 255) : (55, 55, 55, 255))
            .Draw((x, _) => x > 200, (_, _) => (220, 30, 40, 255));
        string part = Black(
            """
            { "kind": "picture", "picture": "sub/badge.png", "crop": [0, 0, 300, 200], "turn": 180, "from": [-15, 130], "to": [15, 150], "edge": 0 }
            """
        );
        PaintedFigure figure = PaintedFigure.Read(
            PaintedFigure.Text(part),
            path => ByteSource.FromMemory((path == "sub/badge.png" ? badge : throw new FileNotFoundException(path)).Png())
        );

        // Seen from the back, the left of the picture is the figure's own left.
        IsNear((0, 0, 0), figure.At("a", 10, 20, 140));
        // A texel is three to four pixels wide: at most one line more of the one colour than of the other is in its mean.
        IsNear((155, 155, 155), figure.At("a", 0, 20, 140), 30);
        IsNear(Red, figure.At("a", -10, 20, 140));
        IsNear((0, 0, 0), figure.At("a", -10, -20, 140));
    }

    [Fact]
    public void Creases_DarkenAFoldWithoutTakingItsColour()
    {
        // A soft blue fold across grey cloth, and a red badge, which is another thing and no fold.
        DrawnPicture front = SeenFigure.Plain().Patch(-30, 138, 30, 142, (140, 140, 147)).Patch(-25, 105, -10, 120, Red);
        PaintedFigure figure = SeenFigure.Paint(
            front,
            Black("""{ "kind": "creases", "colour": "#802000", "size": 12 }""")
                .Replace("#000000", "#C8C8D2", StringComparison.Ordinal)
        );

        (int red, int green, int blue) = figure.At("a", 0, -20, 140);
        Assert.True(red is > 125 and < 185 && green < red - 20 && blue < green + 10, $"{red}, {green}, {blue}");
        IsNear((200, 200, 210), figure.At("a", 0, -20, 165), 6);
        IsNear((200, 200, 210), figure.At("a", -17, -20, 112), 6);
        IsNear((200, 200, 210), figure.At("a", 0, 20, 140));
        Assert.Equal(0, figure.Figure.Sheet!.CopiedShare);
        Assert.InRange(figure.Figure.Sheet!.CreasedShare, 0.005, 0.1);
    }

    [Fact]
    public void Creases_AreOnlyWhereTheirTablesSay()
    {
        DrawnPicture front = SeenFigure
            .Plain()
            .Patch(-30, 123, 30, 127, (140, 140, 147))
            .Patch(-30, 153, 30, 157, (140, 140, 147));
        PaintedFigure figure = SeenFigure.Paint(
            front,
            Black("""{ "kind": "creases", "colour": "#802000", "size": 12, "rows": { "138": 1, "142": 0 } }""")
                .Replace("#000000", "#C8C8D2", StringComparison.Ordinal)
        );

        Assert.InRange(figure.At("a", 0, -20, 125).G, 0, 160);
        IsNear((200, 200, 210), figure.At("a", 0, -20, 155));
    }

    [Fact]
    public void Creases_AreNotOnTheInsideOfASleeveBehindItsFront()
    {
        DrawnPicture front = SeenFigure.Plain().Patch(-30, 138, 30, 142, (140, 140, 147));
        PaintedFigure figure = SeenFigure.Paint(
            front,
            Black(
                    """{ "kind": "creases", "colour": "#802000", "size": 12 }""",
                    """, "lids": false, "modifiers": [{ "kind": "thickness", "by": 3 }]"""
                )
                .Replace("#000000", "#C8C8D2", StringComparison.Ordinal)
        );

        Assert.InRange(figure.At("a", 0, -20, 140).G, 0, 160);
        IsNear((200, 200, 210), figure.At("a", 0, 16, 140));
        IsNear((200, 200, 210), figure.At("a", 0, 20, 140));
    }

    [Fact]
    public void APastedPicture_CountsAsCopied()
    {
        PaintedFigure figure = SeenFigure.Paint(
            SeenFigure.Plain(),
            Black("""{ "kind": "picture", "view": "front", "from": [-10, 120], "to": [10, 160], "edge": 0 }""")
        );

        // The outline is an oval of 60 by 40 dots, 159 round and 80 high, with a lid of 1885 on both ends.
        double share = 20 * 40 / ((158.7 * 80) + (2 * 1885));
        Assert.InRange(figure.Figure.Sheet!.CopiedShare, share * 0.95, share * 1.1);
        Assert.Equal(0, figure.Figure.Sheet!.CreasedShare);
    }

    [Fact]
    public void TheSamePicturesOnOneThreadAndOnMany_AreTheSameBytes()
    {
        byte[] front = SeenFigure.Plain().Patch(-30, 138, 30, 142, (140, 140, 147)).Png();
        FigureFile file = Figures.Read(
            SeenFigure.Text(
                Black(
                    """
                    { "kind": "creases", "colour": "#802000" },
                    { "kind": "picture", "view": "front", "from": [-10, 120], "to": [10, 160], "onlyMarks": true }
                    """
                )
            ),
            null,
            _ => ByteSource.FromMemory(front)
        );
        byte[] Paint(int threads) =>
            FigurePainter
                .Paint(file, FigureBuilder.Build(file), null, new ParallelOptions { MaxDegreeOfParallelism = threads })
                .Glb();

        Assert.Equal(Paint(1), Paint(8));
    }

    [Theory]
    [InlineData("""{ "kind": "picture", "view": "frond", "from": [0, 1], "to": [2, 3] }""", ".view", "'front'")]
    [InlineData("""{ "kind": "picture", "from": [0, 1], "to": [2, 3] }""", "", "'view' or 'picture'")]
    [InlineData(
        """{ "kind": "picture", "view": "front", "picture": "a.png", "from": [0, 1], "to": [2, 3] }""",
        ".picture",
        "'view'"
    )]
    [InlineData("""{ "kind": "picture", "view": "front", "turn": 0, "from": [0, 1], "to": [2, 3] }""", ".turn", "'picture'")]
    [InlineData(
        """{ "kind": "picture", "view": "front", "crop": [0, 0, 1, 1], "from": [0, 1], "to": [2, 3] }""",
        ".crop",
        "'picture'"
    )]
    [InlineData("""{ "kind": "picture", "view": "front", "from": [0, 1], "to": [0, 3] }""", ".to", "right of and below")]
    [InlineData(
        """{ "kind": "picture", "view": "front", "from": [0, 0], "to": [1e-30, 4.9e-324], "onlyMarks": true }""",
        ".to",
        "less than 0.1 dots"
    )]
    [InlineData("""{ "kind": "picture", "view": "front", "to": [2, 3] }""", "", "'from' is missing")]
    [InlineData("""{ "kind": "picture", "picture": "none.png", "from": [0, 1], "to": [2, 3] }""", ".picture", "none.png")]
    [InlineData(
        """{ "kind": "picture", "picture": "a.png", "crop": [0, 0, 201, 1], "from": [0, 1], "to": [2, 3] }""",
        ".crop",
        "200 by 200"
    )]
    [InlineData(
        """{ "kind": "picture", "picture": "a.png", "crop": [5, 0, 5, 1], "from": [0, 1], "to": [2, 3] }""",
        ".crop",
        "left"
    )]
    [InlineData("""{ "kind": "creases" }""", "", "'colour' is missing")]
    [InlineData("""{ "kind": "creases", "colour": "red", "rows": {} }""", ".rows", "at least one strength")]
    public void AWrongPictureLayer_IsNamedWithItsPlace(string layer, string place, string says)
    {
        var error = Assert.Throws<MalformedFileException>(() =>
            Figures.Read(
                SeenFigure.Text(Black(layer)),
                null,
                path =>
                    path == "none.png" ? throw new FileNotFoundException(path) : ByteSource.FromMemory(SeenFigure.Plain().Png())
            )
        );

        Assert.StartsWith($"parts[0].paint[0]{place}: ", error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "kind": "picture", "view": "front", "from": [0, 1], "to": [2, 3] }""", ".view")]
    [InlineData("""{ "kind": "creases", "colour": "red" }""", ".kind")]
    public void AViewInAFileWithoutPictures_IsRefused(string layer, string place)
    {
        var error = Assert.Throws<MalformedFileException>(() => Figures.Read(PaintedFigure.Text(Black(layer))));

        Assert.StartsWith($"parts[0].paint[0]{place}: ", error.Message, StringComparison.Ordinal);
        Assert.Contains("'views'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APictureOutsideTheLimits_IsRefusedBeforeMemoryIsTaken()
    {
        const string Pasted = """{ "kind": "picture", "picture": "large.png", "from": [0, 1], "to": [2, 3] }""";
        // 30,000 by 30,000 pixels by its head, whose check sum is right; there is nothing behind it.
        byte[] large = new DrawnPicture(1, 1).Png();
        large[18] = large[22] = 0x75;
        large[19] = large[23] = 0x30;
        BinaryPrimitives.WriteUInt32BigEndian(large.AsSpan(29), Crc32.Compute(large.AsSpan(12, 17)));

        long before = GC.GetAllocatedBytesForCurrentThread();
        var error = Assert.Throws<ModelLimitExceededException>(() =>
            Figures.Read(PaintedFigure.Text(Black(Pasted)), null, _ => ByteSource.FromMemory(large))
        );

        Assert.StartsWith("parts[0].paint[0].picture: ", error.Message, StringComparison.Ordinal);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 50_000_000);
    }

    [Fact]
    public void ThePicturesOfLayers_CountWithThoseOfTheViews()
    {
        const string Pasted = """{ "kind": "picture", "picture": "a.png", "from": [0, 1], "to": [2, 3] }""";
        string text = SeenFigure.Text(Black(Pasted));
        var limits = new BuildLimits { References = ReferenceLimits.Default with { MaxTotalPixels = 3 * 200 * 200 } };
        int opened = 0;
        IByteSource Open(string path)
        {
            opened++;
            return ByteSource.FromMemory(SeenFigure.Plain().Png());
        }

        Figures.Read(text, limits, Open);
        Assert.Equal(3, opened);
        // The same picture on two layers is opened once.
        Figures.Read(SeenFigure.Text(Black(Pasted + ", " + Pasted)), limits, Open);
        Assert.Equal(6, opened);

        var error = Assert.Throws<ModelLimitExceededException>(() =>
            Figures.Read(text, limits with { References = limits.References with { MaxTotalPixels = (3 * 200 * 200) - 1 } }, Open)
        );
        Assert.StartsWith("parts[0].paint[0].picture: ", error.Message, StringComparison.Ordinal);
    }

    /// <summary>The block in black under some layers.</summary>
    private static string Black(string layers, string more = "") =>
        $$"""{ {{SeenFigure.Block}}, "columns": 48, "colour": "#000000", "paint": [{{layers}}]{{more}} }""";

    private static void IsNear((double R, double G, double B) wanted, (int R, int G, int B) colour, double play = 4) =>
        Assert.True(
            Math.Abs(colour.R - wanted.R) <= play
                && Math.Abs(colour.G - wanted.G) <= play
                && Math.Abs(colour.B - wanted.B) <= play,
            $"{colour}, wanted {wanted}"
        );
}
