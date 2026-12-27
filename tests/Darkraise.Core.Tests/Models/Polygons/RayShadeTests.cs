using System.Numerics;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class RayShadeTests
{
    private static readonly ShadeStep Usual = new(32, 5, 0);

    [Fact]
    public void ALoneSheet_IsFullyOpen()
    {
        PolygonMesh sheet = White(Polygons.Grid(3, 3));

        Assert.All(RayShade.Shade(sheet, Usual).Colours[0].Values.ToArray(), c => Assert.Equal(new Vector4(1, 1, 1, 0.25f), c));
    }

    [Fact]
    public void TheFootOfAWall_SeesHalfTheSky()
    {
        PolygonMesh shaded = RayShade.Shade(WallBesideAPoint(), new ShadeStep(256, 50, 0));

        Assert.InRange(ColourAt(shaded, 0).X, 0.48f, 0.52f);
        Assert.Equal(0.25f, ColourAt(shaded, 0).W);
    }

    [Fact]
    public void WhatIsFartherThanTheDistance_CastsNoShade()
    {
        // A roof half a metre over a floor and wider than it.
        PolygonMesh room = White(
            Polygons.Of(
                [
                    new(0, 0, 0),
                    new(1, 0, 0),
                    new(1, 1, 0),
                    new(0, 1, 0),
                    new(-1, -1, 0.5f),
                    new(-1, 2, 0.5f),
                    new(2, 2, 0.5f),
                    new(2, -1, 0.5f),
                ],
                [0, 1, 2, 3],
                [4, 5, 6, 7]
            )
        );

        Assert.Equal(1, ColourAt(RayShade.Shade(room, new ShadeStep(256, 0.49f, 0)), 0).X);
        // Only ways steeper than 0.5 / 0.51 get there: 2 in 100 of a half sphere.
        Assert.Equal(251f / 256, ColourAt(RayShade.Shade(room, new ShadeStep(256, 0.51f, 0)), 0).X);
    }

    [Fact]
    public void TheShade_MultipliesTheFirstLayerAndStopsAtTheLeast()
    {
        PolygonMesh wall = WallBesideAPoint();
        Vector4[] grey = [.. Enumerable.Repeat(new Vector4(0.8f, 0.4f, 0.2f, 2), wall.Corners.Length)];
        PolygonMesh two = wall.With(colours: [new("Col", grey), new("Other", grey)]);

        PolygonMesh shaded = RayShade.Shade(two, new ShadeStep(256, 50, 0.3f));

        Vector4 colour = ColourAt(shaded, 0);
        Assert.InRange(colour.X, 0.8f * 0.48f, 0.8f * 0.52f);
        Assert.Equal((0.3f, 0.3f, 2f), (colour.Y, colour.Z, colour.W));
        Assert.Equal(grey, shaded.Colours[1].Values.ToArray());
    }

    [Fact]
    public void ASquareThatFolds_IsCutAlongItsRidge()
    {
        // Seen from above a dart: cut from its first corner to its third, one half would lie outside and turned over.
        var cut = new List<int>();

        PolygonMesh.Cut([new(0, 0, 0), new(2, 0, 0), new(0.5f, 0.5f, 0), new(0, 2, 0)], cut);
        Assert.Equal([0, 1, 2, 0, 2, 3], cut);
        cut.Clear();
        PolygonMesh.Cut([new(2, 0, 0), new(0.5f, 0.5f, 0), new(0, 2, 0), new(0, 0, 0)], cut);
        Assert.Equal([0, 1, 3, 1, 2, 3], cut);
    }

    [Theory]
    [InlineData(0, 0, 1, -1, 0)]
    [InlineData(0, 0, -1, -1, 0)]
    [InlineData(1e-7f, 0, 1, -1, 0)]
    [InlineData(-1e-7f, 0, 1, 1, 0)]
    [InlineData(-1e-7f, 0, -1, -1, 0)]
    [InlineData(1, 0, 0, 0, 1)]
    [InlineData(0, 1, 0, -1, 0)]
    public void TheFirstRay_LeansTheSameWayForTheSameNormal(float x, float y, float z, float leansX, float leansY)
    {
        // The one ray of a single-ray shade leaves 30 degrees over the point's plane, to the side of straight up.
        var normal = new Vector3(x, y, z);
        var lean = new Vector3(leansX, leansY, 0);

        Assert.Equal(0, ShadeWithScreen(normal, (normal * 0.5f) + (lean * 0.866f)));
        Assert.Equal(1, ShadeWithScreen(normal, (normal * 0.5f) - (lean * 0.866f)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WhereThePointsFacesCancelOut_EachCornerLooksAsItsFaceDoes(int seed)
    {
        // The same triangle from both sides, alone and with a roof over it; turned so that rounding leaves a rest.
        Vector3[] points =
        [
            .. Polygons.Turned(seed, new(0, 0, 0), new(0.1f, 0, 0), new(0, 0.1f, 0), new(-9, -9, 1), new(9, -9, 1), new(0, 9, 1)),
        ];
        var step = new ShadeStep(1, 5, 0);

        PolygonMesh alone = RayShade.Shade(White(Polygons.Of(points[..3], [0, 1, 2], [2, 1, 0])), step);
        PolygonMesh roofed = RayShade.Shade(White(Polygons.Of(points, [0, 1, 2], [2, 1, 0], [3, 4, 5])), step);

        Assert.Equal([1, 1, 1, 1, 1, 1], alone.Colours[0].Values.ToArray().Select(colour => colour.X));
        Assert.Equal([0, 0, 0, 1, 1, 1], roofed.Colours[0].Values.ToArray()[..6].Select(colour => colour.X));
    }

    [Fact]
    public void ARoundedStep_LeavesACardWithTwoSidesDark_AsModellingProgramsDo()
    {
        PolygonMesh card = White(Polygons.Of([new(0, 0, 0), new(0.1f, 0, 0), new(0, 0.1f, 0)], [0, 1, 2], [2, 1, 0]));

        PolygonMesh shaded = RayShade.Shade(card, new ShadeStep(1, 5, 0, Rounded: true));

        Assert.All(shaded.Colours[0].Values.ToArray(), colour => Assert.Equal(0, colour.X));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(300)]
    [InlineData(100_000)]
    public void ALoneCube_IsFullyOpen_HoweverFarOut(float away)
    {
        PolygonMesh cube = Polygons.Cube();
        PolygonMesh there = Polygons.Of(
            [.. cube.Points.ToArray().Select(point => point + new Vector3(away))],
            [.. cube.Corners.ToArray().Chunk(4)]
        );

        Assert.All(RayShade.Shade(White(there), Usual).Colours[0].Values.ToArray(), colour => Assert.Equal(1, colour.X));
    }

    [Fact]
    public void OneAndEightThreads_GiveTheSameBytes()
    {
        PolygonMesh soft = Subdivision.Soften(White(Polygons.Cube()), new SoftenStep(3, []));
        PolygonMesh wavy = White(Polygons.Grid(40, 40, (x, y) => MathF.Sin(x) * MathF.Cos(y)));

        foreach (PolygonMesh mesh in new[] { soft, wavy })
        {
            byte[] one = Shaded(mesh, 1);
            Assert.Equal(one, Shaded(mesh, 8));
        }

        static byte[] Shaded(PolygonMesh mesh, int threads) =>
            Polygons.Write(
                new PolygonMeshFile(
                    RayShade.Shade(mesh, Usual, null, new ParallelOptions { MaxDegreeOfParallelism = threads }),
                    []
                )
            );
    }

    [Fact]
    public void WrongValuesAndAStop_AreHeard()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        PolygonMesh sheet = White(Polygons.Grid(1, 1));

        Assert.Throws<OperationCanceledException>(() => RayShade.Shade(sheet, Usual, null, stop.Token));
        Assert.Throws<ArgumentException>(() => RayShade.Shade(Polygons.Grid(1, 1), Usual));
        Assert.Throws<ArgumentOutOfRangeException>(() => RayShade.Shade(sheet, new ShadeStep(1025, 1, 0)));
    }

    /// <summary>A small triangle on the ground whose first point stands at the foot of a great wall.</summary>
    private static PolygonMesh WallBesideAPoint() =>
        White(
            Polygons.Of(
                [
                    new(0.001f, 0, 0),
                    new(0.2f, 0, 0),
                    new(0.1f, 0.1f, 0),
                    new(0, -100, -1),
                    new(0, 100, -1),
                    new(0, 100, 100),
                    new(0, -100, 100),
                ],
                [0, 1, 2],
                [3, 4, 5, 6]
            )
        );

    /// <summary>The shade a small triangle's first point has of a screen that stands one metre off the way given.</summary>
    private static float ShadeWithScreen(Vector3 normal, Vector3 way)
    {
        Vector3 side = Vector3.Normalize(Vector3.Cross(normal, new Vector3(0.3f, 0.5f, 0.7f)));
        Vector3 other = Vector3.Cross(normal, side);
        Vector3 across = Vector3.Normalize(Vector3.Cross(way, new Vector3(0.7f, 0.3f, 0.5f)));
        Vector3 along = Vector3.Normalize(Vector3.Cross(way, across));
        PolygonMesh mesh = White(
            Polygons.Of(
                [
                    Vector3.Zero,
                    side * 0.01f,
                    other * 0.01f,
                    way + (across * 0.1f),
                    way + (along * 0.1f),
                    way - (across * 0.1f),
                    way - (along * 0.1f),
                ],
                [0, 1, 2],
                [3, 4, 5, 6]
            )
        );
        return ColourAt(RayShade.Shade(mesh, new ShadeStep(1, 5, 0)), 0).X;
    }

    private static PolygonMesh White(PolygonMesh mesh) =>
        mesh.With(
            colours:
            [
                new PolygonLayer<Vector4>("Col", Enumerable.Repeat(new Vector4(1, 1, 1, 0.25f), mesh.Corners.Length).ToArray()),
            ]
        );

    private static Vector4 ColourAt(PolygonMesh mesh, int point) =>
        mesh.Colours[0].Values.Span[mesh.Corners.ToArray().AsSpan().IndexOf(point)];
}
