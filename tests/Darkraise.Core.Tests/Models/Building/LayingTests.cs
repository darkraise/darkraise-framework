using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;
using Darkraise.Models.Editing;

namespace Darkraise.Tests.Models.Building;

/// <summary>Parts that lie on parts named before them: ribbons, strands, hair, and the guides they may lie on.</summary>
public sealed class LayingTests
{
    private const string Skirt = """
        { "name": "skirt", "shape": "loft", "lids": false, "columns": 128, "steps": 5,
          "rows": { "100": [-30, 30, -25, 25], "180": [-60, 60, -50, 50] },
          "modifiers": [{ "kind": "pleats", "count": 16, "depth": 12 }, { "kind": "thickness", "by": 2 }] }
        """;
    private const string Ball = """
        { "name": "ball", "shape": "loft", "round": 2, "columns": 48, "steps": 24, "rows": {
          "60": [0, 0, 0, 0], "64": [-14.97, 14.97, -14.97, 14.97], "72": [-24, 24, -24, 24], "84": [-33, 33, -33, 33],
          "100": [-40, 40, -40, 40], "116": [-33, 33, -33, 33], "128": [-24, 24, -24, 24], "140": [0, 0, 0, 0] } }
        """;

    [Fact]
    public void ALaidRibbon_IsNowhereUnderTheCloth()
    {
        BuiltFigure figure = Figures.Build(
            Skirt,
            """
            { "name": "ribbon", "shape": "outlines", "columns": 5, "steps": 12, "lines": [[[-20, 0, 105], [-5, 0, 105]], [[-34, 0, 178], [-12, 0, 178]]],
              "modifiers": [{ "kind": "lay", "on": "skirt", "from": "front", "above": 3 }, { "kind": "thickness", "by": 2 }] }
            """
        );

        MeshSurfaceIndex cloth = Index(figure, "skirt");
        MeshSurfaceIndex ribbon = Index(figure, "ribbon");
        int seen = 0;
        for (float r = 106; r < 178; r += 0.7f)
        for (float x = -34; x < -5; x += 0.7f)
        {
            var origin = new Vector3(x, -500, r);
            if (ribbon.Raycast(origin, Vector3.UnitY) is not SurfaceHit on)
                continue;
            seen++;
            float gap = cloth.Raycast(origin, Vector3.UnitY)!.Value.Distance - on.Distance;
            Assert.True(gap is > 2.5f and < 25, $"{x}, {r}: {gap}");
        }

        Assert.True(seen > 1500);
        Assert.Empty(MeshFaults.Find(figure.Model).All);
    }

    [Fact]
    public void LaidOnTheNearestPlace_ABandFollowsABall()
    {
        BuiltFigure figure = Figures.Build(
            Ball,
            """
            { "name": "band", "shape": "outlines", "columns": 9, "steps": 12, "lines": [[[-30, -30, 70], [30, -30, 70]], [[-30, -45, 110], [30, -45, 110]]],
              "modifiers": [{ "kind": "lay", "on": ["ball"], "above": 2 }] }
            """
        );

        MeshSurfaceIndex band = Index(figure, "band");
        MeshSurfaceIndex ball = Index(figure, "ball");
        int seen = 0;
        foreach (Vector3 p in Between(figure, "band"))
        {
            SurfaceHit under = ball.Closest(p)!.Value;
            seen++;
            Assert.True(Vector3.Distance(p, new Vector3(0, 0, 100)) > Vector3.Distance(under.Position, new Vector3(0, 0, 100)));
            Assert.True(under.Distance is > 1.9f and < 5, $"{p}: {under.Distance}");
        }

        Assert.True(seen > 100 && band.TriangleCount > 100);
    }

    [Fact]
    public void Lay_FadesByItsStrength()
    {
        BuiltFigure figure = Figures.Build(
            Ball,
            """
            { "name": "flap", "shape": "outlines", "columns": 3, "steps": 10, "lines": [[[-5, -90, 90], [5, -90, 90]], [[-5, -90, 110], [5, -90, 110]]],
              "modifiers": [{ "kind": "lay", "on": "ball", "from": "front", "above": 1, "along": { "0": 1, "0.5": 0 } }] }
            """
        );

        Assert.All(ModifierTests.Row(figure, "flap", 1), p => Assert.Equal(-90, p.Y, 0.01));
        Assert.All(ModifierTests.Row(figure, "flap", 0), p => Assert.True(p.Y is > -45 and < -38, p.ToString()));
    }

