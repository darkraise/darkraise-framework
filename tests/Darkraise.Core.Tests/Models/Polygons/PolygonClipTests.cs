using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.FbxRecord;
using static Darkraise.Tests.Models.FbxTestFiles;
using static Darkraise.Tests.Models.Polygons.ClipFigure;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Clips of a model that come along when it is opened as a mesh.</summary>
public sealed class PolygonClipTests
{
    // A hundredth of a millimetre: what single precision leaves over a chain of nodes in centimetres.
    private const double Near = 1e-5;

    [Fact]
    public void EveryBone_StandsInEveryFrame_WhereTheModelHasIt()
    {
        Model model = Model(Step());

        PolygonMesh mesh = Open(model, "*");

        PolygonClip clip = Assert.Single(mesh.Clips);
        Assert.Equal(("step", 24.0, 13, 0.5), (clip.Name, clip.Rate, clip.Frames, clip.Seconds));
        Assert.InRange(Off(mesh, 0, model, 0), 0, Near);
        mesh.Check();
    }

    [Fact]
    public void ABoneWithoutAKey_HasNoMotion_AndGoesAlong()
    {
        PolygonMesh mesh = Open(Model(Step()), "step");

        Assert.Equal(["hip", "knee"], mesh.Clips[0].Motions.Select(motion => mesh.Skin!.Bones[motion.Bone].Name));
        Assert.All(mesh.Clips[0].Motions, motion => Assert.True(motion.Scales.IsEmpty));
    }

    [Fact]
    public void AGlb_GivesTheSameClip()
    {
        Model model = ThroughGlb(Model(Step()));

        PolygonMesh mesh = Open(model, "*");

        Assert.Equal((24.0, 13), (mesh.Clips[0].Rate, mesh.Clips[0].Frames));
        Assert.InRange(Off(mesh, 0, model, 0), 0, Near);
    }

    [Fact]
    public void AnFbx_GivesItsClip_WithTheRateItSays_AndHeldKeysInTheirFrames()
    {
        double[] seconds = [0, 1 / 25.0, 2 / 25.0, 5 / 25.0];
        byte[] file = Scene(
            [
                FbxTestFiles.Model(1, "Body"),
                Mesh(2, "Body", QuadVertices, [0, 1, 2, ~3]),
                FbxTestFiles.Model(3, "Hip", "LimbNode", Vector("Lcl Rotation", 10, 20, 30)),
                FbxTestFiles.Model(4, "Knee", "LimbNode", Vector("Lcl Translation", 0, 1, 0)),
                new FbxRecord("Deformer", 10L, "Skin\0\u0001Deformer", "Skin"),
                Cluster(11, [0, 1], [1, 1], TranslationMatrix(0, 0, 0), TranslationMatrix(0, 0, 0)),
                Cluster(12, [2, 3], [1, 1], TranslationMatrix(0, -1, 0), TranslationMatrix(0, 1, 0)),
                Stack(100, "Rig|Go"),
                AnimationLayer(101, "Base"),
                CurveNode(102, "R", 0, 0, 0),
                Curve(103, seconds, [0, 30, 50, 120], [0x4, 0x4, 0x4, 0x4], new float[16]),
                CurveNode(104, "T", 0, 1, 0),
                Curve(105, seconds, [1, 2, 3, 4], [0x2, 0x2, 0x2, 0x2], new float[16]),
            ],
            [
                (1, 0, null),
                (2, 1, null),
                (3, 0, null),
                (4, 3, null),
                (10, 2, null),
                (11, 10, null),
                (12, 10, null),
                (3, 11, null),
                (4, 12, null),
                (101, 100, null),
                (102, 101, null),
                (102, 3, "Lcl Rotation"),
                (103, 102, "d|X"),
                (104, 101, null),
                (104, 4, "Lcl Translation"),
                (105, 104, "d|Y"),
            ],
            Properties70(Number("UnitScaleFactor", 100), Integer("TimeMode", 10))
        );
        Model model = FbxReaderTests.Read(file);

        PolygonMesh mesh = Open(model, "Rig|Go");

        PolygonClip clip = Assert.Single(mesh.Clips);
        Assert.Equal((25.0, 6), (clip.Rate, clip.Frames));
        Assert.InRange(Off(mesh, 0, model, 0), 0, Near);
        // The knee is held: a frame shows its own key, and not the one before.
        var frames = new ClipFrames(mesh.Skin!, clip);
        Assert.Equal([1, 2, 3, 3, 3, 4], Enumerable.Range(0, 6).Select(frame => (int)Math.Round(KneeAt(frame))));

        double KneeAt(int frame)
        {
            frames.Take(frame);
            return (frames.Places[1] - frames.Places[0]).Length();
        }
    }

