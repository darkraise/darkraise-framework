using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Building;

public sealed class ShapeTests
{
    private const string Thick = """ "modifiers": [{ "kind": "thickness", "by": 2 }] """;

    [Fact]
    public void Loft_GoesThroughItsRows_AndTakesWhatARowLeavesOutFromTheOthers()
    {
        BuiltFigure figure = Figures.Build(
            """
            { "name": "a", "shape": "loft", "at": [100, 110, 120], "rows": {
              "100": [-10, 10, -5, 5], "110": [null, null, -9, null], "120": [-20, 30, -5, 5] } }
            """
        );

        Vector3[] middle = [.. figure.Dots("a").Where(p => Math.Abs(p.Z - 110) < 0.01)];
        Assert.Equal(-9, middle.Min(p => p.Y), 0.01);
        Assert.Equal(5, middle.Max(p => p.Y), 0.01);
        Assert.Equal(-15, middle.Min(p => p.X), 0.01);
        Assert.Equal(20, middle.Max(p => p.X), 0.01);
    }

    [Fact]
    public void Loft_WidestPointAndRoundnessAreTheRowsOwn()
    {
        BuiltFigure figure = Figures.Build(
            """
            { "name": "a", "shape": "loft", "columns": 72, "at": [100, 120], "rows": {
              "100": [-10, 10, -10, 10, 4, 2, 8], "120": [-10, 10, -10, 10, 4, 2, 8] } }
            """
        );

        Vector3[] top = [.. figure.Dots("a").Where(p => p.Z < 101)];
        Assert.Equal(4, top.MaxBy(p => p.X).Y, 0.01);
        // In front an oval, behind nearly a box.
        Assert.Equal(-10 + (14 * (1 - MathF.Sqrt(0.75f))), top.Where(p => p.Y < 4).MinBy(p => Math.Abs(p.X - 5)).Y, 0.3);
        Assert.True(top.Where(p => p.X > 8).Max(p => p.Y) > 9);
    }

    [Fact]
    public void Loft_AlongY_ReadsColumnsAndRows()
    {
        BuiltFigure figure = Figures.Build(
            """
            { "name": "foot", "shape": "loft", "axis": "y", "rows": {
              "-50": [10, 30, 180, 200], "0": [12, 28, 150, 200] } }
            """
        );

        Vector3[] dots = figure.Dots("foot");
        Assert.Equal((10, -50, 150), (dots.Min(p => p.X), dots.Min(p => p.Y), MathF.Round(dots.Min(p => p.Z), 3)));
        Assert.Equal(180, dots.Where(p => p.Y < -49.9f).Min(p => p.Z), 0.01);
        Assert.True(figure.Mesh("foot").Volume() > 0);
        Assert.Empty(MeshFaults.Find(figure.Model).All);
    }

    [Fact]
    public void Loft_EdgesByAngle_CutTheShapeOrBendIt()
    {
        const string Cone = """
            "shape": "loft", "lids": false, "steps": 3, "rows": { "100": [-10, 10, -10, 10], "200": [-30, 30, -30, 30] },
            "top": { "0": 150, "90": 100, "180": 100 }
            """;
        BuiltFigure figure = Figures.Build(
            $$"""{ "name": "cut", {{Cone}}, {{Thick}} }""",
            $$"""{ "name": "bent", {{Cone}}, "edges": "bend", {{Thick}} }"""
        );

        Vector3 cut = figure.Dots("cut").Where(p => p.Z < 151 && Math.Abs(p.X) < 0.01).MinBy(p => p.Y);
        Vector3 bent = figure.Dots("bent").Where(p => p.Z < 151 && Math.Abs(p.X) < 0.01).MinBy(p => p.Y);
        Assert.Equal((-20, 150), (MathF.Round(cut.Y, 2), MathF.Round(cut.Z, 2)));
        Assert.Equal((-10, 150), (MathF.Round(bent.Y, 2), MathF.Round(bent.Z, 2)));
        Assert.Empty(MeshFaults.Find(figure.Model).All);
    }

