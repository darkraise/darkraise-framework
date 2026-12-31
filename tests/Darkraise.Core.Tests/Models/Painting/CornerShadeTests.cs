using System.Numerics;
using Darkraise.Models.Building;
using Darkraise.Models.Editing;
using Darkraise.Models.Painting;
using Darkraise.Tests.Models.Building;

namespace Darkraise.Tests.Models.Painting;

/// <summary>Where parts come close to each other they are darker, and nowhere else.</summary>
public sealed class CornerShadeTests
{
    private const string Wide = """ "shade": { "wide": ["#000000", 1] } """;

    private const string Floor =
        """ "name": "floor", "shape": "loft", "colour": "#FFFFFF", "columns": 48, "rows": { "160": [-60, 60, -60, 60], "170": [-60, 60, -60, 60] } """;

    private const string Post =
        """ "name": "post", "shape": "tube", "colour": "#FFFFFF", "columns": 24, "path": [[0, 0, 80, 8], [0, 0, 162, 8]] """;

    /// <summary>A box of 60 dots each way round a grey ball of a tube whose skin is 10 dots and more from its walls.</summary>
    private const string Hidden = """
        { "name": "box", "shape": "loft", "rows": { "100": [-20, 20, -20, 20], "150": [-20, 20, -20, 20] } },
        { "name": "core", "shape": "tube", "colour": "#C86432", "columns": 12, "path": [[0, 0, 115, 6], [0, 0, 135, 6]] MORE }
        """;

    [Fact]
    public void TwoPartsThatTouch_AreDarkerThereAndNowhereElse()
    {
        PaintedFigure figure = PaintedFigure.With(Wide, $"{{ {Floor} }}", $"{{ {Post} }}");

        // From the floor the post takes up 107 of 360 degrees: 0.73 is open. From the post the floor is nearly half of all.
        Assert.InRange(figure.At("floor", 10, 0, 160).R, 165, 195);
        Assert.InRange(figure.At("post", 8, 0, 158).R, 80, 130);
        Assert.InRange(figure.At("floor", 20, 0, 160).R, 180, 250);
        // The post is 26 dots and more away from here, so no ray meets it; a skin does not darken itself where it bends out.
        foreach ((string part, double x, double row) in new[] { ("floor", 45.0, 160.0), ("floor", 60, 165), ("post", 8, 125) })
            Assert.Equal((255, 255, 255), figure.At(part, x, 0, row));
    }

    [Theory]
    [InlineData(""" "wide": ["#808080", 1] """, 100, 50, 25)]
    [InlineData(""" "wide": ["#000000", 0.5] """, 100, 50, 25)]
    [InlineData(""" "wide": ["#808080", 1], "tight": ["#000000", 1] """, 100, 50, 25)]
    [InlineData(""" "wide": ["#808080", 1], "tight": ["#808080", 1, 26] """, 50, 25, 13)]
    [InlineData(""" "wide": ["#808080", 1, 7] """, 200, 100, 50)]
    [InlineData("", 200, 100, 50)]
    public void APlaceAllShutIn_IsMultipliedWithTheColour(string shade, int red, int green, int blue)
    {
        PaintedFigure figure = PaintedFigure.With($$""" "shade": { {{shade}} } """, Hidden.Replace("MORE", ""));

        IsNear((red, green, blue), figure.At("core", 6, 0, 125));
    }

    [Theory]
    [InlineData(Wide, """, "shade": { "wide": ["#808080", 1] }""", 100)]
    [InlineData(Wide, """, "shade": { "wide": ["#808080", 0] }""", 200)]
    [InlineData(Wide, """, "shade": { "tight": ["#808080", 1] }""", 0)]
    [InlineData("", """, "shade": { "wide": ["#808080", 1] }""", 100)]
    [InlineData(
        "",
        """, "shade": { "wide": ["#808080", 1] }, "paint": [{ "kind": "ramp", "colour": "red", "rows": { "0": 1 } }]""",
        128
    )]
    public void APartsOwnShade_CountsInsteadOfTheFiles(string file, string part, int red)
    {
        PaintedFigure figure = PaintedFigure.With(file, Hidden.Replace("MORE", part));

        Assert.InRange(figure.At("core", 6, 0, 125).R, red - 2, red + 2);
    }

