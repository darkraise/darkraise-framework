using Darkraise.Imaging;
using Darkraise.Tests.Models.Building;

namespace Darkraise.Tests.Models.Painting;

/// <summary>A thin white line along typed points, on black parts whose places are known.</summary>
public sealed class LineLayerTests
{
    private const string Sleeve = """, "lids": false, "modifiers": [{ "kind": "thickness", "by": 3 }]""";

    [Fact]
    public void ALineAsAViewSeesIt_LandsOnTheFrontAlone()
    {
        PaintedFigure figure = Seen(""" "view": "front", "points": [[-15, 140, 4], [0, 140, 4], [15, 140, 4]] """, Sleeve);

        foreach (int x in new[] { -14, 0, 14 })
        {
            Assert.InRange(figure.At("a", x, -20, 140).R, 250, 255);
            Assert.InRange(figure.At("a", x, -20, 142).R, 60, 195);
            Assert.Equal(0, figure.At("a", x, -20, 148).R);
            Assert.Equal(0, figure.At("a", x, -20, 132).R);
            Assert.Equal(0, figure.At("a", x, 20, 140).R);
        }

        // The inside of the back faces the viewer too, but the front hides it.
        Assert.Equal(0, figure.At("a", 0, 16, 140).R);
        Assert.Equal(0, figure.At("a", 25, -12, 140).R);
    }

    [Fact]
    public void ItsWidth_ChangesFromPointToPoint()
    {
        PaintedFigure figure = Seen(""" "view": "front", "width": 2, "points": [[0, 110], [0, 170, 12]] """);

        Assert.InRange(figure.At("a", 0, -20, 114).R, 250, 255);
        Assert.Equal(0, figure.At("a", 4, -20, 114).R);
        Assert.InRange(figure.At("a", 0, -20, 168).R, 250, 255);
        Assert.InRange(figure.At("a", 4, -20, 168).R, 200, 255);
        Assert.Equal(0, figure.At("a", 13, -20, 168).R);
    }

    [Fact]
    public void WhereItCrossesItself_TheOrderOfItsPointsChangesNothing()
    {
        string[] points = ["[-15, 120, 2]", "[15, 160, 14]", "[-15, 160, 0.5]", "[15, 120, 6]", "[-15, 140, 10]", "[15, 140, 0]"];
        PaintedFigure Line(IEnumerable<string> points) => Seen($""" "view": "front", "points": [{string.Join(", ", points)}] """);
        PaintedFigure one = Line(points);
        PaintedFigure other = Line(points.Reverse());

        var seen = new List<int>();
        for (int x = -18; x <= 18; x += 2)
        {
            for (int row = 112; row <= 168; row += 2)
            {
                seen.Add(one.At("a", x, -20, row).R);
                Assert.InRange(other.At("a", x, -20, row).R - seen[^1], -1, 1);
            }
        }

        Assert.True(seen.Count(value => value is > 20 and < 235) > 20, "hardly a place lies on the line's soft edge");
    }

    [Fact]
    public void ALineThinnerThanATexel_IsFaintInsteadOfBroken()
    {
        PaintedFigure figure = Seen(""" "view": "front", "width": 0.15, "points": [[-14, 122], [14, 158]] """);

        // The texel a place of the line lies in may be the one beside it.
        int[] along =
        [
            .. Enumerable
                .Range(-12, 25)
                .Select(x => new[] { -0.3, 0, 0.3 }.Max(off => figure.At("a", x, -20, 140 + off + (x * 36.0 / 28)).R)),
        ];

        Assert.All(along, value => Assert.InRange(value, 10, 160));
    }

