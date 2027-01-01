using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.ClipFigure;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Clips of a mesh as a model has them again, for a GLB file and for whoever plays them.</summary>
public sealed class ClipBackTests
{
    private const double Near = 1e-5;

    [Fact]
    public void ThereAndBack_EveryBoneStandsWhereItStood()
    {
        PolygonMesh mesh = Open(Model(Step(), Step("late", late: 0.4f)), "*");

        Model model = mesh.ToModel();

        Assert.Equal(["step", "late"], model.Animations.Select(clip => clip.Name));
        Assert.All(model.Animations, clip => Assert.Equal((24.0, true), clip.FramesPerSecond()));
        for (int clip = 0; clip < 2; clip++)
            Assert.InRange(Off(mesh, clip, model, clip), 0, Near);
    }

    [Fact]
    public void AGlb_HoldsThem_AndOpensAsTheSameClips()
    {
        PolygonMesh mesh = Open(Model(Step(), Step("other", frames: 5)), "*");

        PolygonMesh again = PolygonModel.Open(
            ThroughGlb(mesh.ToSharedModel()),
            "leg",
            null,
            new PolygonModelOptions { Clips = ["*"] }
        );

        Assert.Equal(mesh.Clips.Select(Shape), again.Clips.Select(Shape));
        foreach ((PolygonClip was, PolygonClip now) in mesh.Clips.Zip(again.Clips))
        {
            foreach ((PolygonMotion one, PolygonMotion same) in was.Motions.Zip(now.Motions))
            {
                for (int frame = 0; frame < was.Frames; frame++)
                {
                    Assert.InRange(Vector3.Distance(one.Places.Span[frame], same.Places.Span[frame]), 0, 1e-5f);
                    Assert.InRange(1 - MathF.Abs(Quaternion.Dot(one.Turns.Span[frame], same.Turns.Span[frame])), -1e-6f, 1e-6f);
                }
            }
        }

        static (string, double, int, string) Shape(PolygonClip clip) =>
            (clip.Name, clip.Rate, clip.Frames, string.Join(',', clip.Motions.Select(motion => motion.Bone)));
    }

    [Fact]
    public void ABoneThatGrows_GrowsThereToo_WithAllThatHangsOnIt()
    {
        var grows = new ModelAnimation
        {
            Name = "grow",
            Channels =
            [
                Places(Hip, [0, 1], t => new(1 + t, 1 + t, 1 + t), AnimationPath.Scale),
                Turns(Knee, [0, 1], t => Turned(-15 - (60 * t), 0, 30)),
                Turns(Toe, [0, 1], t => Turned(60 - (20 * t), 0, 0)),
            ],
        };
        PolygonMesh mesh = Open(Model(grows), "*");

        Model model = mesh.ToModel();

        Assert.InRange(Off(mesh, 0, model, 0), 0, Near);
    }

    [Fact]
    public void AClipInWhichNothingMoves_KeepsItsLength()
    {
        PolygonMesh mesh = Open(Model(Step()));
        mesh = mesh.With(clips: [new PolygonClip("stand", 30, 31, [])]);

        PolygonMesh again = PolygonModel.Open(mesh.ToModel(), "leg", null, new PolygonModelOptions { Clips = ["*"] });

        Assert.Equal((31, 30.0), (again.Clips[0].Frames, again.Clips[0].Rate));
    }

    [Fact]
    public void TurnsNeverTakeTheLongWay_BetweenTwoFrames()
    {
        // A whole turn: whoever reads the four numbers one by one passes both of their signs.
        float[] times = [.. Enumerable.Range(0, 31).Select(frame => frame / 30f)];
        PolygonMesh mesh = Open(
            Model(new ModelAnimation { Name = "round", Channels = [Turns(Hip, times, t => Turned(0, 0, 360 * t))] }),
            "*"
        );

        AnimationChannel turns = mesh.ToModel().Animations[0].Channels.Single(one => one.Path == AnimationPath.Rotation);

        Quaternion[] all = MemoryMarshal.Cast<float, Quaternion>(turns.Values.Span).ToArray();
        Assert.Equal(31, all.Length);
        Assert.All(all.Zip(all.Skip(1)), pair => Assert.True(Quaternion.Dot(pair.First, pair.Second) > 0.99f));
    }

    [Fact]
    public void AMeshWithoutClips_GivesTheSameBytesAsBefore()
    {
        PolygonMesh with = Open(Model(Step()), "*");
        PolygonMesh without = Open(Model(Step()));

        Assert.Empty(without.ToModel().Animations);
        Assert.Equal(Bytes(without), Bytes(with.With(clips: [])));

        static byte[] Bytes(PolygonMesh mesh)
        {
            using var file = new MemoryStream();
            GlbWriter.Write(mesh.ToSharedModel(), file);
            return file.ToArray();
        }
    }

    [Fact]
    public void AStop_IsHeard_WhileTheClipsAreWritten()
    {
        // The mesh is checked first, which looks at each clip once. The stop comes when the first one is written, and the second is
        // not looked at any more.
        PolygonMesh mesh = Open(Model(Step()), "*");
        using var stop = new CancellationTokenSource();
        PolygonClip clip = mesh.Clips[0];
        var first = new Stopping<PolygonMotion>(clip.Motions, stop, 2);
        var second = new Stopping<PolygonMotion>(clip.Motions, stop, 2);
        mesh = mesh.With(clips: [clip with { Motions = first }, clip with { Name = "wave", Motions = second }]);

        Assert.ThrowsAny<OperationCanceledException>(() => mesh.ToModel(stop.Token));
        Assert.Equal(1, second.Looks);
    }

    [Fact]
    public void AFileThatAsksForNoClips_IsTold_AndOneThatAsksGetsThem()
    {
        using var folder = new TemporaryFolder();
        using (FileStream file = File.Create(folder.Path("leg.glb")))
            GlbWriter.Write(Model(Step(), Step("wave")), file);

        PolygonMeshFile silent = Opened("");
        string note = Assert.Single(silent.Notes);
        Assert.Contains("2 clips, 'step', 'wave'", note);
        Assert.Contains("\"clips\": [\"*\"]", note);
        Assert.Empty(silent.Mesh.Clips);
        PolygonMeshFile one = Opened(""", "clips": ["wave"]""");
        Assert.Equal(["wave"], one.Mesh.Clips.Select(clip => clip.Name));
        Assert.Empty(one.Notes);
        Assert.Equal(["step", "wave"], Opened(""", "clips": ["*"]""").Mesh.Clips.Select(clip => clip.Name));
        string said = Assert.Throws<MalformedFileException>(() => Opened(""", "clips": ["step", "wavy"]""")).Message;
        Assert.StartsWith("clips[1]: there is no clip 'wavy'; the nearest is 'wave'", said);

        PolygonMeshFile Opened(string more)
        {
            folder.Write("leg.json", $$"""{ "version": 1, "model": "leg.glb"{{more}} }""");
            return PolygonMeshFile.Read(folder.Path("leg.json"));
        }
    }

    [Fact]
    public void AClipWithoutARate_IsTaken_AndTold()
    {
        ModelAnimation odd = new() { Name = "odd", Channels = [Places(Hip, [0, 0.0137f, 0.5f], t => new(t, 0, 90))] };

        string note = Assert.Single(ModelClips.Notes(Model(odd), ["*"]));

        Assert.Contains("'odd'", note);
        Assert.Contains("30", note);
    }
}
