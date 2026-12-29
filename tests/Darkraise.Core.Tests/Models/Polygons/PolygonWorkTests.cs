using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>The steps that move and join, what is kept, and the three measures.</summary>
public sealed class PolygonWorkTests
{
    [Theory]
    [InlineData("mend")]
    [InlineData("unwrap")]
    public void AStepThatCutsFaces_CountsTheTrianglesBeforeIt(string name)
    {
        // Two faces of 40 corners each: 80 as they are, and 228 as 76 triangles.
        PolygonMesh coins = Coins();
        PolygonStep step = name == "mend" ? new MendStep(0, 0, 0) : new UnwrapStep(64);

        Assert.Equal(76, step.Run(coins, new PolygonLimits { MaxPoints = 228 }).TriangleCount);
        ModelLimitExceededException error = Assert.Throws<ModelLimitExceededException>(() =>
            new PolygonWork(coins, new PolygonLimits { MaxPoints = 227 }).Do(step)
        );
        Assert.StartsWith($"steps[0]: {name}: ", error.Message, StringComparison.Ordinal);
        Assert.Contains("228", error.Message, StringComparison.Ordinal);
    }

    // Two coins of 40 corners have 80 as they are, and more as the triangles that are left of them.
    [Fact]
    public void AReducedMesh_IsHeldToTheLimitOfCorners()
    {
        PolygonMesh coins = Coins();
        var step = new ReduceStep(70);
        int corners = step.Run(coins).Corners.Length;

        Assert.True(corners > coins.Corners.Length, $"{corners} corners");
        ModelLimitExceededException error = Assert.Throws<ModelLimitExceededException>(() =>
            new PolygonWork(coins, new PolygonLimits { MaxPoints = corners - 1 }).Do(step)
        );
        Assert.StartsWith("steps[0]: reduce: ", error.Message, StringComparison.Ordinal);
    }

    private static PolygonMesh Coins()
    {
        Vector3[] ring =
        [
            .. Enumerable.Range(0, 40).Select(i => new Vector3(MathF.Cos(i * MathF.Tau / 40), MathF.Sin(i * MathF.Tau / 40), 0)),
        ];
        return Of(
            [.. ring, .. ring.Select(p => p + (3 * Vector3.UnitX))],
            [.. Enumerable.Range(0, 40)],
            [.. Enumerable.Range(40, 40)]
        );
    }

    [Fact]
    public void ATurn_GoesAgainstTheClockSeenFromAbove_AndTakesNormalsAndNodesAlong()
    {
        PolygonMesh leaf = PolygonWorkTests.Do(Read(Leaf).Mesh, new TurnStep(90));

        Near(new Vector3(0, 1, 0), leaf.Points.Span[1]);
        Near(new Vector3(-1, 0, .5f), leaf.Points.Span[3]);
        Near(Vector3.UnitZ, leaf.Normals.Span[0]);
        // 73.74 degrees about Z before, 163.74 now.
        Assert.True(
            MathF.Abs(
                Quaternion.Dot(leaf.Nodes[0].Turn, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 163.7398f * MathF.PI / 180))
            ) > .999999f
        );