    [Fact]
    public void TypedPlaces_AreLaidOnTheSkin_OnAMeltToo()
    {
        // The points lie some dots before and behind the skin, and the way between them through the melt.
        PaintedFigure figure = PaintedFigure.Of(
            """
            { "name": "a", "shape": "melt", "size": 3, "triangles": 600, "colour": "#000000",
              "paint": [{ "kind": "line", "colour": "#FFFFFF", "width": 5, "points": [[0, -24, 140], [17, -17, 140], [21, 0, 140]] }],
              "pieces": [{ "shape": "tube", "columns": 24, "path": [[0, 0, 100, 20], [0, 0, 180, 20]] }] }
            """
        );
        int At(double degrees, double row)
        {
            (double sin, double cos) = Math.SinCos(degrees * Math.PI / 180);
            return figure.At("a", 20 * sin, -20 * cos, row).R;
        }

        foreach (int degrees in new[] { 5, 22, 45, 68, 85 })
        {
            Assert.InRange(At(degrees, 140), 200, 255);
            Assert.Equal(0, At(degrees, 150));
            Assert.Equal(0, At(degrees + 180, 140));
        }
    }

    [Theory]
    [InlineData(""" "view": "front", "points": [[10, 120, 4], [10, 160, 4]] """)]
    [InlineData(""" "points": [[10, -20, 120, 4], [10, -20, 160, 4]] """)]
    public void ItIsOnTheOtherSideToo_WhenAskedForOrMadeByAMirror(string keys)
    {
        PaintedFigure one = Seen(keys);
        PaintedFigure both = Seen(keys + """, "both": true""");
        PaintedFigure arms = SeenFigure.Paint(
            SeenFigure.Plain(),
            $$"""
            { "name": "arm.L", "shape": "tube", "colour": "#000000", "columns": 16, "path": [[14, -12, 100, 8], [14, -12, 180, 8]],
              "paint": [{ "kind": "line", "colour": "#FFFFFF", {{keys}} }], "modifiers": [{ "kind": "mirror" }] }
            """
        );

        Assert.InRange(one.At("a", 10, -19, 140).R, 250, 255);
        Assert.Equal(0, one.At("a", -10, -19, 140).R);
        Assert.InRange(both.At("a", 10, -19, 140).R, 250, 255);
        Assert.InRange(both.At("a", -10, -19, 140).R, 250, 255);
        foreach ((string part, int side) in new[] { ("arm.L", 1), ("arm.R", -1) })
        {
            Assert.InRange(arms.At(part, side * 10, -19, 140).R, 230, 255);
            Assert.InRange(arms.At(part, side * 20, -17, 140).R, 0, 5);
            Assert.Equal(0, arms.At(part, side * 14, -4, 140).R);
        }
    }

    [Fact]
    public void ItCountsAsNumbers_AndNotAsCopied()
    {
        PaintedFigure figure = Seen(""" "view": "front", "width": 3, "points": [[-10, 140], [10, 140, 2]] """);

        // The sheet's side, the width and the two points.
        Assert.Equal(7, figure.Figure.PaintNumbers);
        Assert.Equal((0, 0), (figure.Figure.Sheet!.CopiedShare, figure.Figure.Sheet!.CreasedShare));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(201)]
    public void MoreThan200Points_AreRefused(int count)
    {
        string points = string.Join(", ", Enumerable.Range(0, count).Select(i => $"[0, -20, {100 + (i * 0.4)}]"));
        void Read() => Figures.Read(PaintedFigure.Text(Black($$""" "points": [{{points}}] """, "")));

        if (count <= 200)
        {
            Read();
            return;
        }

        var error = Assert.Throws<MalformedFileException>(Read);
        Assert.Equal("parts[0].paint[0].points: the list has 201 entries, allowed are 2 to 200", error.Message);
    }

    [Fact]
    public void AnUnknownView_IsNamedWithTheNearest()
    {
        var error = Assert.Throws<MalformedFileException>(() => Seen(""" "view": "frond", "points": [[0, 1], [0, 2]] """));

        Assert.StartsWith("parts[0].paint[0].view: ", error.Message, StringComparison.Ordinal);
        Assert.Contains("'front'", error.Message, StringComparison.Ordinal);
    }

    private static PaintedFigure Seen(string keys, string more = "") => SeenFigure.Paint(SeenFigure.Plain(), Black(keys, more));

    private static string Black(string keys, string more) =>
        $$"""
            { {{SeenFigure.Block}}, "columns": 48, "colour": "#000000", "paint": [{ "kind": "line", "colour": "#FFFFFF", {{keys}} }]{{more}} }
            """;
}
