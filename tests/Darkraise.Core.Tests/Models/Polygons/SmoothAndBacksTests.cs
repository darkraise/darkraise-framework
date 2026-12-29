using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Normals by angle, and twins behind faces that are seen from behind.</summary>
public sealed class SmoothAndBacksTests
{
    [Theory]
    [InlineData(49, false)]
    [InlineData(51, true)]
    public void Smooth_PartsTheNormals_WhereFacesMeetAtMoreThanTheAngle(double bend, bool parted)
    {
        PolygonMesh roof = Roof(bend);

        Vector3[] normals = new SmoothStep(50, []).Run(roof).Normals.ToArray();

        // Corner 1 of the first face and corner 0 of the second stand on one point of the ridge.
        (Vector3 left, Vector3 right) = FaceNormals(roof);
        Near(parted ? left : Vector3.UnitZ, normals[1]);
        Near(parted ? right : Vector3.UnitZ, normals[4]);
        Near(left, normals[0]);
        Near(right, normals[5]);
    }

    [Theory]
    [InlineData(PolygonOver.Both, new[] { 0 }, false)]
    [InlineData(PolygonOver.Both, new[] { 0, 1 }, true)]
    [InlineData(PolygonOver.Either, new[] { 1 }, true)]
    [InlineData(PolygonOver.Either, new int[0], false)]
    public void Smooth_GoesOnOverAMark_ByBothItsFacesOrByEither(PolygonOver sides, int[] marked, bool smooth)
    {
        PolygonMesh roof = Roof(80).With(marks: [new PolygonMark("m", new[] { marked.Contains(0), marked.Contains(1) })]);

        PolygonMesh made = new SmoothStep(50, [KeyValuePair.Create("m", sides)]).Run(roof);

        Near(smooth ? Vector3.UnitZ : FaceNormals(roof).Left, made.Normals.Span[1]);
        Assert.Throws<MalformedFileException>(() => new SmoothStep(50, [KeyValuePair.Create("n", sides)]).Run(roof));
    }

    [Fact]
    public void Smooth_WeighsAFaceByItsAngle_SoThatHowItIsCutDoesNotCount()
    {
        PolygonMesh cube = new SmoothStep(100, []).Run(Cube());
        PolygonMesh cut = new SmoothStep(100, []).Run(Triangled(Cube()));

        for (int corner = 0; corner < cube.Corners.Length; corner++)
            Near(Vector3.Normalize(cube.Points.Span[cube.Corners.Span[corner]]), cube.Normals.Span[corner]);
        for (int corner = 0; corner < cut.Corners.Length; corner++)
            Near(Vector3.Normalize(cut.Points.Span[cut.Corners.Span[corner]]), cut.Normals.Span[corner]);
    }

    [Fact]
    public void Smooth_PartsFacesTurnedAgainstEachOther_AndGivesAFaceWithoutAreaNothingToSay()
    {
        PolygonMesh turned = Of(
            [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0), new(2, 0, 0), new(2, 1, 0)],
            [0, 1, 2, 3],
            [1, 2, 5, 4]
        );
        PolygonMesh sliver = Of([new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(0.5f, 0, 0)], [0, 1, 2], [0, 3, 1]);

        Vector3[] both = new SmoothStep(180, []).Run(turned).Normals.ToArray();
        Vector3[] flat = new SmoothStep(10, []).Run(sliver).Normals.ToArray();

