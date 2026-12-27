using System.Numerics;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class NormalSmoothingTests
{
    private static readonly EvenNormalsStep Twice = new(2, ["a"]);

    [Fact]
    public void HowAFaceIsCut_DoesNotCount()
    {
        PolygonMesh cube = Polygons.Cube();
        int[][] faces = [.. cube.Corners.ToArray().Chunk(4)];
        int[][] cut = [.. faces[1..], [faces[0][0], faces[0][1], faces[0][2]], [faces[0][0], faces[0][2], faces[0][3]]];

        Vector3[] whole = NormalSmoothing.ByPoint(cube);
        Vector3[] split = NormalSmoothing.ByPoint(Polygons.Of(cube.Points.ToArray(), cut));

        for (int i = 0; i < whole.Length; i++)
        {
            AssertNear(Vector3.Normalize(cube.Points.Span[i]), whole[i]);
            AssertNear(whole[i], split[i]);
        }
    }

    [Fact]
    public void AMeshWithNormals_GivesTheMeanOfTheirs()
    {
        PolygonMesh mesh = NormalSmoothing.Even(Polygons.Grid(1, 1), new EvenNormalsStep(1, ["a"]));

        Assert.All(NormalSmoothing.ByPoint(mesh), n => Assert.Equal(Vector3.UnitZ, n));
    }

    [Fact]
    public void APointWithoutAFace_HasNoDirection()
    {
        PolygonMesh mesh = Polygons.Of([new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(5, 5, 5)], [0, 1, 2]);

        Assert.Equal(Vector3.Zero, NormalSmoothing.ByPoint(mesh)[3]);
    }

    [Fact]
    public void ACrease_IsEvenedOutAlongTheEdges()
    {
        // Three squares: flat, a slope of 45 degrees, flat. One pass by hand at the first point: its own normal, its
        // neighbour's along the rim and the one across.
        Vector3[] points = [new(0, 0, 0), new(1, 0, 0), new(2, 0, 1), new(0, 1, 0), new(1, 1, 0), new(2, 1, 1)];
        PolygonMesh mesh = Polygons.Of(points, [0, 1, 4, 3], [1, 2, 5, 4]);
        Vector3 up = Vector3.UnitZ;
        Vector3 slope = Vector3.Normalize(new Vector3(-1, 0, 1));
        Vector3 between = Vector3.Normalize(up + slope);

        Vector3[] own = NormalSmoothing.ByPoint(mesh);
        PolygonMesh even = NormalSmoothing.Even(mesh, new EvenNormalsStep(1, ["a"]));

        AssertNear(between, own[1]);
        // Point 0 leads to 1 and to 3; point 1 to 0, 2 and 4.
        AssertNear(Vector3.Normalize(up + between + up), At(even, 0));
        AssertNear(Vector3.Normalize(between + up + slope + between), At(even, 1));
        Assert.Equal(mesh.Points.ToArray(), even.Points.ToArray());
    }

    [Fact]
    public void ASheetFoldedOntoItself_KeepsBothItsSides()
    {
        // The same places twice, the second time turned over; each side bends on its own.
        PolygonMesh side = Polygons.Grid(3, 3, (x, y) => 0.1f * x * x);
        int count = side.Points.Length;
        int[][] faces =
        [
            .. side.Corners.ToArray().Chunk(4),
            .. side.Corners.ToArray().Chunk(4).Select(face => face.Reverse().Select(p => p + count).ToArray()),
        ];
        PolygonMesh doubled = Polygons.Of([.. side.Points.ToArray(), .. side.Points.ToArray()], faces);

        PolygonMesh even = NormalSmoothing.Even(doubled, Twice);
        PolygonMesh alone = NormalSmoothing.Even(side, Twice);

        for (int i = 0; i < count; i++)
        {
            AssertNear(At(alone, i), At(even, i));
            AssertNear(-At(alone, i), At(even, i + count));
        }
    }

    [Fact]
    public void ASheetCutAtASeam_BendsAsIfWhole()
    {
        PolygonMesh whole = Polygons.Grid(2, 1, (x, _) => x == 1 ? 0.5f : 0);
        Vector3[] p = whole.Points.ToArray();
        // Points 1 and 4 a second time, for the right square alone.
        PolygonMesh cut = Polygons.Of([.. p, p[1], p[4]], [0, 1, 4, 3], [6, 2, 5, 7]);

        PolygonMesh even = NormalSmoothing.Even(cut, Twice);

        AssertNear(At(even, 1), At(even, 6));
        AssertNear(At(even, 4), At(even, 7));
        Assert.True(Vector3.Dot(At(even, 1), Vector3.UnitZ) > 0.999f, At(even, 1).ToString());
    }

    [Fact]
    public void OtherMaterials_KeepTheirNormals()
    {
        PolygonMesh bent = Polygons.Grid(2, 1, (x, _) => x == 1 ? 0.5f : 0);
        var mesh = new PolygonMesh
        {
            Name = "two",
            Points = bent.Points,
            Sizes = bent.Sizes,
            Corners = bent.Corners,
            Materials = [new("a", Vector3.One), new("b", Vector3.One)],
            FaceMaterials = new[] { 0, 1 },
        };
        Vector3[] own = NormalSmoothing.ByPoint(mesh);

        PolygonMesh even = NormalSmoothing.Even(mesh, Twice);

        // Points 2 and 5 belong to the second material alone; 1 and 4 to both, so they take part.
        AssertNear(own[2], At(even, 2));
        AssertNear(own[5], At(even, 5));
        Assert.True(Vector3.Distance(own[0], At(even, 0)) > 0.05f);
    }

    [Fact]
    public void RoundedNormals_TiltByWholeStepsOfTheMeanEdgeAngle()
    {
        PolygonMesh hills = Polygons.Grid(6, 6, (x, y) => 0.3f * MathF.Sin(x * 1.7f) * MathF.Cos(y * 1.3f));
        Vector3[] own = NormalSmoothing.AsStored(hills, false, default);

        PolygonMesh fine = NormalSmoothing.Even(hills, Twice);
        PolygonMesh rounded = NormalSmoothing.Even(hills, Twice with { Rounded = true });

        int moved = 0;
        for (int row = 1; row < 6; row++)
        for (int column = 1; column < 6; column++)
        {
            int point = (row * 7) + column;
            Vector3 at = hills.Points.Span[point];
            double mean = new[] { point - 7, point - 1, point + 1, point + 7 }.Average(other =>
                SingleNormals.Angle(Vector3.Dot(Vector3.Normalize(hills.Points.Span[other] - at), own[point]))
            );
            double steps = Angle(At(rounded, point), own[point]) / mean * 32767;
            Assert.True(Math.Abs(steps - Math.Round(steps)) < 0.02, $"point {point}: {steps} steps");
            double off = Angle(At(rounded, point), At(fine, point));
            Assert.InRange(off, 0, 2e-4);
            moved += off > 1e-6 ? 1 : 0;
        }

        Assert.True(moved > 20, $"{moved} of 25 moved");
    }

    [Fact]
    public void NormalsThatCameWithTheMesh_AreRoundedFromTheFacesOwn_AndAlreadyRoundedOnesStay()
    {
        PolygonMesh hills = Polygons.Grid(6, 6, (x, y) => 0.3f * MathF.Sin(x * 1.7f) * MathF.Cos(y * 1.3f));
        PolygonMesh fine = NormalSmoothing.Even(hills, Twice);
        var onlyRound = new EvenNormalsStep(1, [], Rounded: true);

        PolygonMesh rounded = NormalSmoothing.Even(fine, onlyRound);
        PolygonMesh again = NormalSmoothing.Even(rounded, onlyRound);

        PolygonMesh atOnce = NormalSmoothing.Even(hills, Twice with { Rounded = true });
        for (int i = 0; i < fine.Normals.Length; i++)
        {
            Assert.InRange(Angle(atOnce.Normals.Span[i], rounded.Normals.Span[i]), 0, 1e-4);
            Assert.InRange(Angle(rounded.Normals.Span[i], again.Normals.Span[i]), 0, 1e-4);
        }

        Assert.NotEqual(fine.Normals.ToArray(), rounded.Normals.ToArray());
    }

    [Theory]
    [InlineData(0.6, 0)]
    [InlineData(-0.6, 0)]
    [InlineData(1, 1)]
    [InlineData(-1, -1)]
    public void ARoundedNormal_ThatTurnsLessThan08DegreesFromItsFirstEdge_LiesOnThatEdge(double turn, double expected)
    {
        // The middle's first face, the lower left one, leaves it along -X.
        PolygonMesh sheet = Polygons.Grid(2, 2);
        double along = (180 + turn) * Math.PI / 180;
        var tilted = new Vector3(0.5f * (float)Math.Cos(along), 0.5f * (float)Math.Sin(along), MathF.Sqrt(0.75f));
        PolygonMesh given = sheet.With(normals: Enumerable.Repeat(tilted, sheet.Corners.Length).ToArray());

        Vector3 rounded = At(NormalSmoothing.Even(given, new EvenNormalsStep(1, [], Rounded: true)), 4);

        Assert.InRange((Math.Atan2(-rounded.Y, -rounded.X) * 180 / Math.PI) - expected, -0.01, 0.01);
        Assert.InRange(Angle(rounded, Vector3.UnitZ) * 180 / Math.PI, 29.95, 30.05);
    }

    [Fact]
    public void RoundedNormals_OfAFlatSheet_StayAsTheyAre() =>
        Assert.All(
            NormalSmoothing.Even(Polygons.Grid(2, 2), Twice with { Rounded = true }).Normals.ToArray(),
            n => Assert.Equal(Vector3.UnitZ, n)
        );

    [Theory]
    // They touch in the point alone, or have an edge in common along which both run the same way.
    [InlineData(3, 4)]
    [InlineData(1, 3)]
    public void FacesThatDoNotHangTogetherAtAPoint_RoundItsNormalEachForItself(int second, int third)
    {
        Vector3[] points = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0.5f), new(-1, 0.2f, 0), new(-1, -1, 0.2f)];
        int[][] faces =
        [
            [0, 1, 2],
            [0, second, third],
        ];

        Vector3[] both = Rounded(faces);

        Assert.Equal([both[0], both[3]], [Rounded(faces[0])[0], Rounded(faces[1])[0]]);
        Assert.NotEqual(both[0], both[3]);

        Vector3[] Rounded(params int[][] of)
        {
            Vector3[] given = [.. Enumerable.Repeat(Vector3.UnitZ, of.Length * 3)];
            return
            [
                .. NormalSmoothing
                    .Even(Polygons.Of(points, of).With(normals: given), new EvenNormalsStep(1, [], Rounded: true))
                    .Normals.Span,
            ];
        }
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    [InlineData(false, 4)]
    public void WhereThePointsFacesCancelOut_EachCornerGetsItsFacesNormal(bool rounded, int seed)
    {
        Vector3[] points =
        [
            .. Polygons.Turned(seed, new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0), new(-1, 0, 0), new(-1, -1, 0)),
        ];
        Vector3 up = Vector3.Transform(Vector3.UnitZ, Polygons.Turn(seed));
        EvenNormalsStep step = Twice with { Rounded = rounded };

        Vector3[] card = NormalSmoothing.Even(Polygons.Of(points[..4], [0, 1, 2, 3], [3, 2, 1, 0]), step).Normals.ToArray();
        // One looks up and one down, and they touch in the first point.
        Vector3[] bow = NormalSmoothing.Even(Polygons.Of(points, [0, 1, 2], [0, 5, 4]), step).Normals.ToArray();

        // Front and back cut another way, so that not even the angles are the same.
        Vector3[] cut = NormalSmoothing
            .Even(Polygons.Of(points[..4], [0, 1, 2], [0, 2, 3], [3, 2, 1, 0]), step)
            .Normals.ToArray();

        for (int corner = 0; corner < 8; corner++)
            AssertNear(corner < 4 ? up : -up, card[corner]);
        for (int corner = 0; corner < 6; corner++)
            AssertNear(corner < 3 ? up : -up, bow[corner]);
        for (int corner = 0; corner < 10; corner++)
            AssertNear(corner < 6 ? up : -up, cut[corner]);
    }

    [Theory]
    [InlineData(true, 0.001f)]
    [InlineData(false, 0.001f)]
    [InlineData(true, 0.01f)]
    [InlineData(false, 0.01f)]
    public void ASmallCardFarOut_WithItsSidesCutDifferently_KeepsBothSides(bool rounded, float size)
    {
        // Points kept in single precision bend each card a little, and otherwise in each place.
        for (int seed = 1; seed <= 60; seed++)
        {
            Vector3[] points =
            [
                .. Polygons
                    .Turned(seed, new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0))
                    .Select(point => (point * size) + new Vector3(1.1f, 1.3f, 0.9f)),
            ];
            Vector3 up = Vector3.Transform(Vector3.UnitZ, Polygons.Turn(seed));
            PolygonMesh card = Polygons.Of(points, [0, 1, 2], [0, 2, 3], [3, 2, 1, 0]);

            Vector3[] normals = NormalSmoothing.Even(card, Twice with { Rounded = rounded }).Normals.ToArray();

            for (int corner = 0; corner < normals.Length; corner++)
                Assert.True(
                    Vector3.Dot(normals[corner], corner < 6 ? up : -up) > 0.999f,
                    $"seed {seed}, corner {corner}: {normals[corner]}"
                );
        }
    }

    [Fact]
    public async Task ManyPointsAtOnePlaceWithoutANormal_TakeNoLongTime()
    {
        const int Count = 300_000;
        using var late = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var mesh = new PolygonMesh
        {
            Name = "dot",
            Points = new Vector3[Count],
            Sizes = Enumerable.Repeat(3, Count / 3).ToArray(),
            Corners = Enumerable.Range(0, Count).ToArray(),
            Materials = [new PolygonMaterial("a", Vector3.One)],
        };

        PolygonMesh evened = await Task.Run(() => NormalSmoothing.Even(mesh, Twice, late.Token), late.Token);

        Assert.All(evened.Normals.ToArray(), normal => Assert.Equal(Vector3.Zero, normal));
    }

    [Fact]
    public void NoPass_IsRefused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => NormalSmoothing.Even(Polygons.Cube(), Twice with { Passes = 0 }));

    [Fact]
    public void AStop_IsHeard()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() => NormalSmoothing.Even(Polygons.Cube(), Twice, stop.Token));
        Assert.Throws<OperationCanceledException>(() => NormalSmoothing.ByPoint(Polygons.Cube(), stop.Token));
    }

    private static Vector3 At(PolygonMesh mesh, int point) => mesh.Normals.Span[mesh.Corners.ToArray().AsSpan().IndexOf(point)];

    private static double Angle(Vector3 a, Vector3 b) =>
        2 * Math.Asin(Math.Min(1, (Vector3.Normalize(a) - Vector3.Normalize(b)).Length() / 2.0));

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-6f, $"{actual}, not {expected}");
}