    [Fact]
    public void Loft_AnArcWithThickness_IsAClosedPieceOfTheRound()
    {
        BuiltFigure figure = Figures.Build(
            $$"""
            { "name": "a", "shape": "loft", "arc": [20, 160], "rows": {
              "100": [-10, 10, -10, 10], "150": [-10, 10, -10, 10] }, {{Thick}} }
            """
        );

        Assert.True(figure.Dots("a").Min(p => p.X) > 2);
        Assert.Equal(10, figure.Dots("a").Max(p => p.X), 0.05);
        Assert.True(figure.Mesh("a").Volume() > 0);
        Assert.Empty(MeshFaults.Find(figure.Model).All);
    }

    [Fact]
    public void Loft_AnArcAlongY_FacesOutwards()
    {
        BuiltFigure figure = Figures.Build(
            """
            { "name": "a", "shape": "loft", "axis": "y", "arc": [-90, 90], "rows": { "-20": [-10, 10, 100, 120], "20": [-10, 10, 100, 120] },
              "modifiers": [{ "kind": "thickness", "by": 5 }] }
            """
        );

        // The typed skin stays outside, the wall grows inwards.
        Vector3[] dots = figure.Dots("a");
        Assert.Equal((-10.0f, 10.0f), (MathF.Round(dots.Min(p => p.X), 2), MathF.Round(dots.Max(p => p.X), 2)));
        Assert.Equal(100, dots.Min(p => p.Z), 0.05);
        Assert.True(figure.Mesh("a").Volume() > 0);
    }

    [Fact]
    public void Loft_ALeaningArcWithABentEdge_FacesOutwards()
    {
        BuiltFigure figure = Figures.Build(
            """
            { "name": "a", "shape": "loft", "arc": [150, 210], "edges": "bend", "top": 40,
              "rows": { "0": [-20, 20, 0, 20], "100": [-20, 20, 80, 100] }, "modifiers": [{ "kind": "thickness", "by": 5 }] }
            """
        );

        // The typed skin stays the hindmost, the wall grows to the front.
        Assert.Equal(100, figure.Dots("a").Max(p => p.Y), 0.05);
    }

    [Fact]
    public void Loft_Crowd_PutsTheColumnsInFront()
    {
        const string Rows =
            """ "shape": "loft", "columns": 40, "rows": { "100": [-10, 10, -10, 10], "150": [-10, 10, -10, 10] } """;
        BuiltFigure figure = Figures.Build(
            $$"""{ "name": "even", {{Rows}} }""",
            $$"""{ "name": "front", "crowd": 1.5, {{Rows}} }"""
        );

        Assert.True(Front("front") > Front("even") + 10);

        int Front(string part) => figure.Dots(part).Count(p => p is { Y: < -8, Z: < 101 });
    }

    [Fact]
    public void LidsMeetTheSideInASharpEdge()
    {
        BuiltFigure figure = Figures.Build(
            """{ "name": "a", "shape": "loft", "rows": { "100": [-10, 10, -10, 10], "150": [-10, 10, -10, 10] } }"""
        );

        Vector3[] normals = figure.Mesh("a").Normals.ToArray();
        Assert.All(normals, n => Assert.True(Math.Abs(n.Y) is < 0.01f or > 0.99f));
    }

    [Fact]
    public void Tube_HasItsWidthAcrossAndItsThicknessAlongUp()
    {
        BuiltFigure figure = Figures.Build(
            """{ "name": "a", "shape": "tube", "columns": 16, "path": [[0, 0, 100, 10, 4], [0, 0, 150, 10, 4], [0, 0, 200, 0, 0]] }""",
            """{ "name": "turned", "shape": "tube", "columns": 16, "up": [1, 0, 0], "path": [[0, 0, 100, 10, 4], [0, 0, 150, 10, 4]] }"""
        );

        Vector3[] dots = figure.Dots("a");
        Assert.Equal((10, 4), (MathF.Round(dots.Max(p => p.X), 2), MathF.Round(dots.Max(p => p.Y), 2)));
        Assert.Equal((100, 200), (MathF.Round(dots.Min(p => p.Z), 2), MathF.Round(dots.Max(p => p.Z), 2)));
        Assert.Equal(4, figure.Dots("turned").Max(p => p.X), 0.01);
        Assert.Empty(MeshFaults.Find(figure.Model).All);
    }

    [Fact]
    public void Tube_AlongItsUp_IsStillATube()
    {
        BuiltFigure figure = Figures.Build(
            """{ "name": "a", "shape": "tube", "path": [[0, 0, 100, 5], [0, 40, 100, 5], [0, 80, 100, 5]] }"""
        );

        Assert.Empty(MeshFaults.Find(figure.Model).All);
        Assert.Equal(80 * 71, figure.Mesh("a").Volume(), 400.0);
    }