    [Fact]
    public void ATubeOnAPart_LiesOnItAsSeenFromASide()
    {
        BuiltFigure figure = Figures.Build(
            Ball,
            """
            { "name": "strand", "shape": "tube", "on": "ball", "from": "front", "above": [-6, 1, 1, 1], "steps": 4,
              "path": [[0, 0, 70, 3, 2], [10, 0, 85, 4, 2], [15, 0, 100, 4, 2], [12, 0, 118, 0]] }
            """,
            """{ "name": "near", "shape": "tube", "on": "ball", "above": 1, "path": [[60, 0, 90, 3], [60, 0, 100, 3], [60, 0, 110, 3]] }"""
        );

        Vector3[] strand = figure.Dots("strand");
        Vector3 tip = strand.MaxBy(p => p.Z);
        // One dot above the ball, which slants there.
        Assert.True(Vector2.Distance(new Vector2(12, 118), new Vector2(tip.X, tip.Z)) < 1.1f, tip.ToString());
        Assert.True(tip.Y < -28, tip.ToString());
        Vector3 begin = strand.MinBy(p => p.Z);
        Assert.True(Vector3.Distance(begin, new Vector3(0, 0, 100)) < 40, begin.ToString());
        Vector3[] near = figure.Dots("near");
        Assert.Equal(44, near.Max(p => p.X), 0.3);
        Assert.Empty(MeshFaults.Find(figure.Model).All);
    }

    [Fact]
    public void Hair_IsAClosedHullOfLocks_DownToItsHem()
    {
        BuiltFigure figure = Figures.Build(
            """
            { "name": "hull", "shape": "loft", "guide": true, "rows": {
              "20": [-3, 3, -3, 3], "26": [-14, 14, -14, 16], "40": [-22, 22, -20, 24], "70": [-24, 24, -20, 26], "100": [-28, 28, -10, 28] } }
            """,
            """
            { "name": "hair", "shape": "hair", "over": "hull", "parting": [-3, -4], "locks": 12, "bulge": 3, "tips": 4, "uneven": 0,
              "hem": { "0": 45, "40": 50, "60": 95, "180": 98 } }
            """
        );

        Assert.Equal("hair", Assert.Single(figure.Parts).Name);
        Assert.Empty(MeshFaults.Find(figure.Model).All);
        Assert.True(figure.Mesh("hair").Volume() > 50_000);
        Vector3[] hair = figure.Dots("hair");
        Assert.True(hair.Max(p => Math.Abs(p.X)) is > 24 and < 28.01f); // It reaches the hull and never beyond.
        Assert.Equal(98, hair.Max(p => p.Z), 0.5);
        Assert.Equal(20, hair.Min(p => p.Z), 2.0);
        Assert.True(hair.Where(p => Math.Abs(p.X) < 6 && p.Y < -5).Max(p => p.Z) < 47);
        // Twelve locks: twelve grooves round the head where it is widest.
        MeshSurfaceIndex skin = Index(figure, "hair");
        var reach = new List<double>();
        for (int degrees = 0; degrees < 360; degrees++)
        {
            var out_ = new Vector3(MathF.Sin(degrees * MathF.PI / 180), MathF.Cos(degrees * MathF.PI / 180), 0);
            reach.Add(500 - (skin.Raycast(new Vector3(0, 3, 43) + (out_ * 500), -out_)?.Distance ?? 0));
        }

        int grooves = Enumerable
            .Range(0, 360)
            .Count(i =>
                Enumerable.Range(1, 6).All(k => reach[i] < reach[(i + k) % 360] && reach[i] <= reach[(i + 360 - k) % 360])
            );
        Assert.Equal(12, grooves);
    }

    [Fact]
    public void Hair_IsUnevenByItsSeed()
    {
        const string Hull =
            """{ "name": "hull", "shape": "loft", "guide": true, "rows": { "20": [-3, 3, -3, 3], "40": [-22, 22, -20, 24], "100": [-28, 28, -10, 28] } }""";
        BuiltFigure figure = Figures.Build(Hull, Hair("a", 1), Hair("b", 1), Hair("c", 2));

        Assert.Equal(figure.Dots("a"), figure.Dots("b"));
        Assert.NotEqual(figure.Dots("a"), figure.Dots("c"));

        static string Hair(string name, int seed) =>
            $$"""{ "name": "{{name}}", "shape": "hair", "over": "hull", "parting": [0, 0], "hem": 95, "seed": {{seed}} }""";
    }

