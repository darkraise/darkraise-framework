using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class SubdivisionTests
{
    private const float Near = 1e-6f;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ACube_GoesToTheKnownPointsOfItsLimit(int levels)
    {
        PolygonMesh soft = Soften(Polygons.Cube(), levels);

        // The corner by the mask (9v + 4 sum(e) + sum(f)) / 24; the middle of an edge and of a face by hand from the first
        // level (0.75, 5/9, 1). Endless levels end on one surface, whichever level the points are taken from.
        Assert.Equal(6 * (int)Math.Pow(4, levels), soft.Sizes.Length);
        Holds(soft, new Vector3(0.5f));
        Holds(soft, new Vector3((12 + (76f / 9) + 1.5f) / 36, (12 + (76f / 9) + 1.5f) / 36, 0));
        Holds(soft, new Vector3((16 + 12 + (20f / 9)) / 36, 0, 0));
    }

    [Fact]
    public void ASquare_GivesItsPointsFacesAndCornersInTheirOrder()
    {
        PolygonMesh soft = Soften(Polygons.Of([new(0, 0, 0), new(2, 0, 0), new(2, 2, 0), new(0, 2, 0)], [0, 1, 2, 3]));

        Assert.Equal(
            [
                new(0, 0, 0),
                new(2, 0, 0),
                new(2, 2, 0),
                new(0, 2, 0),
                new(0, 1, 0),
                new(1, 0, 0),
                new(2, 1, 0),
                new(1, 2, 0),
                new(1, 1, 0),
            ],
            soft.Points.ToArray()
        );
        Assert.Equal([4, 4, 4, 4], soft.Sizes.ToArray());
        Assert.Equal([0, 5, 8, 4, 5, 1, 6, 8, 8, 6, 2, 7, 4, 8, 7, 3], soft.Corners.ToArray());
    }

    [Fact]
    public void ATriangle_GivesSquaresThatStartAtItsCorners()
    {
        PolygonMesh soft = Soften(Polygons.Of([new(0, 0, 0), new(3, 0, 0), new(0, 3, 0)], [0, 1, 2]));

        Assert.Equal([0, 4, 6, 3, 1, 5, 6, 4, 2, 3, 6, 5], soft.Corners.ToArray());
        Assert.Equal(new Vector3(1.5f, 0, 0), soft.Points.Span[4]);
        AssertNear(new Vector3(1, 1, 0), soft.Points.Span[6]);
    }

    [Fact]
    public void AFlatGrid_StaysFlatWithItsCornersAndStraightSides()
    {
        PolygonMesh soft = Soften(Polygons.Grid(3, 3), 2);

        Vector3[] points = soft.Points.ToArray();
        Assert.All(points, p => Assert.Equal(0, p.Z));
        Assert.Equal((0, 3, 0, 3), (points.Min(p => p.X), points.Max(p => p.X), points.Min(p => p.Y), points.Max(p => p.Y)));
        foreach (Vector3 corner in new Vector3[] { new(0, 0, 0), new(3, 0, 0), new(0, 3, 0), new(3, 3, 0) })
            Holds(soft, corner);
    }

    [Fact]
    public void ARim_BendsAsACurveOfItsOwnPoints()
    {
        // Two squares that meet in a ridge one metre high.
        PolygonMesh soft = Soften(
            Polygons.Of(
                [new(0, 0, 0), new(1, 0, 1), new(2, 0, 0), new(0, 1, 0), new(1, 1, 1), new(2, 1, 0)],
                [0, 1, 4, 3],
                [1, 2, 5, 4]
            )
        );

        AssertNear(new Vector3(0, 0, 0), soft.Points.Span[0]);
        // (a + 4b + c) / 6, the cubic spline's point.
        AssertNear(new Vector3(1, 0, 4f / 6), soft.Points.Span[1]);
        AssertNear(new Vector3(1, 1, 4f / 6), soft.Points.Span[4]);
    }

    [Fact]
    public void AFanOfTriangles_IsMovedByItsRimAroundTheMiddle()
    {
        // Six triangles around a raised middle: by the first level's rules (F + 2R + 3P) / 6, then (36v + 4 sum(e) + sum(f)) / 66.
        var points = new List<Vector3> { new(0, 0, 1) };
        for (int i = 0; i < 6; i++)
            points.Add(new Vector3(MathF.Cos(i * MathF.PI / 3), MathF.Sin(i * MathF.PI / 3), 0));
        int[][] faces = [.. Enumerable.Range(0, 6).Select(i => new[] { 0, i + 1, ((i + 1) % 6) + 1 })];
        PolygonMesh soft = Soften(Polygons.Of([.. points], faces));

        double f = 1.0 / 3;
        double e = (1 + 0 + f + f) / 4;
        double v = (f + (2 * 0.5) + 3) / 6;
        AssertNear(new Vector3(0, 0, (float)(((36 * v) + (24 * e) + (6 * f)) / 66)), soft.Points.Span[0]);
    }

    [Fact]
    public void AnEdgeOfThreeFaces_StaysWithItsPoints()
    {
        PolygonMesh soft = Soften(
            Polygons.Of(
                [
                    new(0, 0, 0),
                    new(0, 0, 1),
                    new(1, 0, 0),
                    new(1, 0, 1),
                    new(-1, 1, 0),
                    new(-1, 1, 1),
                    new(-1, -1, 0),
                    new(-1, -1, 1),
                ],
                [0, 2, 3, 1],
                [0, 4, 5, 1],
                [0, 6, 7, 1]
            )
        );

        Assert.Equal(12, soft.Sizes.Length);
        Assert.All(soft.Points.ToArray(), p => Assert.True(float.IsFinite(p.X + p.Y + p.Z)));
        Assert.Equal(Vector3.Zero, soft.Points.Span[0]);
        Holds(soft, new Vector3(0, 0, 0.5f));
    }

    [Fact]
    public void AnEdgeBetweenFacesTurnedAgainstEachOther_StaysWithItsPoints()
    {
        PolygonMesh even = Polygons.Grid(3, 2, (_, y) => y == 1 ? 1 : 0);
        int[][] faces = [.. even.Corners.ToArray().Chunk(4)];
        // The second row runs the other way round.
        PolygonMesh turned = Polygons.Of(
            even.Points.ToArray(),
            [.. faces[..3], .. faces[3..].Select(f => f.Reverse().ToArray())]
        );

        // Points 5 and 6 lie inside, on the edge between the rows.
        Assert.True(Soften(even).Points.Span[5].Z < 0.9f);
        Assert.Equal(new Vector3(1, 1, 1), Soften(turned).Points.Span[5]);
        Assert.Equal(new Vector3(0, 1, 1), Soften(turned).Points.Span[4]);
        Holds(Soften(turned), new Vector3(1.5f, 1, 1));
    }

    [Fact]
    public void Uvs_AreSmoothInsideAndStraightAtTheirBorders()
    {
        // A grid of 2 by 2 whose middle, and the middle of one side, are drawn off in the picture.
        PolygonMesh grid = Polygons.Grid(2, 2);
        Vector2[] uvs = [.. grid.Corners.ToArray().Select(c => new Vector2(c % 3, c / 3) / 2)];
        for (int i = 0; i < uvs.Length; i++)
        {
            if (grid.Corners.Span[i] == 4)
                uvs[i] = new Vector2(0.5f, 0.74f);
            if (grid.Corners.Span[i] == 1)
                uvs[i] = new Vector2(0.5f, 0.1f);
        }

        PolygonMesh soft = Soften(Polygons.With(grid, uvs));

        Assert.Equal(new Vector2(0.5f, 0.1f), At(soft, 1));
        // The mask (16v + 4 sum(e) + sum(f)) / 36 on the grid itself, whose faces are all squares.
        AssertNear(new Vector2(0.5f, ((16 * 0.74f) + (4 * (0.1f + 0.5f + 0.5f + 1)) + 2) / 36), At(soft, 4));
    }

    [Fact]
    public void AUvSeam_KeepsBothItsSides()
    {
        PolygonMesh grid = Polygons.Grid(2, 1);
        // The right square lies elsewhere in the picture.
        Vector2[] uvs = [new(0, 0), new(0.4f, 0), new(0.4f, 1), new(0, 1), new(0.6f, 0), new(1, 0), new(1, 1), new(0.6f, 1)];

        PolygonMesh soft = Soften(Polygons.With(grid, uvs));

        Vector2[] made = soft.Uvs[0].Values.ToArray();
        Assert.All(made[..16], uv => Assert.InRange(uv.X, 0, 0.4f));
        Assert.All(made[16..], uv => Assert.InRange(uv.X, 0.6f, 1));
        Assert.Contains(new Vector2(0.4f, 0.5f), made[..16]);
        Assert.Contains(new Vector2(0.6f, 0.5f), made[16..]);
    }

    [Fact]
    public void AFoldedUvLayer_StaysAtItsFold()
    {
        // The right square is mirrored onto the left one, so the shared side lies at 1 for both.
        PolygonMesh grid = Polygons.Grid(2, 1);
        Vector2[] uvs = [new(0, 0), new(1, 0), new(1, 1), new(0, 1), new(1, 0), new(0, 0), new(0, 1), new(1, 1)];

        PolygonMesh soft = Soften(Polygons.With(grid, uvs));

        // Bent across the fold, the middle of the shared side would be drawn below 1.
        Assert.Equal(new Vector2(1, 0), At(soft, 1));
        Assert.Contains(new Vector2(1, 0.5f), soft.Uvs[0].Values.ToArray()[..16]);
        Assert.Contains(new Vector2(1, 0.5f), soft.Uvs[0].Values.ToArray()[16..]);
    }

    [Fact]
    public void UvFacesWithoutArea_StayWhereTheyAre()
    {
        PolygonMesh grid = Polygons.Grid(2, 2);
        Vector2[] uvs = new Vector2[grid.Corners.Length];
        Array.Fill(uvs, new Vector2(0.25f, 0.75f));

        PolygonMesh soft = Soften(Polygons.With(grid, uvs));

        Assert.All(soft.Uvs[0].Values.ToArray(), uv => Assert.Equal(new Vector2(0.25f, 0.75f), uv));
    }

    [Fact]
    public void OnlyTheNamedLayer_IsHeldWithinThePicture()
    {
        PolygonMesh grid = Polygons.Grid(1, 1);
        PolygonMesh wide = Polygons.With(grid, new(-1, -1), new(2, -1), new(2, 2), new(-1, 2));

        Assert.Contains(new Vector2(-1, -1), Soften(wide).Uvs[0].Values.ToArray());
        Vector2[] held = Subdivision.Soften(wide, new SoftenStep(1, ["UVMap"])).Uvs[0].Values.ToArray();
        Assert.All(held, uv => Assert.True(uv is { X: >= 0 and <= 1, Y: >= 0 and <= 1 }));
        Assert.Contains(new Vector2(0.5f, 0.5f), held);
    }

    [Fact]
    public void Colours_RunStraightBetweenTheCorners()
    {
        PolygonMesh square = Polygons.Read(Polygons.Leaf).Mesh;

        Vector4[] made = Soften(square).Colours[0].Values.ToArray();

        AssertNear(1, made[0].X);
        AssertNear(0.95f, made[1].X);
        AssertNear(0.125f, made[1].W);
        AssertNear(0.85f, made[2].X);
        AssertNear(1.75f / 4, made[2].W);
        AssertNear(0.85f, made[3].X);
        AssertNear(0.25f, made[3].W);
    }

    [Fact]
    public void MaterialsMarksAndNodes_GoWithTheirFaces()
    {
        PolygonMesh grid = Polygons.Grid(3, 1);
        var mesh = new PolygonMesh
        {
            Name = "strip",
            Points = grid.Points,
            Sizes = grid.Sizes,
            Corners = grid.Corners,
            Materials = [new("a", Vector3.One), new("b", Vector3.Zero)],
            FaceMaterials = new[] { 1, 0, 1 },
            Marks = [new("rim", new[] { false, false, true })],
            Nodes = [new("socket", Vector3.One, Quaternion.Identity, 1)],
            Normals = Enumerable.Repeat(Vector3.UnitZ, 12).ToArray(),
        };

        PolygonMesh soft = Soften(mesh, 2);

        Assert.Equal(48, soft.FaceMaterials.Length);
        Assert.Equal(
            [.. Enumerable.Repeat(1, 16), .. Enumerable.Repeat(0, 16), .. Enumerable.Repeat(1, 16)],
            soft.FaceMaterials.ToArray()
        );
        Assert.Equal([.. Enumerable.Repeat(false, 32), .. Enumerable.Repeat(true, 16)], soft.Marks[0].Faces.ToArray());
        Assert.Equal(mesh.Nodes, soft.Nodes);
        Assert.Equal(0, soft.Normals.Length);
    }

    [Fact]
    public void TooManyPoints_AreRefusedBeforeTheyAreMade()
    {
        var limits = new PolygonLimits { MaxPoints = 383 };

        var error = Assert.Throws<ModelLimitExceededException>(() =>
            Subdivision.Soften(Polygons.Cube(), new SoftenStep(2, []), limits)
        );

        Assert.Contains("384 are asked for, allowed are 383", error.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentOutOfRangeException>(() => Soften(Polygons.Cube(), 4));
    }

    [Fact]
    public void AStop_IsHeard()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            Subdivision.Soften(Polygons.Cube(), new SoftenStep(1, []), null, stop.Token)
        );
    }

    private static PolygonMesh Soften(PolygonMesh mesh, int levels = 1) => Subdivision.Soften(mesh, new SoftenStep(levels, []));

    private static Vector2 At(PolygonMesh mesh, int point) =>
        mesh.Uvs[0].Values.Span[mesh.Corners.ToArray().AsSpan().IndexOf(point)];

    private static void Holds(PolygonMesh mesh, Vector3 point) =>
        Assert.True(mesh.Points.ToArray().Any(p => Vector3.Distance(p, point) < Near), $"no point at {point}");

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < Near, $"{actual}, not {expected}");

    private static void AssertNear(Vector2 expected, Vector2 actual) =>
        Assert.True(Vector2.Distance(expected, actual) < Near, $"{actual}, not {expected}");

    private static void AssertNear(float expected, float actual) =>
        Assert.True(Math.Abs(expected - actual) < Near, $"{actual}, not {expected}");
}
