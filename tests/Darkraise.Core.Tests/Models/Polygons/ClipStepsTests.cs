using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.ClipFigure;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>What each step does to the clips of a mesh: it keeps them right, says what is lost, or refuses.</summary>
public sealed class ClipStepsTests
{
    private const double Near = 2e-5;

    private static readonly string[] Refuse = ["pose", "skeleton", "weights"];

    // These make clips or look at them, and have tests of their own.
    private static readonly string[] Make = ["animate", "check", "clip", "ground"];

    // A step that is in no list is one whose clips nobody has looked at.
    private static readonly Dictionary<string, PolygonStep> Keep = new()
    {
        ["soften"] = new SoftenStep(1, []),
        ["evenNormals"] = new EvenNormalsStep(1, []),
        ["shade"] = new ShadeStep(4, 1, 0),
        ["reduce"] = new ReduceStep(2),
        ["split"] = new SplitStep(3, 0),
        ["weld"] = new WeldStep(0),
        ["mend"] = new MendStep(0, 0, 0),
        ["turnOut"] = new TurnOutStep(),
        ["keep"] = new KeepStep("again"),
        ["unwrap"] = new UnwrapStep(64),
        ["bake"] = new BakeStep("source", 8),
        ["cut"] = new CutStep([new PolygonRect(5, 5, 6, 6)]),
        ["mark"] = new MarkStep("m") { Bones = ["hip"] },
        ["smooth"] = new SmoothStep(30, []),
        ["backs"] = new BacksStep(
            0.01f,
            4,
            2,
            [
                [],
            ]
        ),
        // These change the clips with the mesh: the tests below.
        ["turn"] = new TurnStep(0),
        ["place"] = new PlaceStep(1),
        ["bones"] = new BonesStep([], 0, [], [], [], []),
    };

    public static TheoryData<string> Names => [.. Keep.Keys];

    [Fact]
    public void EveryStepThereIs_IsNamedHere() =>
        Assert.Equal(
            PolygonMeshFile.StepNames.Order(StringComparer.Ordinal),
            Keep.Keys.Concat(Refuse).Concat(Make).Order(StringComparer.Ordinal)
        );

    [Theory]
    [MemberData(nameof(Names))]
    public void AStep_KeepsTheClips_AndTheyFitTheMeshStill(string name)
    {
        PolygonMesh leg = Leg();
        var work = new PolygonWork(leg);
        work.Do(new KeepStep("source"));
        // Fewer than 17 faces are no part but a crumb.
        if (name == "split")
            work.Do(new SoftenStep(3, []));

        work.Do(Keep[name]);

        work.Mesh.Check();
        PolygonClip clip = Assert.Single(work.Mesh.Clips);
        Assert.Equal((leg.Clips[0].Name, leg.Clips[0].Frames), (clip.Name, clip.Frames));
        Assert.Empty(work.Notes);
        if (name is not ("turn" or "place" or "bones"))
            Assert.Same(leg.Clips[0], clip);
    }

    [Theory]
    [InlineData("""{ "do": "pose", "turn": { "knee": ["x", 5] } }""")]
    [InlineData("""{ "do": "weights" }""")]
    public void AStepThatChangesWhatClipsStandOn_IsRefused_InTheFileAndAlone(string step)
    {
        using var folder = new TemporaryFolder();
        using (FileStream file = File.Create(folder.Path("leg.glb")))
            Darkraise.Models.Gltf.GlbWriter.Write(Model(Step()), file);
        folder.Write("leg.json", $$"""{ "version": 1, "model": "leg.glb", "clips": ["*"], "steps": [{{step}}] }""");

        string said = Assert.Throws<MalformedFileException>(() => PolygonMeshFile.Read(folder.Path("leg.json"))).Message;

        Assert.StartsWith("steps[0]: the mesh has clips", said);
    }

