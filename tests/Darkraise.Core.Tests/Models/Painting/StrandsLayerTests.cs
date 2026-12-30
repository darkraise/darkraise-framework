using Darkraise.Tests.Models.Building;

namespace Darkraise.Tests.Models.Painting;

/// <summary>Strands on a round grey post: where they run, where they begin and end, and whose they are.</summary>
public sealed class StrandsLayerTests
{
    private const string Band = """ "light": "#FFFFFF", "count": 10, "rows": { "120": 0, "124": 1, "150": 1, "154": 0 } """;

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

    [Theory]
    [InlineData(""" "rows": { "124": 0, "125": 1, "137": 1, "138": 0 } """)]
    [InlineData(""" "along": { "0.3": 0, "0.3125": 1, "0.4625": 1, "0.475": 0 } """)]
    public void RaggedStrands_BeginAndEndEachAtAPlaceOfItsOwn(string band)
    {
        string keys = $""" "light": "#FFFFFF", "count": 40, {band} """;
        // A strand grows lighter and darker along the shape: only those that are light all the way tell of the band's edges.
        PaintedFigure all = Strands(""" "light": "#FFFFFF", "count": 40 """);
        int[] angles = [.. Enumerable.Range(0, 360).Where(at => Enumerable.Range(116, 31).All(row => At(all, at, row) > 160))];
        (int First, int Last)[] even = Stretches(Strands(keys), angles);
        (int First, int Last)[] torn = Stretches(Strands(keys + """, "ragged": 0.8"""), angles);

        Assert.True(angles.Length > 8, $"{angles.Length} light places");
        Assert.All(even, one => Assert.True(one.First is >= 123 and <= 126 && one.Last is >= 136 and <= 139, $"{one}"));
        // Up to four tenths of the band's 14 dots either way.
        Assert.All(torn, one => Assert.True(one.First is >= 117 and <= 132 && one.Last is >= 130 and <= 145, $"{one}"));
        Assert.True(torn.Max(one => one.First) - torn.Min(one => one.First) >= 4, "all begin at one row");
        Assert.True(torn.Max(one => one.Last) - torn.Min(one => one.Last) >= 4, "all end at one row");
        Assert.True(torn.Select(one => one.Last - one.First).Distinct().Count() > 3, "all are as long as each other");
    }

    [Fact]
    public void StrandsThatAreNotRagged_AreThoseWithoutTheKey() =>
        Assert.Equal(Strands(Band).Figure.Glb(), Strands(Band + """, "ragged": 0""").Figure.Glb());

    [Fact]
    public void ThePartAMirrorMade_HasStrandsOfItsOwn()
    {
        PaintedFigure figure = PaintedFigure.Of(
            """
            { "name": "a.L", "shape": "loft", "colour": "#808080", "columns": 48,
              "rows": { "100": [40, 100, -30, 30], "180": [40, 100, -30, 30] },
              "paint": [{ "kind": "strands", "light": "#FFFFFF", "dark": "#000000" }],
              "modifiers": [{ "kind": "mirror" }] }
            """
        );
        int[] Seen(string part, int side) =>
            [
                .. Enumerable
                    .Range(0, 36)
                    .Select(i => Math.SinCos(i * Math.PI / 18))
                    .Select(at => figure.At(part, side * (70 + (30 * at.Sin)), -30 * at.Cos, 140).R),
            ];

        (int[] left, int[] right) = (Seen("a.L", 1), Seen("a.R", -1));

        Assert.True(right.Min() < 100 && right.Max() > 156, $"{right.Min()} to {right.Max()}");
        Assert.True(left.Zip(right, (a, b) => Math.Abs(a - b)).Average() > 15, "both sides have the same strands");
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

    /// <summary>The first and the last row a band shows of the strands at some angles.</summary>
    private static (int First, int Last)[] Stretches(PaintedFigure figure, int[] angles) =>
        [
            .. angles.Select(degrees =>
            {
                int[] lit = [.. Enumerable.Range(101, 79).Where(row => At(figure, degrees, row) > 134)];
                return (lit[0], lit[^1]);
            }),
        ];
}
