using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Building;

/// <summary>What each modifier promises, on a cone or a box a test can reckon with.</summary>
public sealed class ModifierTests
{
    private const string Cone = """
        "shape": "loft", "round": 2, "lids": false, "columns": 160, "steps": 6,
        "rows": { "100": [-20, 20, -20, 20], "160": [-50, 50, -50, 50] }
        """;
    private const string Tin = """
        "shape": "loft", "round": 2, "columns": 72, "steps": 30, "rows": { "100": [-20, 20, -20, 20], "160": [-20, 20, -20, 20] }
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pleats_FoldBackAtTheHem_AndLieFlatWhereTheyBegin(bool paired)
    {
        BuiltFigure figure = Figures.Build(
            $$"""
            { "name": "a", {{Cone}}, "modifiers": [
              { "kind": "pleats", "count": 20, "depth": 10, "paired": {{(paired ? "true" : "false")}}, "irregular": 0 }] }
            """
        );

        Assert.Equal((0, 20), (TurnsBack(figure, 0), TurnsBack(figure, 1)));
        float[] reach = [.. Row(figure, "a", 1).Select(OutOfTheCone)];
        Assert.Equal(10, reach.Max() - reach.Min(), 0.1);
        // The two sides are alike only when they are paired.
        Assert.Equal(paired, Row(figure, "a", 1).All(p => Row(figure, "a", 1).Any(q => Near(q, p with { X = -p.X }))));
    }

    [Theory]
    [InlineData("")]
    [InlineData(""", "crowd": 2""")]
    public void Across_IsTheAngleHoweverCloseTheColumnsStand(string more)
    {
        BuiltFigure figure = Figures.Build(
            $$"""
            { "name": "a", {{Tin}}{{more}}, "modifiers": [
              { "kind": "bump", "at": [0, 0, 130], "size": [1000, 1000, 1000], "by": 10, "across": { "0.2": 0, "0.25": 1, "0.3": 0 } }] }
            """
        );

        Vector3 farthest = figure.Dots("a").MaxBy(p => new Vector2(p.X, p.Y).Length());
        Assert.Equal(30, farthest.X, 0.7);
        // The nearest column stands up to half a step off, 3.5 degrees.
        Assert.Equal(0, farthest.Y, 1.9);
    }

    [Fact]
    public void Pleats_AreIrregularByTheirSeed()
    {
        BuiltFigure figure = Figures.Build(Part("a", 1), Part("b", 1), Part("c", 2));

        Assert.Equal(figure.Dots("a"), figure.Dots("b"));
        Assert.NotEqual(figure.Dots("a"), figure.Dots("c"));

        static string Part(string name, int seed) =>
            $$"""{ "name": "{{name}}", {{Cone}}, "modifiers": [{ "kind": "pleats", "count": 16, "depth": 10, "seed": {{seed}} }] }""";
    }

    [Fact]
    public void Gathers_AreWavesThatGrowTowardsTheHem()
    {
        BuiltFigure figure = Figures.Build(
            $$"""
            { "name": "a", {{Cone}}, "modifiers": [{ "kind": "gathers", "count": 10, "depth": 8, "lean": 0, "irregular": 0 }] }
            """
        );

        Assert.Equal(10, Waves(1));
        Assert.Equal((0, 8), (Depth(0), Depth(1)));
        Assert.True(Depth(0.5f) is > 2 and < 6);

        double Depth(float along)
        {
            float[] reach = [.. Row(figure, "a", along).Select(OutOfTheCone)];
            return Math.Round(reach.Max() - reach.Min(), 1);
        }

        int Waves(float along)
        {
            float[] reach = [.. Row(figure, "a", along).Select(OutOfTheCone)];
            return Enumerable
                .Range(0, reach.Length)
                .Count(i => reach[i] > reach[(i + reach.Length - 1) % reach.Length] && reach[i] >= reach[(i + 1) % reach.Length]);
        }
    }

    [Fact]
    public void Gathers_LeanSideways()
    {
        BuiltFigure figure = Figures.Build(
            $$"""{ "name": "a", {{Cone}}, "modifiers": [{ "kind": "gathers", "count": 10, "depth": 8, "lean": 0.25 }] }"""
        );

        Assert.Equal((0, 10), (TurnsBack(figure, 0), TurnsBack(figure, 1)));
    }

    [Fact]
    public void Bump_PushesOutThereAndNowhereElse()
    {
        BuiltFigure figure = Figures.Build(
            $$"""{ "name": "plain", {{Tin}} }""",
            $$"""{ "name": "nose", {{Tin}}, "modifiers": [{ "kind": "bump", "at": [0, -20, 130], "size": [4, 50, 6], "by": 5 }] }""",
            $$"""
            { "name": "cheeks", {{Tin}}, "modifiers": [
              { "kind": "bump", "at": [14.142, -14.142, 130], "size": [4, 4, 4], "by": -3, "both": true }] }
            """
        );

        (Vector3 at, float across, float by)[] nose = Moves(figure, "nose");
        Assert.Equal(5, nose.Max(m => m.by), 0.01);
        Assert.All(nose.Where(m => Math.Abs(m.at.X) > 14 || Math.Abs(m.at.Z - 130) > 20), m => Assert.Equal(0, m.by, 0.05));
        (Vector3 at, float across, float by)[] cheeks = Moves(figure, "cheeks");
        Assert.Equal(3, cheeks.Where(m => m.at.X > 0).Max(m => m.by), 0.02);
        Assert.Equal(3, cheeks.Where(m => m.at.X < 0).Max(m => m.by), 0.02);
        Assert.True(figure.Dots("cheeks").Min(p => new Vector2(p.X, p.Y).Length()) < 19);
    }

    [Fact]
    public void Crease_PressesInAlongItsLine_AndIgnoresWhatNullLeavesOut()
    {
        BuiltFigure figure = Figures.Build(
            $$"""{ "name": "plain", {{Tin}} }""",
            $$"""
            { "name": "a", {{Tin}}, "modifiers": [
              { "kind": "crease", "line": [[-30, null, 120], [30, null, 140]], "width": 3, "by": -2 }] }
            """
        );

        foreach ((Vector3 at, _, float by) in Moves(figure, "a"))
        {
            double off = Math.Abs(at.Z - 130 - (at.X / 3)) * Math.Cos(Math.Atan(1 / 3.0));
            Assert.Equal(2 * Math.Exp(-off * off / 9), by, 0.05);
        }
    }

    [Fact]
    public void Folds_FollowEachOther_AndTowardsMovesFrontAndBackAlike()
    {
        const string Waves = """ "kind": "folds", "every": 24, "run": [0, 0, 1], "depth": 4, "wobble": 0 """;
        BuiltFigure figure = Figures.Build(
            $$"""{ "name": "out", {{Tin}}, "modifiers": [{ {{Waves}} }] }""",
            $$"""{ "name": "along", {{Tin}}, "modifiers": [{ {{Waves}}, "towards": [0, 1, 0] }] }"""
        );

        Assert.Equal((44, 44), (Depth("out", 102), Depth("out", 126)));
        Assert.Equal((36, 40), (Depth("out", 114), Depth("along", 114)));
        Assert.Equal(-22, figure.Dots("along").Where(p => Math.Abs(p.Z - 114) < 0.1).Min(p => p.Y), 0.05);

        double Depth(string part, float row)
        {
            float[] y = [.. figure.Dots(part).Where(p => Math.Abs(p.Z - row) < 0.1).Select(p => p.Y)];
            return Math.Round(y.Max() - y.Min(), 1);
        }
    }

    [Fact]
    public void Folds_Wobble_BySeed()
    {
        BuiltFigure figure = Figures.Build(Part("a", 1), Part("b", 1), Part("c", 2));

        Assert.Equal(figure.Dots("a"), figure.Dots("b"));
        Assert.NotEqual(figure.Dots("a"), figure.Dots("c"));

        static string Part(string name, int seed) =>
            $$"""
                { "name": "{{name}}", {{Tin}}, "modifiers": [
                  { "kind": "folds", "every": 20, "run": [1, 0, 1], "depth": 4, "seed": {{seed}} }] }
                """;
    }

    [Fact]
    public void Strength_SaysWhereAChangeStartsAndEnds()
    {
        BuiltFigure figure = Figures.Build(
            $$"""{ "name": "plain", {{Tin}} }""",
            $$"""
            { "name": "a", {{Tin}}, "modifiers": [
              { "kind": "bump", "at": [0, 0, 130], "size": [900, 900, 900], "by": 4,
                "rows": { "120": 0, "140": 1 }, "across": { "0": 1, "0.2": 1, "0.3": 0 } }] }
            """
        );

        foreach ((Vector3 at, float across, float by) in Moves(figure, "a"))
        {
            double expected = at.Z <= 120 || across >= 0.3f ? 0 : (at.Z >= 140 && across <= 0.2f ? 4 : by);
            Assert.Equal(expected, by, 0.05);
        }
    }

    [Fact]
    public void NoModifier_OpensAnEdge()
    {
        const string All = """
            { "kind": "bump", "at": [0, -20, 130], "size": [9, 9, 9], "by": 6 },
            { "kind": "crease", "line": [[-20, -20, 110], [20, -20, 150]], "width": 4, "by": -3 },
            { "kind": "folds", "every": 15, "run": [1, 0, 1], "depth": 5 },
            { "kind": "gathers", "count": 9, "depth": 6 },
            { "kind": "pleats", "count": 8, "depth": 12, "under": 0.6 }
            """;
        BuiltFigure figure = Figures.Build(
            $$"""{ "name": "closed", {{Tin}}, "modifiers": [{{All}}] }""",
            $$"""{ "name": "sheet", {{Cone}}, "modifiers": [{{All}}, { "kind": "thickness", "by": 2 }, { "kind": "mirror", "name": "other" }] }""",
            $$"""{ "name": "tip", "shape": "tube", "columns": 72, "path": [[0, 0, 100, 10], [0, 0, 150, 0]], "modifiers": [{{All}}] }"""
        );

        Assert.Empty(MeshFaults.Find(figure.Model).All);
        Assert.Equal(4, figure.Parts.Count);
    }

    [Theory]
    [InlineData("""{ "kind": "pleats", "count": 30, "depth": 5 }""", "at least 240 columns")]
    [InlineData("""{ "kind": "pleats", "count": 15, "depth": 5 }""", "an even count")]
    [InlineData("""{ "kind": "gathers", "count": 50, "depth": 5 }""", "at least 200 columns")]
    [InlineData("""{ "kind": "folds", "every": 9, "run": [0, 0, 0], "depth": 5 }""", "needs a length")]
    [InlineData("""{ "kind": "crease", "line": [[null, null, null], [1, 1, 1]], "width": 5, "by": 5 }""", "two of the three")]
    [InlineData("""{ "kind": "bump", "at": [0, 0, 0], "size": [0, 1, 1], "by": 5 }""", "out of range")]
    [InlineData("""{ "kind": "bump", "at": [0, 0, 0], "size": [1, 1, 1], "by": 5, "rows": { } }""", "at least one")]
    [InlineData(
        """{ "kind": "thickness", "by": 5 }, { "kind": "bump", "at": [0, 0, 0], "size": [1, 1, 1], "by": 5 }""",
        "before the thickness"
    )]
    public void WhatCannotBe_IsRefusedAtItsPlace(string modifiers, string says)
    {
        var error = Assert.ThrowsAny<FileFormatException>(() =>
            Figures.Build($$"""{ "name": "a", {{Cone}}, "modifiers": [{{modifiers}}] }""")
        );

        Assert.StartsWith("parts[0].modifiers[", error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pleats_OnAShapeWithoutRows_AreRefused()
    {
        var error = Assert.ThrowsAny<FileFormatException>(() =>
            Figures.Build(
                """
                { "name": "a", "shape": "melt", "pieces": [{ "shape": "tube", "path": [[0, 0, 0, 9], [0, 0, 30, 9]] }],
                  "modifiers": [{ "kind": "pleats", "count": 4, "depth": 3 }] }
                """
            )
        );

        Assert.Contains("parts[0].modifiers[0]", error.Message, StringComparison.Ordinal);
        Assert.Contains("no rows", error.Message, StringComparison.Ordinal);
    }

    private static bool Near(Vector3 a, Vector3 b) => Vector3.Distance(a, b) < 0.02f;

    /// <summary>How far the points of a part lie from those of the part "plain" at the same place of the shape, but for the two ends.</summary>
    private static (Vector3 At, float Across, float By)[] Moves(BuiltFigure figure, string part)
    {
        var moved = new Dictionary<Vector2, Vector3>();
        foreach ((Vector3 dot, Vector2 at) in figure.Dots(part).Zip(figure.Mesh(part).TexCoords[0].ToArray()))
            moved[at] = dot;
        return
        [
            .. figure
                .Dots("plain")
                .Zip(figure.Mesh("plain").TexCoords[0].ToArray())
                .Where(p => p.Second is { X: < 1, Y: > 0 and < 1 })
                .Select(p => (p.First, p.Second.X, Vector3.Distance(p.First, moved[p.Second]))),
        ];
    }

    /// <summary>The points of one row of a part, in the order they go round.</summary>
    internal static Vector3[] Row(BuiltFigure figure, string part, float along)
    {
        Vector2[] at = figure.Mesh(part).TexCoords[0].ToArray();
        Vector3[] row =
        [
            .. figure
                .Dots(part)
                .Zip(at)
                .Where(p => Math.Abs(p.Second.Y - along) < 1e-4f)
                .OrderBy(p => p.Second.X)
                .DistinctBy(p => p.Second.X)
                .Select(p => p.First),
        ];
        // A ring's seam is its first point again.
        return Near(row[0], row[^1]) ? row[..^1] : row;
    }

    /// <summary>How far a point lies above the skin of <see cref="Cone"/>, measured straight out of it.</summary>
    private static float OutOfTheCone(Vector3 p) =>
        (new Vector2(p.X, p.Y).Length() - 20 - ((p.Z - 100) / 2)) * MathF.Cos(MathF.Atan(0.5f));

    /// <summary>How often the way round a row turns back on itself.</summary>
    private static int TurnsBack(BuiltFigure figure, float along)
    {
        Vector3[] row = Row(figure, "a", along);
        bool[] back = new bool[row.Length];
        for (int i = 0; i < row.Length; i++)
        {
            (Vector3 p, Vector3 q) = (row[i], row[(i + 1) % row.Length]);
            back[i] = (p.X * -q.Y) + (p.Y * q.X) < -1e-3;
        }

        return Enumerable.Range(0, back.Length).Count(i => back[i] && !back[(i + back.Length - 1) % back.Length]);
    }
}
