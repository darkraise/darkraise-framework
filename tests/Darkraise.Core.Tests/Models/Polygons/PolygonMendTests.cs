using System.Numerics;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

public sealed class PolygonMendTests
{
    private static readonly MendStep Usual = new(0.0005f, 32, 16);

    [Fact]
    public void AWholeMesh_StaysAsItIs()
    {
        PolygonMesh cube = Triangled(Cube());

        PolygonMesh mended = Usual.Run(cube);

        Assert.Equal(cube.Points.ToArray(), mended.Points.ToArray());
        Assert.Equal(cube.Corners.ToArray(), mended.Corners.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFinBehindAnEdge_Goes_WhicheverWayItLooks(bool back)
    {
        int[] fin = back ? [5, 7, 8] : [7, 5, 8];
        PolygonMesh cube = Cube();

        PolygonMesh mended = Usual.Run(Of([.. cube.Points.ToArray(), new(3, 0, 2)], [.. FacesOf(cube), fin]));

        Assert.Equal(new PolygonMeasures(18, 0, 0), PolygonMeasures.Of(mended));
        Assert.Equal(8, mended.Points.Length);
    }

    [Fact]
    public void AWallInside_Goes_AndTheOpenEndIsClosed()
    {
        PolygonMesh mended = Usual.Run(WalledBox());

        Assert.Equal(0, PolygonMeasures.Of(mended).OpenEdges);
        Assert.Equal(2, mended.Points.ToArray().Max(p => p.Z));
        Assert.Equal(10, AreaOf(mended), 1e-5);
    }

    [Fact]
    public void APinhole_IsClosed_AndALargerOneThanAskedStays()
    {
        // A cube without one triangle, and one without a face.
        int[][] cube = FacesOf(Triangled(Cube()));

        PolygonMesh pin = Usual.Run(Of(Cube().Points.ToArray(), cube[1..]));
        PolygonMesh open = new MendStep(0, 3, 0).Run(Of(Cube().Points.ToArray(), cube[2..]));

        Assert.Equal(new PolygonMeasures(18, 0, 0), PolygonMeasures.Of(pin));
        Assert.Equal(4, PolygonMeasures.Of(open).OpenEdges);
    }

    [Fact]
    public void AClosedHole_TakesTheValuesOfItsRim()
    {
        PolygonMesh cube = Triangled(Cube());
        PolygonMesh open = Of(cube.Points.ToArray(), FacesOf(cube)[1..]);
        PolygonMesh coloured = With(open, [.. open.Corners.ToArray().Select(point => new Vector2(point / 8f, 0))]);

        PolygonMesh mended = Usual.Run(coloured);

        Assert.Equal(12, mended.TriangleCount);
        Assert.Equal(mended.Corners.ToArray().Select(point => new Vector2(point / 8f, 0)), mended.Uvs[0].Values.ToArray());
    }

    [Fact]
    public void AFlapAtOnePoint_Goes_AndASmallClosedPartStays()
    {
        PolygonMesh cube = Cube();
        PolygonMesh small = Scaled(
            Of([new(0, 0, 0), new(2, 0, 0), new(1, 2, 0), new(1, 1, 2)], [0, 2, 1], [0, 1, 3], [1, 2, 3], [2, 0, 3]),
            .1f,
            new(3, 0, 0)
        );
        PolygonMesh flap = Of(
            [.. cube.Points.ToArray(), new(1.5f, 1.5f, 1.2f), new(1.2f, 1.6f, 1.5f), new(1.8f, 1.9f, 1.7f)],
            [.. FacesOf(cube), [7, 8, 9], [8, 10, 9]]
        );

        PolygonMesh mended = Usual.Run(Together(flap, small));

        Assert.Equal(0, PolygonMeasures.Of(mended).OpenEdges);
        Assert.Equal(12 + 4, mended.TriangleCount);
        Assert.Equal(3.2f, mended.Points.ToArray().Max(p => p.X), 1e-5f);
    }

    [Fact]
    public void ABowTie_GetsTwoPoints_AndBothHolesAreClosed()
    {
        // Two holes in a sheet of a box that meet in one point.
        PolygonMesh box = Triangled(new SoftenStep(2, []).Run(Cube()));
        int[][] faces = FacesOf(box);
        int middle = faces[0][0];
        int[][] around = [.. faces.Where(face => face.Contains(middle))];
        int[] one = around[0];
        int[] other = around.First(face => face.Intersect(one).Count() == 1);

        PolygonMesh mended = Usual.Run(Of(box.Points.ToArray(), [.. faces.Where(face => face != one && face != other)]));

        Assert.Equal(faces.Length, mended.TriangleCount);
        Assert.Equal(0, PolygonMeasures.Of(mended).OpenEdges);
        Assert.Equal(AreaOf(box), AreaOf(mended), 1e-4);
    }

    [Fact]
    public void TwoBodiesThatTouchAlongAnEdge_BecomeTwoBodies()
    {
        // Two cubes with an edge in common: it has four faces, and none is to go.
        PolygonMesh touching = Together(Cube(), Scaled(Cube(), 1, new Vector3(2, 2, 0)));
        Assert.Equal(1, PolygonMeasures.Of(new WeldStep(0).Run(touching)).OpenEdges);

        PolygonMesh mended = Usual.Run(touching);

        Assert.Equal(new PolygonMeasures(36, 0, 0), PolygonMeasures.Of(mended));
        Assert.Equal(16, mended.Points.Length);
        Assert.Equal(48, AreaOf(mended), 1e-4);
    }

    [Fact]
    public void ABodyThatTouchesItselfAndHasAHole_IsNoFin()
    {
        // Two cubes with an edge in common and a bridge between them, so that all is one body; one cube lacks a face, which
        // is more of a hole than is to be closed. Beside it a small crate stands on its own.
        PolygonMesh bridge = Of(
            [
                new(-1, -1, -1),
                new(3, -1, -1),
                new(3, -1, 1),
                new(-1, -1, 1),
                new(-1, -3, -1),
                new(3, -3, -1),
                new(3, -3, 1),
                new(-1, -3, 1),
            ],
            [4, 5, 6, 7],
            [0, 4, 7, 3],
            [1, 2, 6, 5],
            [0, 1, 5, 4],
            [3, 7, 6, 2]
        );
        int[][] cube = FacesOf(Cube());
        PolygonMesh open = Of(Cube().Points.ToArray(), cube[1..]);
        PolygonMesh body = new WeldStep(0).Run(
            Together(
                Cube(),
                Scaled(open, 1, new Vector3(2, 2, 0)),
                Scaled(Cube(), 1, new Vector3(2, -2, 0)),
                Scaled(Cube(), .1f, new Vector3(9, 0, 0)),
                bridge
            )
        );

        PolygonMesh mended = new MendStep(0, 0, 0).Run(body);

        Assert.Equal(AreaOf(body), AreaOf(mended), 1e-4);
    }

    [Fact]
    public void AnOpenSheet_IsNotClosedAlongItsOutline()
    {
        PolygonMesh sheet = Grid(5, 5);

        PolygonMesh mended = Usual.Run(sheet);

        Assert.Equal(20, PolygonMeasures.Of(mended).OpenEdges);
        Assert.Equal(25, AreaOf(mended), 1e-4);
    }

    [Fact]
    public void AHoleWhoseCutWouldLieOnAnEdge_IsCutTheOtherWay()
    {
        // A box without its lid, over whose hole a strip of the wall below already joins two opposite corners.
        PolygonMesh mended = Usual.Run(
            Of(
                [
                    new(0, 0, 1),
                    new(1, 0, 1),
                    new(1, 1, 1),
                    new(0, 1, 1),
                    new(0, 0, 0),
                    new(1, 0, 0),
                    new(1, 1, 0),
                    new(0, 1, 0),
                    new(.5f, .5f, -2),
                ],
                [0, 4, 5, 1],
                [1, 5, 6, 2],
                [2, 6, 7, 3],
                [3, 7, 4, 0],
                [4, 8, 5],
                [5, 8, 6],
                [6, 8, 7],
                [7, 8, 4]
            )
        );

        PolygonMeasures measures = PolygonMeasures.Of(mended);
        Assert.Equal(0, measures.OpenEdges);
        Assert.Equal(0, measures.Inward);
    }

    [Fact]
    public void WhatGoesInTwice_ComesOutTheSame_AndAStopIsHeard()
    {
        PolygonMesh once = Usual.Run(WalledBox());

        Assert.Equal(Usual.Run(WalledBox()).Corners.ToArray(), once.Corners.ToArray());
        Assert.Equal(once.Corners.ToArray(), Usual.Run(once).Corners.ToArray());
        Assert.Throws<OperationCanceledException>(() => Usual.Run(WalledBox(), null, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void AShellInsideOut_IsTurned()
    {
        PolygonMesh turned = new TurnOutStep().Run(Together(Reversed(Cube()), Scaled(Cube(), 1, new Vector3(4, 0, 0))));

        Assert.Equal(new PolygonMeasures(24, 0, 0), PolygonMeasures.Of(turned));
    }

    [Fact]
    public void AHollow_KeepsLookingIntoItself_AndSoDoesABodyInAnother()
    {
        PolygonMesh jar = Together(Cube(), Reversed(Scaled(Cube(), .9f)));
        PolygonMesh nested = Together(Cube(), Scaled(Cube(), .5f));

        Assert.Equal(jar.Corners.ToArray(), new TurnOutStep().Run(jar).Corners.ToArray());
        Assert.Equal(nested.Corners.ToArray(), new TurnOutStep().Run(nested).Corners.ToArray());
    }

    [Fact]
    public void AFaceTurnedIn_IsTurnedBack_WithItsNormalsAndValues()
    {
        int[][] faces = FacesOf(Cube());
        faces[2] = [.. faces[2].Reverse()];
        PolygonMesh mesh = Of(Cube().Points.ToArray(), faces);
        mesh = mesh.With(normals: PolygonsNormals(mesh));

        PolygonMesh turned = new TurnOutStep().Run(mesh);

        Assert.Equal(0, PolygonMeasures.Of(turned).Inward);
        Assert.Equal(PolygonsNormals(turned), turned.Normals.ToArray());
    }

    [Fact]
    public void AnOpenSheet_KeepsTheSideOfMostOfItsArea()
    {
        PolygonMesh sheet = Of(
            [new(0, 0, 0), new(1, 0, 0), new(2, 0, 0), new(4, 0, 0), new(0, 1, 0), new(1, 1, 0), new(2, 1, 0), new(4, 1, 0)],
            [0, 1, 5, 4],
            [2, 1, 5, 6],
            [2, 3, 7, 6]
        );

        Assert.All(PolygonsNormals(new TurnOutStep().Run(sheet)), normal => Assert.Equal(1, normal.Z, 1e-6f));
        Assert.All(PolygonsNormals(new TurnOutStep().Run(Reversed(sheet))), normal => Assert.Equal(-1, normal.Z, 1e-6f));
    }

    [Fact]
    public void ABodyWithAPinhole_IsABody_AndNoSheet()
    {
        // Inside out, with one of its many triangles missing: as a sheet it would stay so.
        PolygonMesh ball = Triangled(new SoftenStep(3, []).Run(Cube()));
        PolygonMesh open = Reversed(Of(ball.Points.ToArray(), FacesOf(ball)[1..]));

        Assert.True(PolygonMeasures.Of(new TurnOutStep().Run(open)).Inward < .01);
    }

    [Fact]
    public void ShellsJoinedThroughEdgesThatDisagree_StayOutside()
    {
        // Two cubes at one line, which is two edges on the same places; each joins a face of the one to a face of the other,
        // and both run along it the same way: no winding agrees everywhere, but as it came all looks outwards.
        Vector3[] a = [.. Cube().Points.ToArray().Select(p => ((p + Vector3.One) / 2) - new Vector3(1, 1, 0))];
        Vector3[] b = [.. Cube().Points.ToArray().Select(p => (p + Vector3.One) / 2)];
        const int s0 = 16,
            s1 = 17,
            t0 = 18,
            t1 = 19;
        PolygonMesh pair = Of(
            [.. a, .. b, new(0, 0, 0), new(0, 0, 1), new(0, 0, 0), new(0, 0, 1)],
            [0, 2, t0, s0, 1],
            [4, 5, s1, t1, 6],
            [0, 1, 5, 4],
            [1, s0, s1, 5],
            [t0, 2, 6, t1],
            [2, 0, 4, 6],
            [s0, 10, 11, 9, t0],
            [t1, 13, 15, 14, s1],
            [t0, 9, 13, t1],
            [10, s0, s1, 14],
            [9, 11, 15, 13],
            [11, 10, 14, 15]
        );
        Assert.Equal(0, PolygonMeasures.Of(pair).Inward);

        Assert.Equal(0, PolygonMeasures.Of(new TurnOutStep().Run(pair)).Inward);
    }

    [Fact]
    public void AFile_NamesBothSteps()
    {
        PolygonMeshFile file = Read(
            Triangle
                + """, "steps": [{ "do": "mend" }, { "do": "mend", "share": 0.001, "hole": 8, "piece": 4 }, { "do": "turnOut" }]"""
        );

        Assert.Equal([new MendStep(0.0005f, 32, 16), new MendStep(0.001f, 8, 4), new TurnOutStep()], file.Steps);
        Assert.Equal(file.Steps, Read(System.Text.Encoding.UTF8.GetString(Write(file))[1..^1]).Steps);
    }

    private static PolygonMesh Triangled(PolygonMesh mesh)
    {
        int[][] faces =
        [
            .. FacesOf(mesh).SelectMany(face => new int[][] { [face[0], face[1], face[2]], [face[0], face[2], face[3]] }),
        ];
        return Of(mesh.Points.ToArray(), faces);
    }

    /// <summary>A box of 1 by 1 by 2 with a wall at half its height and no lid.</summary>
    private static PolygonMesh WalledBox()
    {
        Vector3[] points = [.. Enumerable.Range(0, 12).Select(i => new Vector3(i & 1, (i >> 1) & 1, i / 4))];
        int[] Ring(int z) => [4 * z, (4 * z) + 1, (4 * z) + 3, (4 * z) + 2];
        IEnumerable<int[]> Sides(int z) =>
            Enumerable
                .Range(0, 4)
                .Select(i => new[] { Ring(z)[i], Ring(z)[(i + 1) % 4], Ring(z + 1)[(i + 1) % 4], Ring(z + 1)[i] });
        return Of(
            points,
            [
                [.. Ring(0).Reverse()],
                Ring(1),
                .. Sides(0),
                .. Sides(1),
            ]
        );
    }

    /// <summary>For each corner the normal of its face.</summary>
    private static Vector3[] PolygonsNormals(PolygonMesh mesh) =>
        [
            .. FacesOf(mesh)
                .SelectMany(face =>
                {
                    (Vector3 a, Vector3 b, Vector3 c) = (
                        mesh.Points.Span[face[0]],
                        mesh.Points.Span[face[1]],
                        mesh.Points.Span[face[2]]
                    );
                    return Enumerable.Repeat(Vector3.Normalize(Vector3.Cross(b - a, c - a)), face.Length);
                }),
        ];
}