    [Fact]
    public void Shade_IsNoCopyAndItsNumbersCountAsPaint()
    {
        PaintedFigure figure = PaintedFigure.With(
            """ "shade": { "wide": ["#808080", 1], "tight": ["#808080", 0.5, 5] } """,
            $$"""{ {{Floor}}, "shade": { "tight": ["#808080", 1] } }"""
        );

        // The sheet's side, three of the file's shade and one of the part's.
        Assert.Equal((0, 5), (figure.Figure.Sheet!.CopiedShare, figure.Figure.PaintNumbers));
    }

    [Fact]
    public void TheSameFile_IsTheSameOnOneThreadAndOnMany()
    {
        string text = PaintedFigure.TextWith(
            Wide,
            $"{{ {Floor} }}",
            $$"""{ {{Post}}, "paint": [{ "kind": "strands", "dark": "#404040", "light": "red" }] }"""
        );
        FigureFile file = Figures.Read(text);

        byte[] many = FigurePainter.Paint(file, FigureBuilder.Build(file)).Glb();
        byte[] one = FigurePainter
            .Paint(file, FigureBuilder.Build(file), null, new ParallelOptions { MaxDegreeOfParallelism = 1 })
            .Glb();

        Assert.Equal(many, one);
    }

    [Fact]
    public void EveryStep_IsToldAndStopsWhenAsked()
    {
        FigureFile file = Figures.Read(PaintedFigure.TextWith(Wide, $"{{ {Floor} }}", $"{{ {Post} }}"));
        BuiltFigure figure = FigureBuilder.Build(file);
        var told = new List<string>();
        FigurePainter.Paint(file, figure, told.Add);
        Assert.Equal(["layout", "shade", "paint", "sheet"], told);

        foreach (string last in told.SkipLast(1))
        {
            using var stop = new CancellationTokenSource();
            var before = new List<string>();
            Assert.ThrowsAny<OperationCanceledException>(() =>
                FigurePainter.Paint(
                    file,
                    figure,
                    step =>
                    {
                        before.Add(step);
                        if (step == last)
                            stop.Cancel();
                    },
                    stop.Token
                )
            );
            Assert.Equal(last, before[^1]);
        }
    }

    [Fact]
    public void WhatARayMeets_IsWhatTheNearestHitSays()
    {
        var random = new Random(5);
        Vector3 Somewhere() => new(random.NextSingle(), random.NextSingle(), random.NextSingle());
        Vector3[] corners =
        [
            .. Enumerable
                .Range(0, 400)
                .SelectMany(_ =>
                {
                    Vector3 at = Somewhere();
                    return new[] { at, at + (Somewhere() * 0.2f), at + (Somewhere() * 0.2f) };
                }),
        ];
        var index = MeshSurfaceIndex.Build(corners, Enumerable.Range(0, corners.Length).Select(i => (uint)i).ToArray());
        int[] seen = new int[3];
        for (int i = 0; i < 6000; i++)
        {
            Vector3 way = i % 10 == 0 ? Vector3.UnitY : Vector3.Normalize(Somewhere() - new Vector3(0.5f));
            Vector3 from = Somewhere();
            int wanted = index.Raycast(from, way, 0.3f) is not SurfaceHit hit ? 0 : (hit.Distance <= 0.1f ? 2 : 1);

            Assert.Equal(wanted, index.Meets(from, way, 0.1f, 0.3f));
            seen[wanted]++;
        }

        Assert.All(seen, count => Assert.True(count > 300, string.Join(", ", seen)));
    }

    private static void IsNear((int R, int G, int B) wanted, (int R, int G, int B) is_)
    {
        Assert.InRange(is_.R, wanted.R - 2, wanted.R + 2);
        Assert.InRange(is_.G, wanted.G - 2, wanted.G + 2);
        Assert.InRange(is_.B, wanted.B - 2, wanted.B + 2);
    }
}