    [Fact]
    public void AClipThatStartsLate_BeginsWithItsFirstKey()
    {
        Model model = Model(Step(late: 0.4f));

        PolygonMesh mesh = Open(model, "*");

        Assert.Equal(13, mesh.Clips[0].Frames);
        Assert.InRange(Off(mesh, 0, model, 0, from: 0.4f), 0, Near);
    }

    [Fact]
    public void StepsAndSplines_AreTakenAsTheyPlay()
    {
        float[] times = [0, 0.1f, 0.4f];
        float[] turns =
        [
            .. new[] { 0f, 70, 20 }.SelectMany(degrees =>
            {
                Quaternion q = Turned(degrees, 0, 0);
                return new[] { 0, 0, 0, 0, q.X, q.Y, q.Z, q.W, 1f, 0, 0, 0 };
            }),
        ];
        Model model = Model(
            new ModelAnimation
            {
                Name = "mixed",
                Channels =
                [
                    Places(Hip, times, t => new(10 * t, 0, 90), kind: AnimationInterpolation.Step),
                    new AnimationChannel
                    {
                        Node = Knee,
                        Path = AnimationPath.Rotation,
                        Interpolation = AnimationInterpolation.CubicSpline,
                        Times = times,
                        Values = turns,
                    },
                ],
            }
        );

        PolygonMesh mesh = Open(model, "*");

        Assert.Equal((30.0, 13), (mesh.Clips[0].Rate, mesh.Clips[0].Frames));
        Assert.InRange(Off(mesh, 0, model, 0), 0, Near);
    }

    [Fact]
    public void ANodeAboveTheBones_MovesTheFirstOfThem()
    {
        float[] times = [0, 0.5f, 1];
        Model model = Model(
            new ModelAnimation
            {
                Name = "round",
                Channels = [Turns(Rig, times, t => Turned(-90, 0, 100 * t)), Places(Rig, times, t => new(t, 0, 0))],
            }
        );

        PolygonMesh mesh = Open(model, "*");

        Assert.Equal("hip", mesh.Skin!.Bones[Assert.Single(mesh.Clips[0].Motions).Bone].Name);
        Assert.InRange(Off(mesh, 0, model, 0), 0, Near);
    }

    [Fact]
    public void ABoneThatGrows_HasSizes_AndWhatHangsOnItGrowsToo()
    {
        Model model = Model(
            new ModelAnimation
            {
                Name = "grow",
                Channels = [Places(Knee, [0, 1], t => new(1 + t, 1 + t, 1 + t), AnimationPath.Scale)],
            }
        );

        PolygonMesh mesh = Open(model, "*");

        PolygonMotion knee = Assert.Single(mesh.Clips[0].Motions);
        Assert.Equal(2, knee.Scales.Span[^1].X, 1e-4f);
        Assert.InRange(Off(mesh, 0, model, 0), 0, Near);
    }

    [Fact]
    public void WithoutTheWish_NoClipComesAlong() => Assert.Empty(Open(Model(Step())).Clips);

    [Fact]
    public void ClipsAreChosenByName_AndTwoOfOneNameAreToldApart()
    {
        Model model = Model(Step(), Step(null), Step(), Step("other"));

        Assert.Equal(["step", "clip", "step.1", "other"], Open(model, "*").Clips.Select(clip => clip.Name));
        Assert.Equal(["step.1", "other"], Open(model, "other", "step.1").Clips.Select(clip => clip.Name));
    }