    [Fact]
    public void Tube_Ridge_MakesTheThicknessARoof()
    {
        BuiltFigure figure = Figures.Build(
            """{ "name": "round", "shape": "tube", "columns": 16, "path": [[0, 0, 100, 10, 4], [0, 0, 150, 10, 4]] }""",
            """{ "name": "roof", "shape": "tube", "columns": 16, "ridge": 1, "path": [[0, 0, 100, 10, 4], [0, 0, 150, 10, 4]] }"""
        );

        Assert.Equal(4, figure.Dots("roof").Max(p => p.Y), 0.01);
        Assert.True(figure.Mesh("roof").Volume() < figure.Mesh("round").Volume() * 0.85);
    }

    [Fact]
    public void Outlines_ClosedLines_GiveASkinThroughEveryPoint()
    {
        BuiltFigure figure = Figures.Build(
            """
            { "name": "a", "shape": "outlines", "ring": true, "lines": [
              [[0, -10, 100], [10, 0, 100], [0, 10, 100], [-10, 0, 100]],
              [[0, -20, 150], [20, 0, 150], [0, 20, 150], [-20, 0, 150]] ] }
            """
        );

        Vector3[] dots = figure.Dots("a");
        Assert.Contains(dots, p => Vector3.Distance(p, new Vector3(20, 0, 150)) < 0.01f);
        Assert.Contains(dots, p => Vector3.Distance(p, new Vector3(0, -10, 100)) < 0.01f);
        Assert.Empty(MeshFaults.Find(figure.Model).All);
        Assert.True(figure.Mesh("a").Volume() > 0);
        Assert.False(figure.Parts[0].IsRaw);
    }

    [Fact]
    public void Outlines_OpenLinesWithThickness_AreAClosedSheet()
    {
        BuiltFigure figure = Figures.Build(
            $$"""
            { "name": "a", "shape": "outlines", "columns": 5, "steps": 4, "lines": [
              [[0, 0, 100], [20, 0, 100]], [[0, 0, 150], [20, 0, 150]] ], {{Thick}} }
            """
        );

        Assert.Empty(MeshFaults.Find(figure.Model).All);
        Assert.Equal(20 * 50 * 2, figure.Mesh("a").Volume(), 1);
        // Seen from the front, lines from above to below and points towards the own left: the thickness goes behind.
        Assert.Equal((0, 2), (MathF.Round(figure.Dots("a").Min(p => p.Y), 2), MathF.Round(figure.Dots("a").Max(p => p.Y), 2)));
    }

    [Fact]
    public void RawInput_IsReportedAndCounted()
    {
        BuiltFigure figure = Figures.Build(
            $$"""{ "name": "grid", "shape": "grid", "points": [[[0, 0, 0], [9, 0, 0]], [[0, 0, 9], [9, 0, 9]]], {{Thick}} }""",
            $$"""
            { "name": "pasted", "shape": "outlines", "columns": 4, "steps": 1, "lines": [
              [[0, 0, 0], [3, 0, 0], [6, 0, 0], [9, 0, 0]], [[0, 0, 9], [3, 0, 9], [6, 0, 9], [9, 0, 9]] ], {{Thick}} }
            """,
            """{ "name": "tube", "shape": "tube", "path": [[0, 0, 100, 5], [0, 0, 150, 5]] }"""
        );

        Assert.Equal([true, true, false], figure.Parts.Select(part => part.IsRaw));
        Assert.Equal([13, 27, 8], figure.Parts.Select(part => part.Numbers));
        // The three parts, the version, and the two numbers of the views.
        Assert.Equal(13 + 27 + 8 + 3, figure.Numbers);
        double raw = figure.Parts[0].Triangles + figure.Parts[1].Triangles;
        Assert.Equal(raw / (raw + figure.Parts[2].Triangles), figure.RawShare, 0.0001);
    }

    [Fact]
    public void ALoftsRowsCountAsNumbers()
    {
        BuiltFigure figure = Figures.Build(
            """{ "name": "a", "shape": "loft", "rows": { "100": [-10, 10, -10, 10], "150": [-10, 10, null, 10] } }"""
        );

        Assert.Equal(9, figure.Parts[0].Numbers);
    }
}