    [Fact]
    public void ThoseThreeSteps_RefuseAMeshWithClips()
    {
        var front = new PolygonView("front");
        PolygonStep[] steps =
        [
            new PoseStep([], [new PolygonTurn("knee", 'x', 5)]),
            new WeightsStep(),
            new SkeletonStep(front, [KeyValuePair.Create("neck", new Vector2(1, 1))]),
        ];

        Assert.Equal(Refuse.Order(StringComparer.Ordinal), steps.Select(step => step.Name).Order(StringComparer.Ordinal));
        foreach (PolygonStep step in steps)
            Assert.Contains("the mesh has clips", Assert.Throws<MalformedFileException>(() => step.Run(Leg())).Message);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(33)]
    public void ATurn_MovesEveryPosedPointWithTheFigure(double degrees)
    {
        PolygonMesh leg = Leg();
        (double sin, double cos) = Math.SinCos(double.DegreesToRadians(degrees));

        PolygonMesh turned = new TurnStep(degrees).Run(leg);

        Assert.InRange(
            Farthest(leg, turned, at => new Double3((at.X * cos) - (at.Y * sin), (at.X * sin) + (at.Y * cos), at.Z)),
            0,
            Near
        );
    }

    [Fact]
    public void APlace_MovesEveryPosedPointWithTheFigure()
    {
        PolygonMesh leg = Leg();

        PolygonMesh placed = new PlaceStep(3).Run(leg);

        // Whatever the step did to the points at rest: made larger and moved, the same everywhere.
        (Vector3 a, Vector3 b) = (leg.Points.Span[0], leg.Points.Span[^1]);
        (Vector3 c, Vector3 d) = (placed.Points.Span[0], placed.Points.Span[^1]);
        double by = (new Double3(d) - new Double3(c)).Length() / (new Double3(b) - new Double3(a)).Length();
        Double3 to = new Double3(c) - (new Double3(a) * by);
        Assert.InRange(Farthest(leg, placed, at => (at * by) + to), 0, Near * by);
    }

    [Fact]
    public void BonesRenamedHungElsewhereAndAdded_MoveAsBefore()
    {
        PolygonMesh leg = Leg();
        var step = new BonesStep(
            [],
            0,
            [],
            [KeyValuePair.Create("knee", "shin")],
            // The toe has no motion of its own: it went along with the knee, and has to go on doing so.
            [KeyValuePair.Create("toe", "hip")],
            [new PolygonNewBone("ankle", "shin", new Vector3(0, 0, 1), Quaternion.Identity)]
        );
        var work = new PolygonWork(leg);

        work.Do(step);

        Assert.InRange(Farthest(leg, work.Mesh, at => at), 0, Near);
        Assert.Equal(["hip", "shin", "toe"], Moved(work.Mesh));
        Assert.Empty(work.Notes);
    }

    [Fact]
    public void ABoneThatNoClipMovesByItself_GoesUntold()
    {
        PolygonMesh leg = Leg();
        var work = new PolygonWork(leg);

        work.Do(new BonesStep([], 0, ["toe"], [], [], []));

        Assert.Equal(["hip", "knee"], work.Mesh.Skin!.Bones.Select(bone => bone.Name));
        // What went with the toe goes with the knee now, and the toe went along with that.
        Assert.InRange(Farthest(leg, work.Mesh, at => at), 0, Near);
        Assert.Empty(work.Notes);
    }

    [Fact]
    public void ABoneThatAClipMoves_LeavesANote_AndAllElseWhereItWas()
    {
        PolygonMesh leg = Leg();
        // A bone at the end of the chain, moved by the clip: with it goes its motion.
        ModelAnimation step = Step();
        step = new ModelAnimation
        {
            Name = step.Name,
            Channels = [.. step.Channels, Turns(Toe, [0, 0.25f, 0.5f], t => Turned(60 + (90 * t), 0, 0))],
        };
        leg = Open(Model(step), "*");
        var work = new PolygonWork(leg);

        work.Do(new BonesStep([], 0, ["toe"], [], [], []));

        string note = Assert.Single(work.Notes);
        Assert.Contains("'step'", note);
        Assert.Contains("'toe'", note);
        PolygonMesh after = work.Mesh;
        Assert.InRange(Farthest(leg, after, at => at, points: 6), 0, Near);
        // The way that is told is the farthest that a point of the toe is off by now.
        double way = Farthest(leg, after, at => at);
        Assert.True(way > 0.001, $"{way}");
        Assert.Contains($"up to {way.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)[..5]}", note);
    }