    [Fact]
    public void AnUnknownClip_IsRefusedWithTheNamesThereAre()
    {
        var error = Assert.Throws<MalformedFileException>(() => Open(Model(Step(), Step("wave")), "wav"));

        Assert.Contains("'wave'", error.Message);
        Assert.Contains("step", error.Message);
    }

    [Fact]
    public void ClipsWithoutBones_AreRefused()
    {
        Model model = Model(Step());
        var stiff = new Model
        {
            Nodes = [new ModelNode { Name = "leg", Mesh = 0 }],
            SceneRoots = [0],
            Meshes = model.Meshes,
            Animations = [new ModelAnimation { Name = "turn", Channels = [Turns(0, [0, 1], t => Turned(t, 0, 0))] }],
        };

        Assert.Contains("no bones", Assert.Throws<MalformedFileException>(() => Open(stiff, "*")).Message);
    }

    [Theory]
    [InlineData(1, 36_000, 4_000_000, "2 clips")]
    [InlineData(64, 12, 4_000_000, "13 frames")]
    [InlineData(64, 36_000, 51, "52 turns")]
    public void Limits_HoldBeforeMemoryIsTaken(int clips, int frames, int boneFrames, string said)
    {
        var limits = new PolygonLimits
        {
            MaxClips = clips,
            MaxFrames = frames,
            MaxBoneFrames = boneFrames,
        };

        var error = Assert.Throws<ModelLimitExceededException>(() =>
            PolygonModel.Open(Model(Step(), Step("b")), "leg", limits, new PolygonModelOptions { Clips = ["*"] })
        );

        Assert.Contains(said, error.Message);
    }

    [Fact]
    public void AKeyFarAway_IsRefused_AndTakesNoMemory()
    {
        Model model = Model(new ModelAnimation { Name = "long", Channels = [Places(Hip, [0, 1e30f], _ => default)] });

        Assert.Throws<ModelLimitExceededException>(() => Open(model, "*"));
    }

    [Fact]
    public void APlaceThatIsNone_IsRefusedByBoneAndFrame()
    {
        Model model = Model(
            new ModelAnimation
            {
                Name = "lost",
                Channels = [Places(Hip, [0, 1 / 30f, 2 / 30f], t => new(t > 0.05f ? float.NaN : 0, 0, 0))],
            }
        );

        string said = Assert.Throws<MalformedFileException>(() => Open(model, "*")).Message;

        Assert.Contains("'hip' in frame 2", said);
    }

    [Fact]
    public void AStop_IsHeard_WhileTheClipsAreRead()
    {
        // It comes when the clip's channels are looked through, after the faces.
        using var stop = new CancellationTokenSource();
        ModelAnimation step = Step();
        ModelAnimation stopping = new() { Name = step.Name, Channels = new Stopping<AnimationChannel>(step.Channels, stop) };

        Assert.ThrowsAny<OperationCanceledException>(() =>
            PolygonModel.Open(Model(stopping), "leg", null, new PolygonModelOptions { Clips = ["*"] }, stop.Token)
        );
    }

    [Fact]
    public void AMeshWithClipsThatDoNotFit_IsRefused()
    {
        PolygonMesh mesh = Open(Model(Step()), "*");
        PolygonClip clip = mesh.Clips[0];
        PolygonMotion hip = clip.Motions[0];

        Refused("frames", clip with { Frames = 12 });
        Refused("not there", clip with { Motions = [hip with { Bone = 3 }] });
        Refused("twice", clip with { Motions = [hip, hip] });
        Refused("a second", clip with { Rate = double.NaN });
        Refused("a turn that is none", clip with { Motions = [hip with { Turns = new Quaternion[13] }] });
        Assert.Throws<ArgumentException>(() => mesh.With(clips: [clip, clip]).Check());

        void Refused(string said, PolygonClip wrong) =>
            Assert.Contains(said, Assert.Throws<ArgumentException>(() => mesh.With(clips: [wrong]).Check()).Message);
    }
}