        PolygonMesh tilted = Do(Grid(1, 1).With(normals: Enumerable.Repeat(Vector3.UnitX, 4).ToArray()), new TurnStep(90));
        Near(Vector3.UnitY, tilted.Normals.Span[2]);
    }

    [Fact]
    public void Place_GivesTheHeight_TheFloorAndTheMiddle()
    {
        PolygonMesh box = Do(Cube(), new TurnStep(30), new PlaceStep(.5f));

        Vector3[] at = box.Points.ToArray();
        Assert.Equal(0, at.Min(p => p.Z));
        Assert.Equal(.5f, at.Max(p => p.Z));
        Assert.Equal(0, at.Min(p => p.X) + at.Max(p => p.X), 1e-6f);
        Assert.Equal(0, at.Min(p => p.Y) + at.Max(p => p.Y), 1e-6f);
        Assert.Equal(.5f, Vector3.Distance(at[0], at[1]), 1e-6f);

        PolygonNode socket = Do(Read(Leaf).Mesh, new PlaceStep(1)).Nodes[0];
        Near(new Vector3(-1, -1, 2), socket.Place);
        Assert.Equal(4, socket.Scale);
    }

    [Fact]
    public void AFlatMesh_CannotBeGivenAHeight_AndTheMistakeNamesItsStep()
    {
        var work = new PolygonWork(Grid(2, 2));
        work.Do(new TurnStep(10));

        MalformedFileException refused = Assert.Throws<MalformedFileException>(() => work.Do(new PlaceStep(1)));

        Assert.StartsWith("steps[1]: place: ", refused.Message);
        // What a turn in space leaves over of a flat sheet is no height either.
        Assert.Throws<MalformedFileException>(() => Do(Grid(2, 2, (x, _) => x * 1e-7f), new PlaceStep(1)));
        Assert.Equal(1, Do(Grid(2, 2, (x, _) => x * 1e-5f), new PlaceStep(1)).Points.ToArray().Max(p => p.Z));
    }

    [Fact]
    public void APlace_NeverPutsAnythingFartherOutThanAFileMayHold()
    {
        PolygonMesh wide = Of([new(0, 0, 0), new(1000, 0, 0), new(0, 1, 0.01f)], [0, 1, 2]);
        PolygonMesh small = Scaled(Cube(), 1e-35f);
        PolygonMesh far = Cube().With(nodes: [new PolygonNode("far", new Vector3(0, 0, 1e6f), Quaternion.Identity, 1)]);

        foreach (
            PolygonMesh mesh in new[] { wide, far, small.With(nodes: [far.Nodes[0] with { Place = default, Scale = 1e6f }]) }
        )
        {
            string said = Assert.Throws<ModelLimitExceededException>(() => Do(mesh, new PlaceStep(1000))).Message;
            Assert.StartsWith("steps[0]: place: ", said, StringComparison.Ordinal);
        }

        Assert.Equal(1000, Do(small, new PlaceStep(1000)).Points.ToArray().Max(p => p.Z));
    }

    [Fact]
    public void AWeld_JoinsWhatLiesClose_AndLeavesWhatLiesFartherOff()
    {
        // Two triangles beside each other, their shared side a thousandth and a hundredth apart.
        PolygonMesh torn = Of(
            [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(.001f, 0, 0), new(1, 1.01f, 0), new(0, 1, 0)],
            [0, 1, 2],
            [3, 4, 5]
        );

        PolygonMesh near = Do(torn, new WeldStep(.002f));
        PolygonMesh far = Do(torn, new WeldStep(.02f));

        Assert.Equal(5, near.Points.Length);
        Assert.Equal(4, far.Points.Length);
        Assert.Equal([0, 1, 2, 0, 2, 3], far.Corners.ToArray());
        Assert.Equal(new Vector3(1, 1, 0), far.Points.Span[2]);
    }

    [Theory]
    [InlineData("", 1f)]
    [InlineData(""", "middle": false""", 1f)]
    [InlineData(""", "middle": true""", 1.0015f)]
    public void AWeld_BringsPointsToTheFirst_OrToTheMiddleOfTheirPlaces(string key, float x)
    {
        // Three points beside each other, two of them on one place, which counts once.
        PolygonMesh torn = Of(
            [
                new(0, 0, 0),
                new(1, 0, 0),
                new(0, 1, 0),
                new(1.003f, 0, 0),
                new(2, 0, 0),
                new(1, 1, 0),
                new(1.003f, 0, 0),
                new(1, -1, 0),
                new(2, -1, 0),
            ],
            [0, 1, 2],
            [3, 4, 5],
            [6, 7, 8]
        );
        PolygonStep step = Read($$"""{{Triangle}}, "steps": [{ "do": "weld", "share": 0.005{{key}} }]""").Steps[0];

        PolygonMesh welded = Do(torn, step);

        Assert.Equal(7, welded.Points.Length);
        Assert.Equal(new Vector3(x, 0, 0), welded.Points.Span[1]);
        Assert.Equal(step, PolygonMeshFile.Read(Write(new PolygonMeshFile(torn, [step]))).Steps[0]);
    }

    [Fact]
    public void ToTheMiddle_VeryManyPointsOnOneSpot_AreWeldedAtOnce()
    {
        // With each place looked for among all the others these would be some ten thousand million comparisons.
        const int Count = 150_000;
        Vector3[] points =
        [
            new(0, 0, 0),
            new(1, 0, 0),
            new(0, 1, 0),
            .. Enumerable.Range(0, Count).Select(i => new Vector3(1 + (i * 1e-7f), i * 1e-7f, 0)),
        ];
        var clock = System.Diagnostics.Stopwatch.StartNew();

        PolygonMesh welded = new WeldStep(.05f) { Middle = true }.Run(Of(points, [0, 1, 2]));

        Assert.Equal(3, welded.Points.Length);
        Assert.Equal(1.0075f, welded.Points.Span[1].X, 1e-3f);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"{clock.Elapsed}");
    }

    [Fact]
    public void AWeld_KeepsTheSeamsOfTheUvs_UnlessItIsBare()
    {
        PolygonMesh torn = With(
            Of([new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 0, 0), new(1, 1, 0), new(0, 1, 0)], [0, 1, 2], [3, 4, 5]),
            new(0, 0),
            new(.4f, 0),
            new(.4f, 1),
            new(.6f, 0),
            new(1, 1),
            new(.6f, 1)
        );

        PolygonMesh welded = Do(torn, new WeldStep(0));
        PolygonMesh bare = Do(torn, new WeldStep(0, Bare: true));

        Assert.Equal(4, welded.Points.Length);
        Assert.Equal(torn.Uvs[0].Values.ToArray(), welded.Uvs[0].Values.ToArray());
        Assert.Equal(4, bare.Points.Length);
        Assert.Empty(bare.Uvs);
        Assert.Equal(new PolygonMaterial("mesh", new Vector3(.8f)), Assert.Single(bare.Materials));

        PolygonMesh leaf = Do(Read(Leaf).Mesh, new WeldStep(0, Bare: true));
        Assert.Empty(leaf.Colours);
        Assert.Equal(0, leaf.Normals.Length);
        Assert.Equal("socket.a", leaf.Nodes[0].Name);
    }

    [Fact]
    public void AWeld_TakesDoublesAndFacesThatFellTogether()
    {
        // A square with a needle of a corner, the same square again the other way round, and a triangle that is a dot.
        PolygonMesh mesh = Of(
            [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0), new(0, .0001f, 0), new(1.0001f, 0, 0), new(1, .0001f, 0)],
            [0, 1, 2, 3, 4],
            [3, 2, 1, 0],
            [1, 5, 6]
        );

        PolygonMesh welded = Do(mesh, new WeldStep(.001f));

        Assert.Equal([4], welded.Sizes.ToArray());
        Assert.Equal([0, 1, 2, 3], welded.Corners.ToArray());
        Assert.Equal(4, welded.Points.Length);
    }

    [Fact]
    public void AFaceThatTouchesItselfAfterAWeld_IsCutIntoTriangles()
    {
        // An hourglass: its two waist points become one.
        PolygonMesh glass = Of(
            [new(0, 0, 0), new(1, 0, 0), new(.501f, 1, 0), new(1, 2, 0), new(0, 2, 0), new(.499f, 1, 0)],
            [0, 1, 2, 3, 4, 5]
        );

        PolygonMesh welded = Do(glass, new WeldStep(.01f));

        Assert.All(welded.Sizes.ToArray(), size => Assert.Equal(3, size));
        for (int i = 0; i < welded.Corners.Length; i += 3)
            Assert.Equal(3, welded.Corners.ToArray()[i..(i + 3)].Distinct().Count());
        Assert.Equal(2, AreaOf(welded), .02);
    }

    [Fact]
    public void AFaceOfVeryManyCorners_IsWeldedAtOnce()
    {
        const int Count = 300_000;
        Vector3[] ring =
        [
            .. Enumerable
                .Range(0, Count)
                .Select(i => 1000 * new Vector3(MathF.Cos(i * MathF.Tau / Count), MathF.Sin(i * MathF.Tau / Count), 0)),
        ];

        PolygonMesh welded = Do(Of(ring, [.. Enumerable.Range(0, Count)]), new WeldStep(0));

        Assert.InRange(welded.TriangleCount, Count / 2, Count - 2);
    }

    [Fact]
    public void AfterAWeld_NoTwoPointsLieWithinItsReach()
    {
        var dice = new Random(3);
        Vector3[] points =
        [
            .. Enumerable.Range(0, 3000).Select(_ => new Vector3(dice.NextSingle(), dice.NextSingle(), dice.NextSingle())),
        ];
        int[][] faces = [.. Enumerable.Range(0, 1000).Select(i => new[] { i * 3, (i * 3) + 1, (i * 3) + 2 })];

        PolygonMesh welded = Do(Of(points, faces), new WeldStep(.05f));

        float reach = .05f * (points.Max(p => p.X) - points.Min(p => p.X));
        Vector3[] left = welded.Points.ToArray();
        for (int i = 0; i < left.Length; i++)
        for (int k = 0; k < i; k++)
            Assert.True(Vector3.Distance(left[i], left[k]) > reach * .99f);
    }

    [Fact]
    public void ShadingAMeshWithoutColours_NamesTheStep()
    {
        var work = new PolygonWork(Cube().With(colours: []));
        work.Do(new TurnStep(90));

        var error = Assert.Throws<MalformedFileException>(() => work.Do(new ShadeStep(4, 1, 0)));

        Assert.StartsWith("steps[1]: shade: ", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WhatIsKept_StaysAsItWas()
    {
        var work = new PolygonWork(Cube(), new PolygonLimits { MaxKept = 1 });

        work.Do(new KeepStep("before"));
        work.Do(new PlaceStep(1));

        Assert.Equal(-1, work.Kept["before"].Points.Span[0].Z);
        Assert.Equal(0, work.Mesh.Points.Span[0].Z);
        Assert.Throws<ModelLimitExceededException>(() => work.Do(new KeepStep("again")));
        Assert.Throws<OperationCanceledException>(() => work.Do(new TurnStep(1), new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Measures_CountEdgesAndWhatFacesInwards()
    {
        PolygonMesh cube = Cube();
        PolygonMesh inner = Scaled(cube, .5f);
        PolygonMesh back = Reversed(cube);

        Assert.Equal(new PolygonMeasures(12, 0, 0), PolygonMeasures.Of(cube));
        Assert.Equal(new PolygonMeasures(12, 0, 1), PolygonMeasures.Of(back));
        // A cube inside another faces a way it cannot be seen from; its own ray leaves through the outer one.
        PolygonMeasures nested = PolygonMeasures.Of(Together(cube, inner));
        Assert.Equal(24, nested.Edges);
        Assert.Equal(0.2, nested.Inward, 1e-6);
        Assert.Equal(new PolygonMeasures(12, 8, 0), PolygonMeasures.Of(Grid(2, 2)));
        Assert.Throws<OperationCanceledException>(() => PolygonMeasures.Of(cube, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void FarFromTheOrigin_AMeshIsMeasuredAndMendedAsNearIt()
    {
        PolygonMesh near = Triangled(Scaled(Together(Cube(), Scaled(Cube(), 0.5f)), 0.01f));
        PolygonMesh far = Scaled(near, 1, new Vector3(1000, -1000, 1000));

        Assert.Equal(0, PolygonMeasures.Of(Scaled(Cube(), 0.01f, new Vector3(1000))).Inward);
        Assert.Equal(PolygonMeasures.Of(near).Inward, PolygonMeasures.Of(far).Inward, 1e-3);
        var mend = new MendStep(1e-6f, 32, 0);
        Assert.Equal(Do(near, mend).TriangleCount, Do(far, mend).TriangleCount);
    }

    [Fact]
    public void ARayThroughMoreFacesThanAreCounted_SaysNothing()
    {
        // Seventy cubes in each other: the ray of the innermost goes through 69 faces.
        const int Count = 70;
        PolygonMesh nested = Together([.. Enumerable.Range(0, Count).Select(i => Scaled(Cube(), 1 + (i * 0.1f)))]);
        double[] areas = [.. Enumerable.Range(0, Count).Select(i => Math.Pow(1 + (i * 0.1), 2))];
        double turned = areas
            .Where((_, i) => Count - 1 - i is int hits && hits <= PolygonMeasures.MostHits && hits % 2 == 1)
            .Sum();

        Assert.Equal(turned / areas.Sum(), PolygonMeasures.Of(nested).Inward, 1e-6);
    }

    [Fact]
    public void EachMeshOfAFile_IsMeasuredByItself_ThenByArea()
    {
        Model Nested(params ModelNode[] nodes) =>
            new()
            {
                Nodes = nodes,
                SceneRoots = [.. Enumerable.Range(0, nodes.Length)],
                Meshes = [Cube().ToModel().Meshes[0], Reversed(Cube()).ToModel().Meshes[0]],
            };
        var outer = new ModelNode { Mesh = 0 };
        var inside = new ModelNode { Mesh = 0, LocalTransform = Matrix4x4.CreateScale(.5f) };
        var turnedIn = new ModelNode { Mesh = 1, LocalTransform = Matrix4x4.CreateScale(.5f) };

        PolygonMesh both = PolygonModel.Open(Nested(outer, inside));

        Assert.Equal(0, PolygonMeasures.Of(both).Inward);
        Assert.Equal(.2, PolygonMeasures.Of(PolygonModel.Open(Nested(outer, turnedIn))).Inward, 1e-6);
        Assert.Equal(0, PolygonMeasures.Of(Do(both, new TurnStep(20), new PlaceStep(1))).Inward);
    }

    [Fact]
    public void AMeshFile_OpensTheModelBesideIt()
    {
        using var folder = new TemporaryFolder();
        folder.Write("cube.glb", Glb(Cube().ToModel()));
        folder.Write(
            "cube.json",
            """{ "version": 1, "model": "cube.glb", "steps": [{ "do": "turn", "degrees": 90 }, { "do": "keep", "as": "a" }, { "do": "weld", "share": 0.001, "bare": true }, { "do": "place", "height": 3 }] }"""
        );

        PolygonMeshFile file = PolygonMeshFile.Read(folder.Path("cube.json"));

        Assert.Equal("cube", file.Mesh.Name);
        Assert.Equal(12, file.Mesh.TriangleCount);
        Assert.Equal([new TurnStep(90), new KeepStep("a"), new WeldStep(.001f, Bare: true), new PlaceStep(3)], file.Steps);
        Assert.Equal([folder.Path("cube.glb")], file.FilesRead);
        PolygonMeshFile again = PolygonMeshFile.Read(Write(file));
        Assert.Equal(file.Steps, again.Steps);
        Assert.Equal(file.Mesh.Points.ToArray(), again.Mesh.Points.ToArray());
    }

    [Theory]
    [InlineData(""" "model": "none.glb" """, "model: none.glb")]
    [InlineData(""" "model": "broken.glb" """, "model: broken.glb")]
    [InlineData(""" "model": "words.txt" """, "model: words.txt")]
    [InlineData(""" "model": 3 """, "model: ")]
    [InlineData(""" "model": "cube.glb", "points": [0,0,0, 1,0,0, 1,1,0] """, "points: ")]
    [InlineData(""" "model": "cube.glb", "steps": [{ "do": "turn" }] """, "steps[0]: 'degrees'")]
    [InlineData(""" "model": "cube.glb", "steps": [{ "do": "turn", "degrees": 400 }] """, "steps[0].degrees: ")]
    [InlineData(""" "model": "cube.glb", "steps": [{ "do": "weld", "share": 0.5 }] """, "steps[0].share: ")]
    [InlineData(""" "model": "cube.glb", "steps": [{ "do": "weld", "share": 1e-9 }] """, "steps[0].share: ")]
    [InlineData(""" "model": "cube.glb", "steps": [{ "do": "place", "height": 0 }] """, "steps[0].height: ")]
    [InlineData(
        """ "model": "cube.glb", "steps": [{ "do": "keep", "as": "a" }, { "do": "keep", "as": "a" }] """,
        "steps[1].as: "
    )]
    [InlineData(
        """ "model": "cube.glb", "steps": [{ "do": "weld", "bare": true }, { "do": "soften", "clamp": ["UVMap"] }] """,
        "steps[1].clamp"
    )]
    [InlineData(
        """ "model": "cube.glb", "steps": [{ "do": "weld", "bare": true }, { "do": "shade", "distance": 1 }] """,
        "steps[1]: "
    )]
    public void WhatIsWrong_IsRefusedAtItsPlace(string members, string start)
    {
        using var folder = new TemporaryFolder();
        folder.Write("cube.glb", Glb(With(Cube(), new Vector2[24]).ToModel()));
        folder.Write("broken.glb", Glb(Cube().ToModel())[..200]);
        folder.Write("words.txt", "not a model");
        folder.Write("mesh.json", $$"""{ "version": 1, {{members}} }""");

        FileFormatException refused = Assert.ThrowsAny<FileFormatException>(() => PolygonMeshFile.Read(folder.Path("mesh.json")));

        Assert.StartsWith(start, refused.Message);
    }

    [Fact]
    public void EveryFileOfAModel_IsNamed_AndWhatIsMissingIsTold()
    {
        using var folder = new TemporaryFolder();
        folder.Write("cube.gltf", Gltf);
        folder.Write("cube.bin", Bin);
        folder.Write("cube.json", """{ "version": 1, "model": "cube.gltf" }""");

        PolygonMeshFile without = PolygonMeshFile.Read(folder.Path("cube.json"));
        folder.Write("oak.png", SurfaceBakeTests.Picture(1, 2, 3));
        PolygonMeshFile whole = PolygonMeshFile.Read(folder.Path("cube.json"));

        Assert.Equal([folder.Path("cube.gltf"), folder.Path("cube.bin")], without.FilesRead);
        Assert.Contains("oak.png", Assert.Single(without.Notes), StringComparison.Ordinal);
        Assert.Equal(folder.Path("cube.gltf"), whole.FilesRead[0]);
        Assert.Equal([folder.Path("cube.bin"), folder.Path("oak.png")], whole.FilesRead.Skip(1).Distinct().Order());
        Assert.Empty(whole.Notes);
        Assert.NotNull(whole.Mesh.Materials[0].ColourPicture);

        // A name that no file can have is one that is missing, too.
        folder.Write("cube.gltf", Gltf.Replace("oak.png", "o%00ak.png", StringComparison.Ordinal));
        Assert.Single(PolygonMeshFile.Read(folder.Path("cube.json")).Notes);
    }

    [Theory]
    [InlineData("//host/share/cube.glb")]
    [InlineData(@"\\host\share\cube.glb")]
    [InlineData(@"\\?\C:\cube.glb")]
    [InlineData("//./pipe/cube")]
    [InlineData(@"\??\C:\cube.glb")]
    public void APathOfTheNetworkOrOfADevice_IsRefused_BeforeItIsAsked(string path)
    {
        using var folder = new TemporaryFolder();
        folder.Write("mesh.json", $$"""{ "version": 1, "model": "{{path.Replace("\\", "\\\\", StringComparison.Ordinal)}}" }""");

        string said = Assert.Throws<MalformedFileException>(() => PolygonMeshFile.Read(folder.Path("mesh.json"))).Message;

        Assert.StartsWith("model: a model on this computer is expected here", said, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutAFolder_AModelIsRefused()
    {
        MalformedFileException refused = Assert.Throws<MalformedFileException>(() =>
            Read(""" "version": 1, "model": "cube.glb" """)
        );

        Assert.StartsWith("model: ", refused.Message);
    }

    internal static PolygonMesh Do(PolygonMesh mesh, params PolygonStep[] steps)
    {
        var work = new PolygonWork(mesh);
        foreach (PolygonStep step in steps)
            work.Do(step);
        return work.Mesh;
    }

    /// <summary>One triangle with a buffer and a picture beside it.</summary>
    private const string Gltf = """
        { "asset": { "version": "2.0" }, "scene": 0, "scenes": [{ "nodes": [0] }], "nodes": [{ "mesh": 0 }],
          "meshes": [{ "primitives": [{ "attributes": { "POSITION": 0, "TEXCOORD_0": 1 }, "indices": 2, "material": 0 }] }],
          "accessors": [{ "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3", "min": [0, 0, 0], "max": [1, 1, 0] },
            { "bufferView": 1, "componentType": 5126, "count": 3, "type": "VEC2" },
            { "bufferView": 2, "componentType": 5123, "count": 3, "type": "SCALAR" }],
          "bufferViews": [{ "buffer": 0, "byteLength": 36 }, { "buffer": 0, "byteOffset": 36, "byteLength": 24 },
            { "buffer": 0, "byteOffset": 60, "byteLength": 6 }],
          "buffers": [{ "uri": "cube.bin", "byteLength": 66 }], "images": [{ "uri": "oak.png" }], "textures": [{ "source": 0 }],
          "materials": [{ "name": "oak", "pbrMetallicRoughness": { "baseColorTexture": { "index": 0 } } }] }
        """;

    private static byte[] Bin =>
        [
            .. new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 1 }.SelectMany(BitConverter.GetBytes),
            .. new ushort[] { 0, 1, 2 }.SelectMany(BitConverter.GetBytes),
        ];

    private static byte[] Glb(Model model)
    {
        using var stream = new MemoryStream();
        GlbWriter.Write(model, stream);
        return stream.ToArray();
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"{expected} expected, {actual} is there");

    private sealed class TemporaryFolder : IDisposable
    {
        private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("polygon-work-");

        public string Path(string name) => System.IO.Path.Combine(_folder.FullName, name);

        public void Write(string name, byte[] bytes) => File.WriteAllBytes(Path(name), bytes);

        public void Write(string name, string text) => Write(name, Encoding.UTF8.GetBytes(text));

        public void Dispose() => _folder.Delete(recursive: true);
    }
}
