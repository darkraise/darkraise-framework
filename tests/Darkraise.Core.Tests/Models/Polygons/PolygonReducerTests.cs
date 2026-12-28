using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class PolygonReducerTests
{
    [Fact]
    public void AFlatSheet_GetsDownToTwoTriangles_WithItsFourCorners()
    {
        PolygonMesh less = Reduce(Polygons.Grid(6, 5), 2);

        Assert.Equal(2, less.TriangleCount);
        Assert.Equal(
            [new Vector3(0, 0, 0), new Vector3(6, 0, 0), new Vector3(0, 5, 0), new Vector3(6, 5, 0)],
            less.Points.ToArray()
        );
    }

    [Theory]
    [InlineData(60)]
    [InlineData(20)]
    public void ARoundRim_StaysWhereItWas_WithinAShareOfItsSize(int triangles)
    {
        PolygonMesh disc = Disc(rings: 6, around: 48, height: r => 0.2f * r * r);

        PolygonMesh less = Reduce(disc, triangles);

        Assert.True(less.TriangleCount <= triangles, $"{less.TriangleCount} triangles");
        double share = Area(less) / Area(disc);
        Assert.True(share is > 0.95 and < 1.03, $"the surface is {share:0.000} of what it was");
        foreach (Vector3 point in less.Points.Span)
            Assert.True(new Vector2(point.X, point.Y).Length() < 1.05f, $"{point} lies outside");
    }

    [Fact]
    public void ASeamBetweenMaterials_StaysClosed_AndWhereItWas()
    {
        PolygonMesh sheet = WithMaterials(Polygons.Grid(8, 8, (x, y) => 0.1f * MathF.Sin(x + y)), face => face % 8 < 3 ? 0 : 1);

        PolygonMesh less = Reduce(sheet, 24);

        Assert.True(less.TriangleCount <= 24, $"{less.TriangleCount} triangles");
        int[][] uses = [new int[less.Points.Length], new int[less.Points.Length]];
        for (int corner = 0; corner < less.Corners.Length; corner++)
            uses[less.FaceMaterials.Span[corner / 3]][less.Corners.Span[corner]]++;
        Vector3[] seam = [.. less.Points.ToArray().Where((_, i) => uses[0][i] > 0 && uses[1][i] > 0).OrderBy(p => p.Y)];
        Assert.True(seam.Length >= 2, "both materials share points");
        Assert.All(seam, point => Assert.True(MathF.Abs(point.X - 3) < 0.35f, $"{point} left the seam"));
        Assert.True(seam[0].Y < 0.35f && seam[^1].Y > 7.65f, $"the seam runs from {seam[0]} to {seam[^1]}");
    }

    [Fact]
    public void WhatCornersHold_StaysWithinWhatThereWas_AndFollowsThePlace()
    {
        PolygonMesh sheet = Coloured(Polygons.Grid(10, 10, (x, y) => 0.3f * MathF.Cos(0.5f * x) * MathF.Sin(0.4f * y)));

        PolygonMesh less = Reduce(sheet, 30);

        Assert.True(less.TriangleCount <= 30, $"{less.TriangleCount} triangles");
        ReadOnlySpan<Vector2> uvs = less.Uvs[0].Values.Span;
        ReadOnlySpan<Vector4> colours = less.Colours[0].Values.Span;
        for (int corner = 0; corner < less.Corners.Length; corner++)
        {
            Vector3 at = less.Points.Span[less.Corners.Span[corner]];
            Assert.True(uvs[corner] == Vector2.Clamp(uvs[corner], Vector2.Zero, Vector2.One), $"{uvs[corner]}");
            Assert.True(colours[corner] == Vector4.Clamp(colours[corner], new Vector4(0.5f), Vector4.One), $"{colours[corner]}");
            Assert.True(Vector2.Distance(uvs[corner] * 10, new Vector2(at.X, at.Y)) < 0.8f, $"{at} has {uvs[corner]}");
            Assert.Equal(1f, less.Normals.Span[corner].Length(), 4);
        }
    }

    [Fact]
    public void ASeamInAUvLayer_KeepsBothSides()
    {
        // Each half of the sheet has the whole picture, so no corner may get a value from between the halves.
        PolygonMesh grid = Polygons.Grid(8, 4);
        PolygonMesh sheet = Polygons.With(
            grid,
            [
                .. grid
                    .Corners.ToArray()
                    .Select((point, corner) => new Vector2((point % 9) - (corner / 4 % 8 < 4 ? 0 : 4), point / 9) / 4),
            ]
        );

        PolygonMesh less = Reduce(sheet, 4);

        Assert.Equal(4, less.TriangleCount);
        for (int triangle = 0; triangle < 4; triangle++)
        {
            float middle = Enumerable.Range(triangle * 3, 3).Average(c => less.Points.Span[less.Corners.Span[c]].X);
            for (int corner = triangle * 3; corner < (triangle * 3) + 3; corner++)
            {
                Vector3 at = less.Points.Span[less.Corners.Span[corner]];
                Assert.Equal(new Vector2(at.X - (middle < 4 ? 0 : 4), at.Y) / 4, less.Uvs[0].Values.Span[corner]);
            }
        }
    }

    [Theory]
    [InlineData(16)]
    [InlineData(8)]
    [InlineData(4)]
    public void WhereTwoUvPiecesTouchInAPoint_EachKeepsItsOwn(int triangles)
    {
        // The right half's picture is turned by a quarter about the sheet's middle, where both halves hold the same.
        PolygonMesh grid = Polygons.Grid(8, 8);
        PolygonMesh sheet = Polygons.With(
            grid,
            [.. grid.Corners.ToArray().Select((point, corner) => Uv(grid.Points.Span[point], corner / 4 % 8 >= 4))]
        );

        PolygonMesh less = Reduce(sheet, triangles);

        Assert.True(less.TriangleCount <= triangles, $"{less.TriangleCount} triangles");
        for (int corner = 0; corner < less.Corners.Length; corner++)
        {
            int first = corner / 3 * 3;
            float middle = Enumerable.Range(first, 3).Average(c => less.Points.Span[less.Corners.Span[c]].X);
            Vector2 expected = Uv(less.Points.Span[less.Corners.Span[corner]], middle > 4);
            Assert.True(
                Vector2.Distance(expected, less.Uvs[0].Values.Span[corner]) < 1e-5f,
                $"corner {corner} has {less.Uvs[0].Values.Span[corner]}, expected {expected}"
            );
        }

        static Vector2 Uv(Vector3 at, bool turned) => (turned ? new Vector2(8 - at.Y, at.X) : new Vector2(at.X, at.Y)) / 8;
    }

    [Fact]
    public void FacesThatAreAllLines_ComeBackAsTheyAre()
    {
        PolygonMesh lines = Polygons.Of([new(0, 0, 0), new(1, 0, 0)], [0, 1, 0], [1, 0, 1], [0, 0, 1]);

        Assert.Equal(3, Reduce(lines, 1).TriangleCount);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(30)]
    [InlineData(6)]
    public void NoFace_TurnsOver(int triangles)
    {
        PolygonMesh less = Reduce(Polygons.Grid(12, 12, (x, y) => ((x * 7) + (y * 5)) % 4 * 0.4f), triangles);

        for (int corner = 0; corner < less.Corners.Length; corner += 3)
        {
            Vector3 a = less.Points.Span[less.Corners.Span[corner]];
            Vector3 b = less.Points.Span[less.Corners.Span[corner + 1]];
            Vector3 c = less.Points.Span[less.Corners.Span[corner + 2]];
            Assert.True(Vector3.Cross(b - a, c - a).Z > 0, $"face {corner / 3}: {a} {b} {c}");
        }
    }

    [Fact]
    public void ABall_KeepsItsSize_AndStaysClosed()
    {
        PolygonMesh ball = Subdivision.Soften(Polygons.Cube(), new SoftenStep(3, []));

        PolygonMesh less = Reduce(ball, 80);

        Assert.InRange(less.TriangleCount, 70, 80);
        AssertClosed(less);
        double share = Volume(less) / Volume(ball);
        Assert.True(share is > 0.93 and < 1.03, $"it holds {share:0.000} of what it held");
    }

    [Fact]
    public void AClosedPiece_StopsAtFourFaces_AndSaysSoByItsCount()
    {
        PolygonMesh less = Reduce(Polygons.Cube(), 1);

        Assert.Equal(4, less.TriangleCount);
        AssertClosed(less);
    }

    [Fact]
    public void OfLoosePieces_ThoseByOthersGoFirst_AndOneOfEachMaterialStays()
    {
        // Eight leaves on top of each other, one far off, and one of another material: each a triangle, so none can shrink.
        Vector3[] triangle = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)];
        Vector3[] places = [.. Enumerable.Range(0, 8).Select(i => new Vector3(0, 0, i * 0.01f)), new(5, 0, 0), new(0, 0, 0.005f)];
        PolygonMesh leaves = Polygons.Of(
            [.. places.SelectMany(place => triangle.Select(point => point + place))],
            [.. places.Select((_, i) => new[] { i * 3, (i * 3) + 1, (i * 3) + 2 })]
        );
        PolygonMesh of = WithMaterials(leaves, face => face == 9 ? 1 : 0);

        PolygonMesh three = Reduce(of, 3);
        PolygonMesh one = Reduce(of, 1);

        Assert.Equal([0, 0, 1], three.FaceMaterials.ToArray());
        Assert.Contains(new Vector3(6, 0, 0), three.Points.ToArray());
        Assert.Equal([0, 1], one.FaceMaterials.ToArray());
    }

    [Fact]
    public void ANarrowTip_KeepsTheOuterSize()
    {
        // A sheet with one thin spike up and one out to the side: each has next to no surface, so it is the first to go.
        PolygonMesh sheet = Polygons.Grid(12, 12, (x, y) => (x, y) == (6, 6) ? 1.5f : 0.02f * ((x * y) % 3));
        Vector3[] points = [.. sheet.Points.Span, new(15, 6.05f, 0)];
        int[][] faces = [.. Faces(sheet), [(6 * 13) + 12, points.Length - 1, (7 * 13) + 12]];
        PolygonMesh spiked = Polygons.Of(points, faces);

        PolygonMesh less = Reduce(spiked, 24);

        Assert.True(less.TriangleCount <= 24, $"{less.TriangleCount} triangles");
        (Vector3 low, Vector3 high) = Box(less);
        AssertNear(new Vector3(0, 0, 0), low, new Vector3(0.0015f, 0.0012f, 0.00015f));
        AssertNear(new Vector3(15, 12, 1.5f), high, new Vector3(0.0015f, 0.0012f, 0.00015f));

        static void AssertNear(Vector3 wanted, Vector3 found, Vector3 most) =>
            Assert.True(
                MathF.Abs(wanted.X - found.X) <= most.X
                    && MathF.Abs(wanted.Y - found.Y) <= most.Y
                    && MathF.Abs(wanted.Z - found.Z) <= most.Z,
                $"{found}, expected {wanted}"
            );
    }

    [Theory]
    [InlineData(0.3f, false)]
    [InlineData(-0.2f, true)]
    public void ASmallPieceThroughALargeOne_GoesBeforeOneThatStandsFree(float lowest, bool goes)
    {
        // Two fins on a wavy sheet, two corners of which hold the outer size. The first fin is larger, so it goes last,
        // but not where it passes through the sheet.
        PolygonMesh sheet = Polygons.Grid(
            10,
            10,
            (x, y) =>
                (x, y) == (0, 0) ? 2
                : (x, y) == (10, 0) ? -1
                : 0.1f * MathF.Sin(x) * MathF.Cos(y)
        );
        Vector3[] first = [new(2.5f, 2.5f, lowest), new(3.1f, 2.5f, lowest), new(2.8f, 2.5f, lowest + 1.2f)];
        Vector3[] second = [new(6.5f, 6.5f, 0.15f), new(7.1f, 6.5f, 0.15f), new(6.8f, 6.5f, 0.95f)];
        int next = sheet.Points.Length;
        PolygonMesh finned = Marked(
            Polygons.Of(
                [.. sheet.Points.Span, .. first, .. second],
                [.. Faces(sheet), [next, next + 1, next + 2], [next + 3, next + 4, next + 5]]
            ),
            face => face == sheet.Sizes.Length
        );

        // The first of the numbers at which a fin is missing.
        PolygonMesh less = Enumerable.Range(0, 190).Select(i => Reduce(finned, 200 - i)).First(mesh => Fins(mesh) < 2);

        Assert.Equal(1, Fins(less));
        Assert.Equal(!goes, less.Marks[0].Faces.ToArray().Contains(true));

        static int Fins(PolygonMesh mesh) =>
            Faces(mesh)
                .Count(face => face.All(p => mesh.Points.Span[p].Y is 2.5f) || face.All(p => mesh.Points.Span[p].Y is 6.5f));
    }

    [Fact]
    public void ASmallMaterial_KeepsItsShare_UntilTheNumberCannotBeReachedSo()
    {
        // Under a wavy sheet lie five small leaves of another material, each a triangle.
        PolygonMesh sheet = Polygons.Grid(10, 10, (x, y) => 0.4f * MathF.Sin(x) * MathF.Cos(y));
        Vector3[] leaves =
        [
            .. Enumerable
                .Range(0, 5)
                .SelectMany(i =>
                    new Vector3[] { new(3 + (i * 0.1f), 3, -0.5f), new(3.1f + (i * 0.1f), 3, -0.5f), new(3, 3.1f, -0.5f) }
                ),
        ];
        int first = sheet.Points.Length;
        PolygonMesh both = WithMaterials(
            Polygons.Of(
                [.. sheet.Points.Span, .. leaves],
                [
                    .. Faces(sheet),
                    .. Enumerable.Range(0, 5).Select(i => new[] { first + (i * 3), first + (i * 3) + 1, first + (i * 3) + 2 }),
                ]
            ),
            face => face < sheet.Sizes.Length ? 0 : 1
        );

        Assert.Equal(5, Reduce(both, 60).FaceMaterials.ToArray().Count(m => m == 1));
        Assert.Equal(2, Reduce(both, 24).FaceMaterials.ToArray().Count(m => m == 1));
        Assert.Equal([0, 0, 1], Reduce(both, 3).FaceMaterials.ToArray());
    }

    [Fact]
    public void NodesMarksAndNames_GoWithTheirFaces()
    {
        PolygonMesh sheet = Marked(Polygons.Grid(4, 4), face => face < 4);

        PolygonMesh less = Reduce(sheet, 20);

        Assert.Equal("mesh", less.Name);
        Assert.Same(sheet.Nodes, less.Nodes);
        PolygonMark mark = Assert.Single(less.Marks);
        Assert.Equal(less.Sizes.Length, mark.Faces.Length);
        for (int face = 0; face < less.Sizes.Length; face++)
            if (Enumerable.Range(face * 3, 3).All(corner => less.Points.Span[less.Corners.Span[corner]].Y > 1.5f))
                Assert.False(mark.Faces.Span[face], $"face {face}");
    }

    [Fact]
    public void AMeshThatIsSmallEnough_ComesBackAsItIs()
    {
        PolygonMesh cube = Polygons.Cube();

        Assert.Same(cube, Reduce(cube, 12));
    }

    [Fact]
    public void TheSameMesh_GivesTheSameBytes()
    {
        PolygonMesh sheet = Coloured(Polygons.Grid(14, 14, (x, y) => MathF.Sin(x * 1.3f) * MathF.Cos(y * 0.7f)));

        byte[] one = Polygons.Write(new PolygonMeshFile(Reduce(sheet, 50), []));

        Assert.Equal(one, Polygons.Write(new PolygonMeshFile(Reduce(sheet, 50), [])));
    }

    [Fact]
    public void ThreeFacesOnOneEdge_AndFacesWithoutSize_DoNoHarm()
    {
        PolygonMesh odd = Polygons.Of(
            [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(2, 0, 0), new(3, 0, 0)],
            [0, 1, 2],
            [1, 0, 3],
            [0, 1, 4],
            [1, 5, 6],
            [0, 0, 1]
        );

        PolygonMesh less = Reduce(odd, 1);

        Assert.InRange(less.TriangleCount, 1, 4);
        Assert.All(less.Points.ToArray(), point => Assert.True(float.IsFinite(point.Length()), $"{point}"));
    }

    [Fact]
    public void AShare_IsThatShareOfTheTriangles_RoundedDownButNeverNone()
    {
        PolygonMesh hill = Polygons.Grid(12, 12, (x, y) => MathF.Sin(x * 0.5f) * MathF.Cos(y * 0.4f));

        PolygonMesh less = new ReduceStep(0) { Share = 0.3 }.Run(hill);

        Assert.Equal(Written(Reduce(hill, 86)), Written(less));
        Assert.Equal(86, new ReduceStep(0) { Share = 0.3 }.Most(hill));
        Assert.Same(hill, new ReduceStep(0) { Share = 1 }.Run(hill));
        Assert.InRange(
            new ReduceStep(0) { Share = 1e-6 }
                .Run(hill)
                .TriangleCount,
            1,
            4
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReduceStep(0) { Share = 1.5 }.Run(hill));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_ChangesNoFaceAndNoPointOutside_NorOnTheBorder(bool only)
    {
        // The right half of a hill gets fewer; the other half, of squares, has to stay to the last bit.
        PolygonMesh hill = Coloured(Polygons.Grid(16, 16, (x, y) => MathF.Sin(x * 0.5f) * MathF.Cos(y * 0.4f)));
        hill = new SmoothStep(180, []).Run(On(hill, face => (face % 16 >= 8) == only));
        var step = new ReduceStep(0)
        {
            Share = 0.25,
            Only = only ? "marked" : null,
            But = only ? null : "marked",
        };

        PolygonMesh less = step.Run(hill);

        less.Check();
        Assert.InRange(less.TriangleCount, 256 + 60, 256 + 64);
        Assert.Equal(256 + 64, step.Most(hill));
        Assert.Equal(Outside(hill), Outside(less));
        // No gap: every edge of one face alone lies on the rim of the hill.
        (Vector3 low, Vector3 high) = Box(hill);
        Dictionary<(int, int), int> edges = [];
        foreach (int[] face in Faces(less))
        {
            for (int i = 0; i < face.Length; i++)
            {
                (int a, int b) = (face[i], face[(i + 1) % face.Length]);
                (int, int) key = (Math.Min(a, b), Math.Max(a, b));
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        }

        Assert.All(edges.Values, count => Assert.InRange(count, 1, 2));
        foreach (((int a, int b), _) in edges.Where(edge => edge.Value == 1))
        {
            (Vector3 from, Vector3 to) = (less.Points.Span[a], less.Points.Span[b]);
            Assert.True(OnRim(from.X, to.X, low.X, high.X) || OnRim(from.Y, to.Y, low.Y, high.Y), $"a gap from {from} to {to}");
        }

        // The reducer lets a rim give way by a hair, as it does without a mark.
        static bool OnRim(float a, float b, float low, float high) =>
            Math.Min(Math.Max(a, b) - low, high - Math.Min(a, b)) < 0.01f;

        // Each face that stays, with all that its corners hold.
        string[] Outside(PolygonMesh mesh)
        {
            var told = new List<string>();
            int first = 0;
            for (int face = 0; face < mesh.Sizes.Length; first += mesh.Sizes.Span[face++])
            {
                if (mesh.Marks[0].Faces.Span[face] == only)
                    continue;
                told.Add(
                    string.Join(
                        ' ',
                        Enumerable
                            .Range(first, mesh.Sizes.Span[face])
                            .Select(c =>
                                $"{mesh.Points.Span[mesh.Corners.Span[c]]:R}{mesh.Colours[0].Values.Span[c]:R}{mesh.Normals.Span[c]:R}"
                            )
                    )
                );
            }

            return [.. told];
        }
    }

    [Fact]
    public void APieceBesideTheMark_IsNeverLeftOut_AndAMarkOnNothingChangesNothing()
    {
        PolygonMesh crumb = Polygons.Scaled(Polygons.Cube(), 0.01f, new Vector3(4, 4, 0.02f));
        PolygonMesh both = Polygons.Together(Polygons.Grid(8, 8), crumb);
        PolygonMesh marked = On(both, face => face < 64);

        PolygonMesh less = new ReduceStep(2) { Only = "marked" }.Run(marked);

        Assert.Equal(6, less.Sizes.ToArray().Count(size => size == 4));
        Assert.Equal(2 + 12, less.TriangleCount);
        PolygonMesh none = On(both, _ => false);
        Assert.Same(none, new ReduceStep(1) { Only = "marked" }.Run(none));
        Assert.Throws<MalformedFileException>(() => new ReduceStep(1) { Only = "other" }.Run(marked));
    }

    [Fact]
    public void AShare_LeavesNoMaterialSureOfMoreThanThatShareOfItsOwn()
    {
        // Eight flat squares of 256 have a material of their own: the hills need the triangles more.
        PolygonMesh hill = WithMaterials(
            Polygons.Grid(16, 16, (x, y) => x > 2 ? MathF.Sin(x * 0.9f) * MathF.Cos(y * 0.8f) : 0),
            face => face % 16 == 0 && face < 128 ? 1 : 0
        );

        PolygonMesh byShare = new ReduceStep(0) { Share = 0.25 }.Run(hill);
        PolygonMesh byNumber = Reduce(hill, 128);

        Assert.InRange(byShare.TriangleCount, 126, 128);
        Assert.InRange(byNumber.TriangleCount, 126, 128);
        // A twelfth of 128 for the number, a quarter of its own 16 for the share.
        Assert.Equal(10, Flat(byNumber));
        Assert.InRange(Flat(byShare), 4, 5);

        static int Flat(PolygonMesh mesh) => mesh.FaceMaterials.ToArray().Count(material => material == 1);
    }

    [Fact]
    public void Weights_AreThoseOfThePlace_AndAPointThatStaysKeepsItsOwn()
    {
        // A bent sheet that goes over from one bone to the other as it runs along x.
        PolygonMesh sheet = Polygons.Grid(16, 4, (x, _) => MathF.Sin(x * 0.4f));
        (Vector3 low, Vector3 high) = Box(sheet);
        sheet = On(sheet, face => face % 16 >= 8)
            .With(
                skin: new PolygonSkin
                {
                    Bones = [new("a", -1, default, Quaternion.Identity), new("b", 0, default, Quaternion.Identity)],
                    Weights = sheet.Points.ToArray().Select(at => At((at.X - low.X) / (high.X - low.X))).ToArray(),
                }
            );

        foreach (string? only in new[] { null, "marked" })
        {
            PolygonMesh less = new ReduceStep(0) { Share = 0.3, Only = only }.Run(sheet);

            less.Check();
            Assert.True(less.TriangleCount < sheet.TriangleCount);
            for (int point = 0; point < less.Points.Length; point++)
            {
                float share = (less.Points.Span[point].X - low.X) / (high.X - low.X);
                JointInfluences weights = less.Skin!.Weights.Span[point];
                float found = (weights.Joint0 == 1 ? weights.Weights.X : 0) + (weights.Joint1 == 1 ? weights.Weights.Y : 0);
                Assert.Equal(share, found, 0.02f);
                if (only is not null && share <= 0.5f)
                    Assert.Equal(At(share), weights);
            }
        }

        static JointInfluences At(float share) => new(0, 1, 0, 0, new Vector4(1 - share, share, 0, 0));
    }

    [Fact]
    public void AStop_IsHeard()
    {
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            PolygonReducer.Reduce(Polygons.Grid(4, 4), new ReduceStep(2), stopped.Token)
        );
    }

    private static PolygonMesh On(PolygonMesh mesh, Func<int, bool> marked) =>
        mesh.With(marks: [new PolygonMark("marked", Enumerable.Range(0, mesh.Sizes.Length).Select(marked).ToArray())]);

    private static byte[] Written(PolygonMesh mesh) => Polygons.Write(new PolygonMeshFile(mesh, []));

    private static PolygonMesh Reduce(PolygonMesh mesh, int triangles) =>
        new ReduceStep(triangles).Run(mesh, cancellationToken: TestContext.Current.CancellationToken);

    private static int[][] Faces(PolygonMesh mesh)
    {
        int first = 0;
        return
        [
            .. mesh
                .Sizes.ToArray()
                .Select(size =>
                {
                    int[] face = mesh.Corners.Slice(first, size).ToArray();
                    first += size;
                    return face;
                }),
        ];
    }

    private static (Vector3 Low, Vector3 High) Box(PolygonMesh mesh) =>
        (mesh.Points.ToArray().Aggregate(Vector3.Min), mesh.Points.ToArray().Aggregate(Vector3.Max));

    private static PolygonMesh Disc(int rings, int around, Func<float, float> height)
    {
        Vector3[] points =
        [
            new(0, 0, height(0)),
            .. Enumerable
                .Range(0, rings * around)
                .Select(i => (Away: ((i / around) + 1f) / rings, Turn: i % around * MathF.Tau / around))
                .Select(p => new Vector3(p.Away * MathF.Cos(p.Turn), p.Away * MathF.Sin(p.Turn), height(p.Away))),
        ];
        int[][] faces =
        [
            .. Enumerable.Range(0, around).Select(i => new[] { 0, 1 + i, 1 + ((i + 1) % around) }),
            .. Enumerable
                .Range(0, (rings - 1) * around)
                .Select(i => (Inner: 1 + i, Next: 1 + (i / around * around) + ((i + 1) % around)))
                .Select(p => new[] { p.Inner, p.Inner + around, p.Next + around, p.Next }),
        ];
        return Polygons.Of(points, faces);
    }

    private static PolygonMesh WithMaterials(PolygonMesh mesh, Func<int, int> material) =>
        new()
        {
            Name = mesh.Name,
            Points = mesh.Points,
            Sizes = mesh.Sizes,
            Corners = mesh.Corners,
            Materials = [new PolygonMaterial("a", Vector3.One), new PolygonMaterial("b", Vector3.Zero)],
            FaceMaterials = Enumerable.Range(0, mesh.Sizes.Length).Select(material).ToArray(),
        };

    private static PolygonMesh Marked(PolygonMesh mesh, Func<int, bool> marked) =>
        new()
        {
            Name = mesh.Name,
            Points = mesh.Points,
            Sizes = mesh.Sizes,
            Corners = mesh.Corners,
            Materials = mesh.Materials,
            Marks = [new PolygonMark("strip", Enumerable.Range(0, mesh.Sizes.Length).Select(marked).ToArray())],
            Nodes = [new PolygonNode("socket", Vector3.UnitZ, Quaternion.Identity, 1)],
        };

    /// <summary>A sheet of 10 or 14 metres with UVs by place, colours from 0.5 to 1 and normals.</summary>
    private static PolygonMesh Coloured(PolygonMesh mesh)
    {
        Vector3[] at = [.. mesh.Corners.ToArray().Select(point => mesh.Points.Span[point])];
        float size = at.Max(p => p.X);
        return new PolygonMesh
        {
            Name = mesh.Name,
            Points = mesh.Points,
            Sizes = mesh.Sizes,
            Corners = mesh.Corners,
            Materials = mesh.Materials,
            Uvs = [new PolygonLayer<Vector2>("UVMap", at.Select(p => new Vector2(p.X, p.Y) / size).ToArray())],
            Colours =
            [
                new PolygonLayer<Vector4>(
                    "Col",
                    at.Select(p => new Vector4(0.5f + (p.X / size / 2), p.Y > size / 2 ? 1 : 0.5f, 0.75f, 1 - (p.Y / size / 2)))
                        .ToArray()
                ),
            ],
            Normals = at.Select(p => Vector3.Normalize(new Vector3(-0.1f * p.X, 0.05f * p.Y, 1))).ToArray(),
        };
    }

    private static void AssertClosed(PolygonMesh mesh)
    {
        var ways = new HashSet<(int, int)>();
        for (int corner = 0; corner < mesh.Corners.Length; corner++)
        {
            int next = corner % 3 == 2 ? corner - 2 : corner + 1;
            Assert.True(ways.Add((mesh.Corners.Span[corner], mesh.Corners.Span[next])), "no edge is walked twice the same way");
        }

        Assert.All(ways, way => Assert.Contains((way.Item2, way.Item1), ways));
    }

    private static double Area(PolygonMesh mesh) => Sum(mesh, (a, b, c) => Vector3.Cross(b - a, c - a).Length() / 2);

    private static double Volume(PolygonMesh mesh) => Sum(mesh, (a, b, c) => Vector3.Dot(a, Vector3.Cross(b, c)) / 6);

    private static double Sum(PolygonMesh mesh, Func<Vector3, Vector3, Vector3, double> of)
    {
        double sum = 0;
        int first = 0;
        foreach (int size in mesh.Sizes.Span)
        {
            for (int i = 1; i + 1 < size; i++)
                sum += of(At(first), At(first + i), At(first + i + 1));
            first += size;
        }

        return sum;

        Vector3 At(int corner) => mesh.Points.Span[mesh.Corners.Span[corner]];
    }
}