    [Fact]
    public void ABoneThatGoesWithoutAPoint_TakesItsMotion_AndLeavesTheOthersWhereTheyWere()
    {
        PolygonMesh leg = Leg();
        JointInfluences[] weights = leg.Skin!.Weights.ToArray();
        // No point goes with the knee, and those of the toe, which hangs on it, go too.
        for (int point = 3; point < 6; point++)
            weights[point] = weights[0];
        leg = leg.With(skin: leg.Skin.With(weights));
        var work = new PolygonWork(leg);

        work.Do(new BonesStep(["knee"], 0, [], [], [], []));

        Assert.Equal(["hip"], Moved(work.Mesh));
        Assert.InRange(Farthest(leg, work.Mesh, at => at, points: 6), 0, Near);
        Assert.Contains("no point", Assert.Single(work.Notes));
    }

    [Fact]
    public void MotionsMadeForBones_AreHeldToTheLimit()
    {
        PolygonMesh leg = Leg();
        var limits = new PolygonLimits { MaxBoneFrames = 30 };

        Assert.Throws<ModelLimitExceededException>(() =>
            new BonesStep([], 0, [], [], [KeyValuePair.Create("toe", "hip")], []).Run(leg, limits)
        );
    }

    [Fact]
    public void APointThatRoundingPutsPastTheLastPlace_GoesBackOntoIt()
    {
        PolygonMesh cube = Polygons.Cube();
        PolygonMesh wide = cube.With(points: Array.ConvertAll(cube.Points.ToArray(), at => at * 1e6f));
        var work = new PolygonWork(wide.With(points: Array.ConvertAll(wide.Points.ToArray(), at => at * 1.0000001f)));

        work.Do(new MarkStep("all") { Materials = ["a"] });

        Assert.All(work.Mesh.Points.ToArray(), at => Assert.Equal(new Vector3(1e6f), Vector3.Abs(at)));
        var far = new PolygonWork(wide.With(points: Array.ConvertAll(wide.Points.ToArray(), at => at * 1.000001f)));
        Assert.Throws<ModelLimitExceededException>(() => far.Do(new MarkStep("all") { Materials = ["a"] }));
    }

    /// <summary>The leg with its clip, dressed for the steps that ask for colours and UVs.</summary>
    private static PolygonMesh Leg()
    {
        PolygonMesh leg = Open(Model(Step()), "*");
        int corners = leg.Corners.Length;
        Vector2[] uvs =
        [
            .. Enumerable.Range(0, corners).Select(i => new Vector2((i % 3 == 1 ? 1 : 0) + (i / 3), i % 3 == 2 ? 1 : 0) / 4),
        ];
        return leg.With(uvs: [new("UVMap", uvs)], colours: [new("Shade", Enumerable.Repeat(Vector4.One, corners).ToArray())]);
    }

    private static IEnumerable<string> Moved(PolygonMesh mesh) =>
        mesh.Clips[0].Motions.Select(motion => mesh.Skin!.Bones[motion.Bone].Name).Order(StringComparer.Ordinal);

    /// <summary>The farthest that a posed point is, in any frame, from where it was before, moved the way given.</summary>
    private static double Farthest(PolygonMesh before, PolygonMesh after, Func<Double3, Double3> to, int? points = null)
    {
        var was = new ClipFrames(before.Skin!, before.Clips[0]);
        var now = new ClipFrames(after.Skin!, after.Clips[0]);
        double farthest = 0;
        for (int frame = 0; frame < before.Clips[0].Frames; frame++)
        {
            was.Take(frame);
            now.Take(frame);
            for (int point = 0; point < (points ?? before.Points.Length); point++)
                farthest = Math.Max(farthest, (to(Posed(before, was, point)) - Posed(after, now, point)).Length());
        }

        return farthest;
    }

    private static Double3 Posed(PolygonMesh mesh, ClipFrames frames, int point)
    {
        Double3 at = default;
        foreach ((int bone, float weight) in PolygonSkin.Of(mesh.Skin!.Weights.Span[point]))
        {
            if (weight > 0)
                at += frames.Moved(bone, new Double3(mesh.Points.Span[point])) * weight;
        }

        return at;
    }
}
