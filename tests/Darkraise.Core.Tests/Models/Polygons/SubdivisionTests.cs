using System.Numerics;
using System.Runtime.InteropServices;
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

        Vector3[] expected =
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
        ];
        Assert.Equal(expected.Length, soft.Points.Length);
        for (int i = 0; i < expected.Length; i++)
            AssertNear(expected[i], soft.Points.Span[i]);
        Assert.Equal([4, 4, 4, 4], soft.Sizes.ToArray());
        Assert.Equal([0, 5, 8, 4, 5, 1, 6, 8, 8, 6, 2, 7, 4, 8, 7, 3], soft.Corners.ToArray());
    }

    [Fact]
    public void ATriangle_GivesSquaresThatStartAtItsCorners()
    {
        PolygonMesh soft = Soften(Polygons.Of([new(0, 0, 0), new(3, 0, 0), new(0, 3, 0)], [0, 1, 2]));

        Assert.Equal([0, 4, 6, 3, 1, 5, 6, 4, 2, 3, 6, 5], soft.Corners.ToArray());
        AssertNear(new Vector3(1.5f, 0, 0), soft.Points.Span[4]);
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
    public void AnUnevenSheet_HasThePointsThatOpenSubdivGivesToTheLastBit()
    {
        // Two triangles among squares, a rim point of three faces, and one face whose UVs lie the other way round, softened
        // once by the Subdivision Surface modifier of Blender 5.3 (limit surface, corners kept), which is OpenSubdiv.
        const string Known =
            "AAAAAAAAAAAAAAAA8aeGP+AYQT1Cpy0+9EQFQO2Mmz3f3R0+/qlBQEC7AD2QwqU+yL1mPeK1hz97FA4+cp+GP4o3gz9k6rI9+FMD"
            + "QDV7hj+9mhg+9ERFQMBYgj/f3R0+IT5DPWQEA0BrA10+/fB5PwDC/j98FA4+qA0MQIHYDEAwlnw9+lNDQFEHBUDPzGw+9v3UPXgB"
            + "QUClcD098hmGP3zZQkBrA10+9f0EQAIAQEB8FA4+AABAQGMEQ0AAAAAAlKYUPXJ4CT98FI498acGP+AYwTxsA909JDKFP2sbCj+2"
            + "YPM9CHYYP1pQgT8Uz7o9KqPJPykhjD2RwiU+dkwEQNSdDz8AISM+JDLFPx3dhT+WHe49mPwjQIMTeD1sA10+l/xDQAucBD9rA10+"
            + "dkwkQCoAhT//ICM+wEwOP4EwyD+taA4+PpqJPxGYvz/cH7w99v1UPZ7Axz8IOk0+cEb/PuoUBkD+YkE+CT8DQMG3xz922ug9MxrG"
            + "P2rLA0Cmkcw9ltFEQGlSxT9Dpy0+sysjQNHfBEAylvw9rKqKPe0CIkDg3R0+zKuFP6x2I0Am4DU+V1URPx5eQkDf3R0+sAAEQCpc"
            + "IkDf3Z09sADHP2PdQUAJOk0+he4JPxsUCD8WjcE9oNjGP9b+DT+IKQ4+FmckQLjMCz8KGT4+mJ86PwpdsD8BgMs9FPPDPm7c3j9L"
            + "fjk+/l7FP9Mkxj8BIcg93IwjQMYXxj/gvA4+z5YNP9GII0C73DY+Gh3GP3XvIkB7FA4+";
        Vector3[] points =
        [
            .. Enumerable
                .Range(0, 16)
                .Select(i => (X: i % 4, Y: i / 4))
                .Select(p => new Vector3(
                    (float)(p.X + (0.13 * (((p.X * 7) + (p.Y * 3)) % 5) / 5)),
                    (float)(p.Y + (0.11 * (((p.X * 3) + (p.Y * 5)) % 7) / 7)),
                    (float)(0.37 * (((p.X * 5) + (p.Y * 11)) % 8) / 8)
                )),
        ];
        int[][] faces =
        [
            [0, 1, 5, 4],
            [1, 2, 6, 5],
            [2, 3, 7, 6],
            [4, 5, 9],
            [4, 9, 8],
            [5, 6, 10, 9],
            [6, 7, 11, 10],
            [8, 9, 13, 12],
            [9, 10, 14, 13],
        ];
        Vector2[] uvs =
        [
            .. faces.SelectMany((face, i) => face.Select(p => new Vector2((i == 1 ? 3 - (p % 4) : p % 4) / 3f, p / 4 / 3f))),
        ];

        Vector3[] soft = Soften(Polygons.With(Polygons.Of(points, faces), uvs)).Points.ToArray();

        Assert.Equal(Convert.FromBase64String(Known), MemoryMarshal.AsBytes<Vector3>(soft).ToArray());
    }

    [Fact]
    public void ThePointWhereTwoTentsMeet_StaysWhereItIs()
    {
        var points = new List<Vector3> { Vector3.Zero };
        foreach (int height in new[] { 1, -2 })
            points.AddRange([new(1, 0, height), new(0, 1, height), new(-1, 0, height), new(0, -1, height)]);
        int[][] up = [.. Enumerable.Range(0, 4).Select(i => new[] { 0, i + 1, ((i + 1) % 4) + 1 })];
        int[][] down = [.. Enumerable.Range(0, 4).Select(i => new[] { 0, ((i + 1) % 4) + 5, i + 5 })];

        Assert.Equal(Vector3.Zero, Soften(Polygons.Of([.. points], [.. up, .. down])).Points.Span[0]);
        Assert.Equal(Vector3.Zero, Soften(Polygons.Of([.. points], [.. up, .. down]), 2).Points.Span[0]);
        Assert.True(Soften(Polygons.Of([.. points[..5]], up)).Points.Span[0].Z > 0.5f);
    }

    [Fact]
    public void ThePointWhereATentAndAFanMeet_StaysWhereItIs()
    {
        Vector3[] points =
        [
            new(0, 0, 0),
            new(1, 0, 1),
            new(0, 1, 1),
            new(-1, 0, 1),
            new(0, -1, 1),
            new(1, 0, -1),
            new(0, 1, -2),
            new(-1, 0, -1),
        ];
        int[][] tent = [.. Enumerable.Range(0, 4).Select(i => new[] { 0, i + 1, ((i + 1) % 4) + 1 })];

        Assert.Equal(Vector3.Zero, Soften(Polygons.Of(points, [.. tent, [0, 6, 5], [0, 7, 6]])).Points.Span[0]);
        AssertNear(new Vector3(0, 0, -1f / 3), Soften(Polygons.Of(points, [0, 6, 5], [0, 7, 6])).Points.Span[0]);
    }

    [Theory]
    [InlineData(3, false, 1, 2f / 3)]
    [InlineData(4, false, 1, 2f / 3)]
    [InlineData(4, true, 1, 2f / 3)]
    [InlineData(3, false, 2, 2f / 3)]
    [InlineData(2, false, 1, 1)]
    [InlineData(2, false, 2, 1)]
    public void ALineThatSheetsShare_BendsFromThreeOn(int sheets, bool turned, int levels, float height)
    {
        // A line that rises and falls, and sheets of two squares from it to all sides that run along it the same way.
        Vector3[] line = [new(0, 0, 0), new(0, 1, 1), new(0, 2, 0)];
        Vector3[] sides = [new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1)];
        Vector3[] points = [.. line, .. sides[..sheets].SelectMany(side => line.Select(p => p + side))];
        int[][] faces =
        [
            .. Enumerable
                .Range(0, sheets * 2)
                .Select(i => (Row: i % 2, Far: (i / 2 * 3) + 3 + (i % 2)))
                .Select(f => (int[])[f.Row, f.Row + 1, f.Far + 1, f.Far])
                .Select((face, i) => turned && i / 2 == 1 ? [.. face.Reverse()] : face),
        ];

        PolygonMesh soft = Soften(Polygons.Of(points, faces), levels);

        AssertNear(line[0], soft.Points.Span[0]);
        AssertNear(new Vector3(0, 1, height), soft.Points.Span[1]);
        AssertNear(line[2], soft.Points.Span[2]);
    }

    [Fact]
    public void TwoLevels_LieOnTheSurfaceOfOne_BesideFacesTurnedAgainstEachOther()
    {
        PolygonMesh even = Polygons.Grid(3, 2, (x, y) => ((x * 5) + (y * 3)) % 4);
        int[][] faces = [.. even.Corners.ToArray().Chunk(4)];
        PolygonMesh turned = Polygons.Of(
            even.Points.ToArray(),
            [.. faces[..3], .. faces[3..].Select(f => f.Reverse().ToArray())]
        );

        PolygonMesh twice = Soften(turned, 2);
        foreach (Vector3 point in Soften(turned).Points.Span)
            Holds(twice, point);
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
    public async Task ALidOfManyCorners_TakesNoLongTime()
    {
        const int Around = 2000;
        using var late = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Vector3[] rim =
        [
            .. Enumerable
                .Range(0, Around)
                .Select(i => i * MathF.Tau / Around)
                .Select(t => new Vector3(MathF.Cos(t), MathF.Sin(t), 0)),
        ];
        PolygonMesh can = Polygons.Of(
            [.. rim, .. rim.Select(point => point + Vector3.UnitZ)],
            [
                [.. Enumerable.Range(0, Around).Reverse()],
                [.. Enumerable.Range(Around, Around)],
                .. Enumerable
                    .Range(0, Around)
                    .Select(i => (i, Next: (i + 1) % Around))
                    .Select(p => new[] { p.i, p.Next, p.Next + Around, p.i + Around }),
            ]
        );

        PolygonMesh soft = await Task.Run(() => Subdivision.Soften(can, new SoftenStep(1, []), null, late.Token), late.Token);

        Assert.Equal(Around * 6, soft.Sizes.Length);
    }

    [Theory]
    [InlineData(128)]
    [InlineData(129)]
    public void AFanAtTheLargestSize_AndOnePast_LieOnTheSameSurface(int around)
    {
        Vector3[] rim =
        [
            .. Enumerable
                .Range(0, around)
                .Select(i => i * MathF.Tau / around)
                .Select(t => new Vector3(MathF.Cos(t), MathF.Sin(t), 0.1f * MathF.Sin(3 * t))),
        ];
        PolygonMesh cone = Polygons.Of(
            [new(0, 0, 1), .. rim],
            [.. Enumerable.Range(0, around).Select(i => new[] { 0, 1 + i, 1 + ((i + 1) % around) })]
        );

        PolygonMesh one = Soften(cone);
        PolygonMesh two = Soften(cone, 2);

        for (int i = 0; i < one.Points.Length; i++)
            Assert.True(Vector3.Distance(one.Points.Span[i], two.Points.Span[i]) < 5e-6f, $"point {i} of {around}");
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
