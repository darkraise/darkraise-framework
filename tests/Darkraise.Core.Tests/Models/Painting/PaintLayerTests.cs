using Darkraise.Models;
using Darkraise.Models.Painting;
using Darkraise.Tests.Models.Building;

namespace Darkraise.Tests.Models.Painting;

/// <summary>The layers of paint on parts whose places are known: black, 60 dots wide and 40 deep, from row 100 to 180.</summary>
public sealed class PaintLayerTests
{
    private const string Rows = """ "rows": { "100": [-30, 30, -20, 20], "180": [-30, 30, -20, 20] } """;

    [Fact]
    public void ARamp_GrowsAlongTheShapeToItsColourAtItsEnd()
    {
        PaintedFigure figure = Loft("""{ "kind": "ramp", "colour": "#FFFFFF" }""");

        IsGrey(figure.At("a", 30, 0, 101), 3);
        IsGrey(figure.At("a", 0, -20, 140), 128);
        IsGrey(figure.At("a", 30, 0, 179), 252);
    }

    [Theory]
    [InlineData("")]
    [InlineData(""", "crowd": 2""")]
    [InlineData(""", "crowd": 0.6""")]
    public void ARampAcross_LandsAtItsAngleHoweverCloseTheColumnsStand(string more)
    {
        PaintedFigure figure = Loft(
            """{ "kind": "ramp", "colour": "red", "across": { "0": 0, "0.25": 1, "0.5": 0 } }""",
            more + """, "columns": 48"""
        );

        Assert.InRange(figure.At("a", 30, 0, 140).R, 245, 255);
        Assert.InRange(figure.At("a", 0, -20, 140).R, 0, 10);
        Assert.InRange(figure.At("a", 0, 20, 140).R, 0, 10);
        Assert.InRange(figure.At("a", -30, 0, 140).R, 0, 2);
        // The lids are fans of triangles round a middle that has no angle of its own.
        Assert.InRange(figure.At("a", 15, 0, 100).R, 235, 255);
        Assert.InRange(figure.At("a", 0, -10, 100).R, 0, 20);
        Assert.InRange(figure.At("a", -15, 0, 180).R, 0, 2);
    }

    [Fact]
    public void ARampAcrossAnArc_BeginsAndEndsAtItsEdges()
    {
        PaintedFigure figure = Loft(
            """{ "kind": "ramp", "colour": "#FFFFFF", "across": { "0": 0, "1": 1 } }""",
            """, "arc": [0, 180], "columns": 30, "modifiers": [{ "kind": "thickness", "by": 1 }]"""
        );

        IsGrey(figure.At("a", 0, -20, 140), 2);
        IsGrey(figure.At("a", 30, 0, 140), 128);
        IsGrey(figure.At("a", 0, 20, 140), 253);
    }

    [Fact]
    public void ARampByRowsOrBetweenTwoPoints_WorksOnAMeltToo()
    {
        PaintedFigure figure = Melt(
            """
            { "kind": "ramp", "colour": "red", "rows": { "120": 0, "160": 1 } },
            { "kind": "ramp", "colour": "#0000FF", "between": [[0, 0, 0], [10, 0, 0]], "by": 0.5 }
            """
        );

        Assert.Equal((0, 0, 0), figure.At("a", -10, 0, 115));
        (int red, _, int blue) = figure.At("a", -10, 0, 140);
        Assert.InRange(red, 120, 136);
        Assert.Equal(0, blue);
        (red, _, blue) = figure.At("a", 10, 0, 165);
        Assert.InRange(red, 126, 130);
        Assert.InRange(blue, 126, 130);
    }

    [Fact]
    public void ASpot_FadesWithItsDistanceAndIsOnBothSides()
    {
        const string Spot = """{ "kind": "spot", "colour": "#FFFFFF", "at": [30, 0, 140], "size": [100, 100, 10], "by": 0.5""";
        PaintedFigure figure = Loft(Spot + " }");

        IsGrey(figure.At("a", 30, 0, 140), 127);
        IsGrey(figure.At("a", 30, 0, 150), 47);
        IsGrey(figure.At("a", 30, 0, 175), 0);
        IsGrey(Loft(Spot.Replace("[100,", "[10,", StringComparison.Ordinal) + " }").At("a", -30, 0, 140), 0);
        IsGrey(Loft(Spot.Replace("[100,", "[10,", StringComparison.Ordinal) + """, "both": true }""").At("a", -30, 0, 140), 127);
    }

    [Fact]
    public void ATable_LandsWhereItSays()
    {
        PaintedFigure figure = Loft(
            """
            { "kind": "table", "colours": {
                "0": ["#FFFFFF", "red", "#0000FF", null, "#FFFFFF"],
                "0.5": ["#FFFFFF", "red", "#0000FF", null, "#FFFFFF"],
                "0.51": [null],
                "1": [null] } }
            """
        );

        IsGrey(figure.At("a", 0, -20, 120), 255, 14);
        Assert.InRange(figure.At("a", 30, 0, 120).R, 245, 255);
        Assert.InRange(figure.At("a", 0, 20, 120).B, 245, 255);
        IsGrey(figure.At("a", -30, 0, 120), 0);
        IsGrey(figure.At("a", 30, 0, 160), 0);
    }