        Assert.All(both[..4], normal => Near(Vector3.UnitZ, normal));
        Assert.All(both[4..], normal => Near(-Vector3.UnitZ, normal));
        Assert.All(flat[..3], normal => Near(Vector3.UnitZ, normal));
    }

    [Fact]
    public void AnOpenSkirt_GetsBacks_AndAClosedBallNone()
    {
        PolygonMesh ball = Subdivision.Soften(Cube(), new SoftenStep(2, []));
        PolygonMesh skirt = Skirt();

        PolygonMesh both = new BacksStep(
            0.01f,
            24,
            100,
            [
                [],
            ]
        ).Run(Together(skirt, Scaled(ball, 1, new Vector3(50, 0, 0))));

        both.Check();
        Assert.Equal((2 * skirt.Sizes.Length) + ball.Sizes.Length, both.Sizes.Length);
        Assert.Equal(ball.Sizes.Length, new BacksStep(
                0.01f,
                24,
                2,
                [
                    [],
                ]
            ).Run(ball).Sizes.Length);
        // Something large close behind it hides the back of a sheet but for its rim.
        PolygonMesh sheet = Scaled(Grid(1, 1), 1);
        PolygonMesh wall = Scaled(Cube(), 50, new Vector3(0, 0, -50.001f));
        Assert.Equal(1 + 6, new BacksStep(
                0.0001f,
                24,
                1,
                [
                    [],
                ]
            ).Run(Together(sheet, wall)).Sizes.Length);
    }

    [Fact]
    public void AFaceHiddenAtItsMiddleAlone_GetsItsBack()
    {
        // A block right behind the middle of a sheet: a quarter of the way in from a corner nothing hides it.
        PolygonMesh sheet = Scaled(Grid(1, 1), 1);
        Vector3 middle = sheet.Points.ToArray().Aggregate((a, b) => a + b) / 4;
        PolygonMesh block = Scaled(Cube(), 0.1f, middle - new Vector3(0, 0, 0.1002f));

        PolygonMesh made = new BacksStep(
            0.0001f,
            24,
            1,
            [
                [],
            ]
        ).Run(Together(sheet, block));

        Assert.Equal(1 + 6 + 1, made.Sizes.Length);
    }

    [Theory]
    [InlineData(0.00005f, 2)]
    [InlineData(-0.00005f, 2)]
    [InlineData(0f, 2)]
    [InlineData(0.001f, 2)]
    [InlineData(0.01f, 4)]
    public void AFaceWithALiningOfItsOwn_GetsNoBackThatWouldCoverIt(float gap, int faces)
    {
        PolygonMesh sheet = Grid(1, 1);
        PolygonMesh lining = Scaled(Reversed(sheet), 1, new Vector3(0, 0, -gap));

        PolygonMesh made = new BacksStep(
            0.0015f,
            24,
            2,
            [
                [],
            ]
        ).Run(Together(sheet, lining));

        Assert.Equal(faces, made.Sizes.Length);
    }

    [Fact]
    public void CardsWithBothSidesOnOnePlace_GetNoBacks_HoweverTheyStand()
    {
        Vector3[] six =
        [
            .. Enumerable.Range(0, 6).Select(i => MathF.SinCos(MathF.Tau * i / 6)).Select(at => new Vector3(at.Cos, at.Sin, 0)),
        ];
        PolygonMesh plate = Of(six, [0, 1, 2, 3, 4, 5]);
        PolygonMesh card = Together(
            Grid(1, 1),
            Reversed(Grid(1, 1)),
            Scaled(plate, 1, new Vector3(0, 0, 3)),
            Scaled(Reversed(plate), 1, new Vector3(0, 0, 3))
        );
        PolygonMesh cards = Together([
            .. Enumerable
                .Range(0, 1_500)
                .Select(i =>
                    Of(
                        [.. Turned(i, card.Points.ToArray()).Select(p => p + new Vector3(i % 40 * 9, i / 40 * 9, 0))],
                        FacesOf(card)
                    )
                ),
        ]);

        Assert.Equal(cards.Sizes.Length, Backs(0.0015f).Run(cards).Sizes.Length);
    }

    [Fact]
    public void TheLimit_CountsTheBacksThatAreGiven_NotThoseThatCouldBe()
    {
        // Six faces of a closed box ask for nothing, and the open square for four points and corners.
        PolygonMesh mesh = Together(Cube(), Scaled(Grid(1, 1), 1, new Vector3(9, 9, 9)));

        Assert.Equal(8, Backs(0.01f).Run(mesh, new PolygonLimits { MaxPoints = 24 + 4 + 4 }).Sizes.Length);
        Assert.Throws<ModelLimitExceededException>(() => Backs(0.01f).Run(mesh, new PolygonLimits { MaxPoints = 24 + 4 + 3 }));
    }

    [Fact]
    public async Task AFaceOfVeryManyCorners_HearsAStop()
    {
        // A disc in a closed box: no ray gets away from any of its many places.
        const int Corners = 4_000;
        var limits = new PolygonLimits { MaxRays = 65_536 };
        Vector3[] rim =
        [
            .. Enumerable
                .Range(0, Corners)
                .Select(i => MathF.SinCos(MathF.Tau * i / Corners))
                .Select(at => new Vector3(at.Cos, at.Sin, 0) * 0.3f),
        ];
        PolygonMesh hidden = Together(Of(rim, [.. Enumerable.Range(0, Corners)]), Cube());
        using var stop = new CancellationTokenSource();
        Task<PolygonMesh> work = Task.Run(() =>
            new BacksStep(
                0.001f,
                65_536,
                2,
                [
                    [],
                ]
            ).Run(hidden, limits, stop.Token)
        );

        // Long enough for the work to be at the face's places, and far too short for all of them.
        await Task.Delay(1000);
        Assert.False(work.IsCompleted);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private static BacksStep Backs(float offset) =>
        new(
            offset,
            24,
            2,
            [
                [],
            ]
        );

    [Fact]
    public void ATwin_LiesTheOffsetBehind_LooksBack_AndHasAllThatItsFaceHas()
    {
        // A bent strip: its two faces stand at 90 degrees, so that their shared points go farther.
        PolygonMesh strip = Of(
            [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0), new(1, 0, -1), new(1, 1, -1)],
            [0, 1, 2, 3],
            [1, 4, 5, 2]
        );
        PolygonMesh dressed = new SmoothStep(30, []).Run(
            strip.With(
                uvs: [new("UVMap", Enumerable.Range(0, 8).Select(i => new Vector2(i, i * i)).ToArray())],
                colours: [new("Shade", Enumerable.Range(0, 8).Select(i => new Vector4(i / 8f)).ToArray())],
                marks: [new PolygonMark("m", new[] { false, true })],
                skin: new PolygonSkin
                {
                    Bones = [.. Enumerable.Range(0, 6).Select(i => new PolygonBone($"{i}", -1, default, Quaternion.Identity))],
                    Weights = Enumerable
                        .Range(0, 6)
                        .Select(i => new JointInfluences((ushort)i, 0, 0, 0, Vector4.UnitX))
                        .ToArray(),
                }
            )
        );

        PolygonMesh made = new BacksStep(
            0.01f,
            24,
            2,
            [
                [],
            ]
        ).Run(dressed);

        made.Check();
        Assert.Equal([4, 4, 4, 4], made.Sizes.ToArray());
        Assert.Equal(12, made.Points.Length);
        Assert.Equal(dressed.Points.ToArray(), made.Points.ToArray()[..6]);
        Assert.Equal([false, true, false, true], made.Marks[0].Faces.ToArray());
        int[][] faces = FacesOf(made);
        for (int face = 0; face < 2; face++)
        {
            Vector3 normal = dressed.Normals.Span[face * 4];
            for (int i = 0; i < 4; i++)
            {
                (int own, int twin) = ((face * 4) + i, 8 + (face * 4) + 3 - i);
                (int at, int behind) = (faces[face][i], faces[face + 2][3 - i]);
                Assert.Equal(-0.01f, Vector3.Dot(made.Points.Span[behind] - made.Points.Span[at], normal), 1e-6f);
                Assert.Equal(-made.Normals.Span[own], made.Normals.Span[twin]);
                Assert.Equal(made.Uvs[0].Values.Span[own], made.Uvs[0].Values.Span[twin]);
                Assert.Equal(made.Colours[0].Values.Span[own], made.Colours[0].Values.Span[twin]);
                Assert.Equal(made.Skin!.Weights.Span[at], made.Skin.Weights.Span[behind]);
            }
        }
    }

    [Fact]
    public void ATwin_LiesTheOffsetBehindEachFace_WhereThreeUnlikeFacesMeet()
    {
        // A corner of a tent: a wide face, a narrow steep one and a third, so that no mean of them is right for all.
        PolygonMesh tent = Of(
            [new(0, 0, 0), new(3, 0, -0.5f), new(1, 2, -0.4f), new(-0.5f, 0.6f, -2), new(-1, 3, -1)],
            [0, 1, 2],
            [0, 2, 4],
            [0, 4, 3]
        );

        PolygonMesh made = new BacksStep(
            0.01f,
            24,
            2,
            [
                [],
            ]
        ).Run(tent);

        int[][] faces = FacesOf(made);
        Assert.Equal(6, faces.Length);
        ReadOnlySpan<Vector3> at = made.Points.Span;
        for (int face = 0; face < 3; face++)
        {
            int[] own = faces[face];
            Vector3 normal = Vector3.Normalize(Vector3.Cross(at[own[1]] - at[own[0]], at[own[2]] - at[own[0]]));
            for (int i = 0; i < 3; i++)
                Assert.Equal(-0.01f, Vector3.Dot(at[faces[face + 3][2 - i]] - at[own[i]], normal), 3e-6f);
        }

        // A needle's two sides, nearly back to back, would send their edge far away: it goes twice the offset.
        PolygonMesh needle = Of(
            [new(0, 0, 0), new(0, 1, 0), new(0.05f, 1, -1), new(0.05f, 0, -1), new(-0.05f, 1, -1), new(-0.05f, 0, -1)],
            [0, 3, 2, 1],
            [0, 1, 4, 5]
        );
        made = new BacksStep(
            0.01f,
            24,
            2,
            [
                [],
            ]
        ).Run(needle);
        Assert.Equal(4, made.Sizes.Length);
        Assert.Equal(0.02f, Vector3.Distance(made.Points.Span[0], made.Points.Span[FacesOf(made)[2][^1]]), 1e-6f);
    }

    [Fact]
    public void AFlapSeenInOnePoseAlone_GetsItsBackByThatPose()
    {
        // A lid that lies close on a block, hung at its hinge: opened, its lower side shows.
        PolygonMesh lid = Scaled(Grid(1, 1), 1, new Vector3(0, 0, 0.0005f));
        PolygonMesh block = Scaled(Cube(), 5, new Vector3(0, 0, -5));
        PolygonMesh both = Together(lid, block);
        PolygonMesh doll = both.With(
            skin: new PolygonSkin
            {
                Bones = [new("block", -1, default, Quaternion.Identity), new("lid", 0, default, Quaternion.Identity)],
                Weights = Enumerable
                    .Range(0, both.Points.Length)
                    .Select(i => new JointInfluences((ushort)(i < 4 ? 1 : 0), 0, 0, 0, Vector4.UnitX))
                    .ToArray(),
            }
        );
        PolygonTurn[] open = [new("lid", 'y', -60)];

        Assert.Equal(7, new BacksStep(
                0.0001f,
                24,
                1,
                [
                    [],
                ]
            ).Run(doll).Sizes.Length);
        Assert.Equal(8, new BacksStep(
                0.0001f,
                24,
                1,
                [
                    [],
                    open,
                ]
            ).Run(doll).Sizes.Length);
        // The mesh itself stays at rest.
        Assert.Equal(
            doll.Points.ToArray(),
            new BacksStep(0.0001f, 24, 1, [open]).Run(doll).Points.ToArray()[..doll.Points.Length]
        );
        Assert.Throws<MalformedFileException>(() => new BacksStep(0.0001f, 24, 1, [open]).Run(both));
    }

    [Fact]
    public void Backs_AreTheSameOnAnyNumberOfThreads_AndHearAStop()
    {
        PolygonMesh cloth = Grid(20, 20, (x, y) => MathF.Sin(x * 1.3f) * MathF.Cos(y * 0.7f));
        var step = new BacksStep(
            0.01f,
            24,
            3,
            [
                [],
            ]
        );

        PolygonMesh one = BackFaces.Give(cloth, step, PolygonLimits.Default, new ParallelOptions { MaxDegreeOfParallelism = 1 });
        PolygonMesh eight = BackFaces.Give(
            cloth,
            step,
            PolygonLimits.Default,
            new ParallelOptions { MaxDegreeOfParallelism = 8 }
        );

        Assert.Equal(one.Points.ToArray(), eight.Points.ToArray());
        Assert.Equal(one.Corners.ToArray(), eight.Corners.ToArray());
        Assert.True(one.Sizes.Length > cloth.Sizes.Length);
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        Assert.Throws<OperationCanceledException>(() => step.Run(cloth, cancellationToken: stopped.Token));
        Assert.Throws<OperationCanceledException>(() => new SmoothStep(30, []).Run(cloth, cancellationToken: stopped.Token));
        Assert.Throws<ModelLimitExceededException>(() => step.Run(cloth, new PolygonLimits { MaxPoints = 2000 }));
    }

    [Fact]
    public void BothSteps_AreReadAndWritten_AndWhatIsWrongIsRefusedAtItsPlace()
    {
        const string Bone = """ "bones": [{ "name": "hip", "place": [0,0,0] }] """;
        const string Steps = """
            { "do": "smooth", "angle": 50, "over": { "no_strip": "either" } },
            { "do": "backs", "offset": 0.0015, "rays": 12, "reach": 3, "poses": [{}, { "hip": ["z", 40] }] },
            { "do": "backs", "offset": 0.0015 }
            """;
        PolygonMeshFile file = Read($"{Leaf}, {Bone}, \"steps\": [{Steps}]");

        byte[] written = Write(file);
        PolygonMeshFile again = PolygonMeshFile.Read(written);

        Assert.Equal(written, Write(again));
        var smooth = Assert.IsType<SmoothStep>(again.Steps[0]);
        Assert.Equal(50, smooth.Angle);
        Assert.Equal([KeyValuePair.Create("no_strip", PolygonOver.Either)], smooth.Over);
        var backs = Assert.IsType<BacksStep>(again.Steps[1]);
        Assert.Equal((0.0015f, 12, 3f, 2), (backs.Offset, backs.Rays, backs.Reach, backs.Poses.Count));
        Assert.Equal([new PolygonTurn("hip", 'z', 40)], backs.Poses[1]);
        backs = Assert.IsType<BacksStep>(again.Steps[2]);
        Assert.Equal((24, 2f), (backs.Rays, backs.Reach));
        Assert.Empty(Assert.Single(backs.Poses));
        Refused("""{ "do": "smooth" }""", "steps[0]: 'angle' is missing");
        Refused("""{ "do": "smooth", "angle": 5, "over": { "no_strip": "all" } }""", "steps[0].over.no_strip: \"both\" or");
        Refused("""{ "do": "smooth", "angle": 5, "over": { "x": "both" } }""", "steps[0].over.x: no faces are marked so");
        Refused("""{ "do": "backs", "rays": 2 }""", "steps[0]: 'offset' is missing");
        Refused("""{ "do": "backs", "offset": 1, "poses": [{ "hop": ["x", 1] }] }""", "steps[0].poses[0].hop: there is no bone");
        string many = string.Join(',', Enumerable.Repeat("{}", 40));
        string twice = $$"""{ "do": "backs", "offset": 1, "poses": [{{many}}] }""";
        Assert.StartsWith(
            "steps[1].poses: allowed are 64",
            Assert.Throws<ModelLimitExceededException>(() => Read($"{Leaf}, \"steps\": [{twice}, {twice}]")).Message
        );

        static void Refused(string step, string said) =>
            Assert.StartsWith(
                said,
                Assert.Throws<MalformedFileException>(() => Read($"{Leaf}, {Bone}, \"steps\": [{step}]")).Message
            );
    }

    /// <summary>Two squares that meet at a ridge along y, each looking half the bend out of the vertical.</summary>
    private static PolygonMesh Roof(double bend)
    {
        (double sin, double cos) = Math.SinCos(double.DegreesToRadians(bend / 2));
        var (x, z) = ((float)cos, -(float)sin);
        return Of(
            [new(-x, 0, z), new(0, 0, 0), new(0, 1, 0), new(-x, 1, z), new(x, 0, z), new(x, 1, z)],
            [0, 1, 2, 3],
            [1, 4, 5, 2]
        );
    }

    private static (Vector3 Left, Vector3 Right) FaceNormals(PolygonMesh roof)
    {
        ReadOnlySpan<Vector3> at = roof.Points.Span;
        return (
            Vector3.Normalize(Vector3.Cross(at[1] - at[0], at[2] - at[0])),
            Vector3.Normalize(Vector3.Cross(at[4] - at[1], at[5] - at[1]))
        );
    }

    /// <summary>A tube of eight sides, open below and above.</summary>
    private static PolygonMesh Skirt()
    {
        Vector3[] points =
        [
            .. Enumerable
                .Range(0, 16)
                .Select(i => new Vector3(MathF.Cos(i % 8 * MathF.PI / 4), MathF.Sin(i % 8 * MathF.PI / 4), i / 8)),
        ];
        return Of(points, [.. Enumerable.Range(0, 8).Select(i => new[] { i, (i + 1) % 8, ((i + 1) % 8) + 8, i + 8 })]);
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 2e-6f, $"{expected} expected, {actual} is there");
}