    [Fact]
    public void AGuide_IsBuiltOnlyWhenAskedForByName()
    {
        FigureFile file = Figures.Read(
            Figures.File(
                Ball.Replace("\"name\"", "\"guide\": true, \"name\"", StringComparison.Ordinal),
                """{ "name": "near", "shape": "tube", "on": "ball", "path": [[60, 0, 90, 3], [60, 0, 100, 3]] }"""
            )
        );

        Assert.Equal(["ball", "near"], file.PartNames);
        Assert.Equal(["near"], FigureBuilder.Build(file).Parts.Select(part => part.Name));
        Assert.Equal(["ball"], FigureBuilder.Build(file, "ball").Parts.Select(part => part.Name));
        Assert.Equal(FigureBuilder.Build(file).Dots("near"), FigureBuilder.Build(file, "near").Dots("near"));
    }

    [Theory]
    [InlineData(
        """{ "name": "a", "shape": "tube", "on": "later", "path": [[0, 0, 90, 3], [0, 0, 100, 3]] }""",
        "parts[1].on",
        "comes later"
    )]
    [InlineData(
        """{ "name": "a", "shape": "tube", "on": ["ball", "bal"], "path": [[0, 0, 90, 3], [0, 0, 100, 3]] }""",
        "parts[1].on[1]",
        "'ball'"
    )]
    [InlineData(
        """{ "name": "a", "shape": "tube", "on": "ball", "from": "front", "path": [[0, 0, 90, 3], [99, 0, 100, 3]] }""",
        "parts[1].path[1]",
        "front"
    )]
    [InlineData(
        """{ "name": "a", "shape": "tube", "from": "front", "path": [[0, 0, 90, 3], [0, 0, 100, 3]] }""",
        "parts[1].from",
        "'on'"
    )]
    [InlineData(
        """{ "name": "a", "shape": "tube", "on": "ball", "above": [1], "path": [[0, 0, 90, 3], [0, 0, 100, 3]] }""",
        "parts[1].above",
        "2"
    )]
    [InlineData("""{ "name": "a", "shape": "hair", "over": "stick", "parting": [0, 0], "hem": 90 }""", "parts[1].over", "loft")]
    [InlineData(
        """{ "name": "a", "shape": "tube", "path": [[0, 0, 90, 3], [0, 0, 100, 3]], "modifiers": [{ "kind": "lay", "on": "ball" }] }""",
        "parts[1].modifiers[0]",
        "open sheet"
    )]
    [InlineData(
        """{ "name": "a", "shape": "grid", "points": [[[90, 0, 0], [99, 0, 0]], [[90, 0, 9], [99, 0, 9]]], "modifiers": [{ "kind": "lay", "on": "ball", "from": "front" }] }""",
        "parts[1].modifiers[0]",
        "front"
    )]
    [InlineData(
        """{ "name": "a", "shape": "melt", "pieces": [{ "shape": "tube", "on": "ball", "path": [[0, 0, 90, 3], [0, 0, 100, 3]] }] }""",
        "parts[1].pieces[0].on",
        "piece"
    )]
    public void WhatCannotLie_IsRefusedAtItsPlace(string part, string place, string says)
    {
        const string Stick = """{ "name": "later", "shape": "tube", "path": [[0, 0, 90, 3], [0, 0, 100, 3]] }""";
        string ball = part.Contains("stick", StringComparison.Ordinal)
            ? Stick.Replace("later", "stick", StringComparison.Ordinal)
            : Ball;

        var error = Assert.ThrowsAny<FileFormatException>(() => Figures.Build(ball, part, Stick));

        Assert.StartsWith(place + ": ", error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    private static MeshSurfaceIndex Index(BuiltFigure figure, string part) =>
        MeshSurfaceIndex.Build(figure.Dots(part), figure.Mesh(part).Indices);

    /// <summary>The middles of a part's triangles and of their sides.</summary>
    private static IEnumerable<Vector3> Between(BuiltFigure figure, string part)
    {
        Vector3[] dots = figure.Dots(part);
        uint[] indices = figure.Mesh(part).Indices.ToArray();
        for (int t = 0; t < indices.Length; t += 3)
        {
            (Vector3 a, Vector3 b, Vector3 c) = (dots[indices[t]], dots[indices[t + 1]], dots[indices[t + 2]]);
            yield return (a + b + c) / 3;
            yield return (a + b) / 2;
            yield return (b + c) / 2;
        }
    }
}