    [Fact]
    public void Strands_RunAlongTheShapeAsLightAndDarkLines()
    {
        PaintedFigure figure = Strands(""" "light": "#FFFFFF", "dark": "#000000", "count": 12 """);

        // Along the shape two places a tenth of it apart are alike, across it two places as far apart are not.
        (int along, int across) = (0, 0);
        var seen = new List<int>();
        for (int degrees = 0; degrees < 360; degrees += 10)
        {
            int here = At(figure, degrees, 136);
            along += Math.Abs(here - At(figure, degrees, 144));
            across += Math.Abs(here - At(figure, degrees + 15, 136));
            seen.Add(here);
        }

        Assert.True(across > 3 * along, $"across {across}, along {along}");
        Assert.True(seen.Min() < 100 && seen.Max() > 156, $"{seen.Min()} to {seen.Max()}");
        // The skin closes round without a seam.
        Assert.InRange(At(figure, 359.5, 140) - At(figure, 0.5, 140), -12, 12);
    }

    [Theory]
    [InlineData(""" "dark": "#000000" """, 0, 128)]
    [InlineData(""" "light": "#FFFFFF" """, 128, 255)]
    [InlineData(""" "light": "#FFFFFF", "dark": "#000000", "by": 0 """, 128, 128)]
    [InlineData(""" "light": "#FFFFFF", "dark": "#000000", "rows": { "0": 0 } """, 128, 128)]
    public void Strands_StayBetweenTheirColours(string keys, int least, int most)
    {
        PaintedFigure figure = Strands(keys);

        int[] seen = [.. Enumerable.Range(0, 36).Select(i => At(figure, i * 10, 140))];

        Assert.All(seen, value => Assert.InRange(value, least, most));
        Assert.Equal(least != most, seen.Distinct().Count() > 5);
    }

    [Fact]
    public void Strands_DifferBySeedAndByPart()
    {
        const string Keys = """ "light": "#FFFFFF", "dark": "#000000" """;
        int[] Seen(string keys, string part)
        {
            PaintedFigure figure = Strands(keys, part);
            return [.. Enumerable.Range(0, 36).Select(i => At(figure, i * 10, 140, part))];
        }

        int[] usual = Seen(Keys, "a");
        Assert.Equal(usual, Seen(Keys + """, "seed": 1""", "a"));
        Assert.NotEqual(usual, Seen(Keys + """, "seed": 2""", "a"));
        Assert.NotEqual(usual, Seen(Keys, "b"));
    }

    [Fact]
    public void LayersFollowEachOther_AndAMirrorTurnsThemRound()
    {
        PaintedFigure figure = PaintedFigure.Of(
            """
            { "name": "arm.L", "shape": "tube", "colour": "#000000", "columns": 12, "path": [[40, 0, 100, 8], [40, 0, 160, 8]],
              "paint": [ { "kind": "ramp", "colour": "red", "rows": { "0": 1 } },
                         { "kind": "ramp", "colour": "#0000FF", "between": [[32, 0, 0], [48, 0, 0]] } ],
              "modifiers": [{ "kind": "mirror" }] }
            """
        );

        foreach ((string part, int side) in new[] { ("arm.L", 1), ("arm.R", -1) })
        {
            (int red, _, int blue) = figure.At(part, side * 32, 0, 130);
            Assert.True(red > 240 && blue < 15, $"{part}: {red}, {blue}");
            (red, _, blue) = figure.At(part, side * 48, 0, 130);
            Assert.True(red < 15 && blue > 240, $"{part}: {red}, {blue}");
        }
    }

    [Fact]
    public void TheLidsOfAPartAndOfItsMirror_ArePaintedAlike()
    {
        PaintedFigure figure = PaintedFigure.Of(
            """
            { "name": "a.L", "shape": "loft", "colour": "#000000", "columns": 48,
              "rows": { "100": [40, 100, -20, 20], "180": [40, 100, -20, 20] },
              "paint": [{ "kind": "ramp", "colour": "red", "across": { "0": 0, "0.25": 1, "0.5": 0 } }],
              "modifiers": [{ "kind": "mirror" }] }
            """
        );

        foreach ((string part, int side) in new[] { ("a.L", 1), ("a.R", -1) })
        {
            // A quarter round lies at its left end, and nothing of it in the middle of the front.
            Assert.InRange(figure.At(part, side * 85, 0, 100).R, 235, 255);
            Assert.InRange(figure.At(part, side * 70, -10, 100).R, 0, 20);
            Assert.InRange(figure.At(part, side * 55, 0, 180).R, 0, 20);
        }
    }

    [Fact]
    public void RoughAndOpacity_AreMaterialsOverTheSameSheet_AndDetailTakesMoreOfIt()
    {
        const string Tube = """ "shape": "tube", "path": [[0, 0, 100, 8], [0, 0, 160, 8]] """;
        PaintedFigure figure = PaintedFigure.Of(
            $$"""{ "name": "a", "colour": "red", {{Tube}} }""",
            $$"""{ "name": "b", {{Tube}} }""",
            $$"""{ "name": "c", "rough": 0.3, "opacity": 0.4, {{Tube}} }"""
        );
        PaintedFigure detailed = PaintedFigure.Of(
            $$"""{ "name": "a", "detail": 2, {{Tube}} }""",
            $$"""{ "name": "b", {{Tube}} }"""
        );

        Assert.Equal(2, figure.Figure.Model.Materials.Count);
        Assert.Same(figure.MaterialOf("a"), figure.MaterialOf("b"));
        Assert.Equal((1f, AlphaMode.Opaque), (figure.MaterialOf("a").BaseColorFactor.W, figure.MaterialOf("a").AlphaMode));
        ModelMaterial thin = figure.MaterialOf("c");
        Assert.Equal((0.4f, AlphaMode.Blend, 0.3f), (thin.BaseColorFactor.W, thin.AlphaMode, thin.RoughnessFactor));
        Assert.Equal(new TextureSlot(0, 0), thin.BaseColorTexture);
        Assert.InRange(AreaOf(detailed, "a") / AreaOf(detailed, "b"), 3.8, 4.2);
        Assert.InRange(AreaOf(figure, "a") / AreaOf(figure, "b"), 0.95, 1.05);
    }

    [Fact]
    public void WithoutPaint_RoughAndOpacityHoldToo()
    {
        const string Tube = """ "colour": "#C04040", "shape": "tube", "path": [[0, 0, 100, 8], [0, 0, 160, 8]] """;

        Model model = Figures
            .Build($$"""{ "name": "a", {{Tube}} }""", $$"""{ "name": "b", "opacity": 0.5, "rough": 1, {{Tube}} }""")
            .Model;

        Assert.Equal(2, model.Materials.Count);
        Assert.Equal(
            (0.5f, 1f, AlphaMode.Blend),
            (model.Materials[1].BaseColorFactor.W, model.Materials[1].RoughnessFactor, model.Materials[1].AlphaMode)
        );
    }

    [Fact]
    public void TheSameLayersTwice_AreTheSameBytes()
    {
        byte[] Paint() =>
            Melt(
                """{ "kind": "ramp", "colour": "red", "rows": { "110": 0, "170": 1 } }, { "kind": "spot", "colour": "#00FF00", "at": [10, 0, 140], "size": [9, 9, 9] }"""
            )
                .Figure.Glb();

        Assert.Equal(Paint(), Paint());
    }

    /// <summary>A round grey post of 30 dots each way.</summary>
    private static PaintedFigure Strands(string keys, string part = "a") =>
        PaintedFigure.Of(
            $$"""
            { "name": "{{part}}", "shape": "loft", "colour": "#808080", "columns": 48, "rows": { "100": [-30, 30, -30, 30], "180": [-30, 30, -30, 30] },
              "paint": [{ "kind": "strands", {{keys}} }] }
            """
        );

    private static int At(PaintedFigure figure, double degrees, double row, string part = "a")
    {
        (double sin, double cos) = Math.SinCos(degrees * Math.PI / 180);
        return figure.At(part, 30 * sin, -30 * cos, row).R;
    }

    private static PaintedFigure Loft(string layers, string more = "") =>
        PaintedFigure.Of($$"""{ "name": "a", "shape": "loft", "colour": "#000000", {{Rows}}{{more}}, "paint": [{{layers}}] }""");

    /// <summary>A block of 40 by 40 dots from row 100 to 180, melted out of two halves.</summary>
    private static PaintedFigure Melt(string layers) =>
        PaintedFigure.Of(
            $$"""
            { "name": "a", "shape": "melt", "size": 3, "triangles": 300, "colour": "#000000", "paint": [{{layers}}], "pieces": [
              { "shape": "tube", "path": [[-10, 0, 100, 14], [-10, 0, 180, 14]] },
              { "shape": "tube", "path": [[10, 0, 100, 14], [10, 0, 180, 14]] } ] }
            """
        );

    private static void IsGrey((int R, int G, int B) colour, int wanted, int play = 5) =>
        Assert.True(
            Math.Abs(colour.R - wanted) <= play && Math.Abs(colour.G - wanted) <= play && Math.Abs(colour.B - wanted) <= play,
            $"{colour}, wanted {wanted}"
        );

    /// <summary>The part of the sheet a part's triangles take.</summary>
    private static double AreaOf(PaintedFigure figure, string part)
    {
        MeshPrimitive mesh = figure.Figure.Mesh(part);
        System.Numerics.Vector2[] places = mesh.TexCoords[0].ToArray();
        uint[] corners = mesh.Indices.ToArray();
        double area = 0;
        for (int i = 0; i < corners.Length; i += 3)
        {
            System.Numerics.Vector2 a = places[corners[i + 1]] - places[corners[i]];
            System.Numerics.Vector2 b = places[corners[i + 2]] - places[corners[i]];
            area += Math.Abs((a.X * b.Y) - (a.Y * b.X)) / 2;
        }

        return area;
    }
}
