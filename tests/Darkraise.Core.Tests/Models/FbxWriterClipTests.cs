using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Fbx;
using Darkraise.Models.Polygons;
using Darkraise.Tests.Models.Polygons;

namespace Darkraise.Tests.Models;

/// <summary>Clips of a mesh in an FBX file, read again, and laid out as the files that game engines know.</summary>
public sealed class FbxWriterClipTests
{
    private const long TicksPerSecond = 46_186_158_000;

    // What single precision leaves of angles in degrees, over a chain of three bones.
    private const double Near = 2e-6;

    [Fact]
    public void EveryFrameOfTwoClips_IsReadAsItWas()
    {
        PolygonMesh mesh = ClipFigure.Open(ClipFigure.Model(ClipFigure.Step(), ClipFigure.Step("other", frames: 30)), "*");

        PolygonMesh read = Reread(Write(mesh));

        Assert.Equal([("step", 24.0, 13), ("other", 24.0, 30)], read.Clips.Select(one => (one.Name, one.Rate, one.Frames)));
        Assert.InRange(Off(mesh, 0, read, 0), 0, Near);
        Assert.InRange(Off(mesh, 1, read, 1), 0, Near);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(24)]
    [InlineData(120)]
    [InlineData(12.5)]
    [InlineData(1000)]
    public void TheRate_AndTheSpan_AreReadAsTheyWere(double rate)
    {
        PolygonMesh mesh = Spin(rate, 8, i => Turn(i * 10, 0, 0));

        byte[] file = Write(mesh);

        PolygonClip clip = Assert.Single(Reread(file).Clips);
        Assert.Equal((rate, 8), (clip.Rate, clip.Frames));
        FbxNode stack = Objects(file, "AnimationStack").Single();
        Assert.Equal((long)Math.Round(7 / rate * TicksPerSecond), Setting(stack, "LocalStop"));
        Assert.Equal(Setting(stack, "LocalStop"), Setting(stack, "ReferenceStop"));
    }

    [Fact]
    public void ClipsOfTwoRates_KeepTheirsBoth()
    {
        PolygonMesh mesh = Spin(30, 8, i => Turn(i, 0, 0));
        mesh = mesh.With(clips: [mesh.Clips[0], mesh.Clips[0] with { Name = "slow", Rate = 25 }]);

        Assert.Equal([30.0, 25.0], Reread(Write(mesh)).Clips.Select(clip => clip.Rate));
    }

    [Theory]
    [InlineData("a whole turn about x")]
    [InlineData("a whole turn about y")]
    [InlineData("a whole turn about z")]
    [InlineData("over the pole")]
    [InlineData("at the pole")]
    [InlineData("along an odd axis")]
    public void NoAngleJumps_BetweenTwoFrames(string how)
    {
        Quaternion lean = Turn(20, 0, 35);
        PolygonMesh mesh = Spin(
            30,
            73,
            i =>
                how switch
                {
                    "a whole turn about x" => Turn(i * 10, 0, 0),
                    "a whole turn about y" => Turn(0, i * 10, 0),
                    "a whole turn about z" => Turn(0, 0, i * 10),
                    "over the pole" => Quaternion.CreateFromAxisAngle(Vector3.UnitY, float.DegreesToRadians(54 + i))
                        * Turn(0, 0, 0),
                    "at the pole" => Turn(0, 90, 0) * Turn(i * 5, 0, 0),
                    _ => Quaternion.CreateFromAxisAngle(Vector3.Normalize(new(1, 0, 3)), i * 0.1f) * lean,
                }
        );

        byte[] file = Write(mesh);

        foreach (FbxNode curve in Objects(file, "AnimationCurve"))
        {
            float[] values = (float[])curve.Children.Single(one => one.Name == "KeyValueFloat").Properties[0];
            // Each frame turns by ten degrees at most.
            Assert.All(values.Zip(values.Skip(1)), pair => Assert.InRange(MathF.Abs(pair.Second - pair.First), 0, 30));
        }

        Assert.InRange(Off(mesh, 0, Reread(file), 0), 0, Near);
    }

    [Fact]
    public void ABoneThatGrows_AndWhatHangsOnIt_AreReadAsTheyWere()
    {
        var grow = new ModelAnimation
        {
            Name = "grow",
            Channels =
            [
                ClipFigure.Places(ClipFigure.Hip, [0, 1], t => new(1 + t, 1 + t, 1 + t), AnimationPath.Scale),
                ClipFigure.Turns(ClipFigure.Knee, [0, 1], t => ClipFigure.Turned(50 * t, 0, 0)),
            ],
        };
        PolygonMesh mesh = ClipFigure.Open(ClipFigure.Model(grow), "*");

        Assert.InRange(Off(mesh, 0, Reread(Write(mesh)), 0), 0, 1e-5);
    }

    [Fact]
    public void TheSkeletonAlone_HoldsOneClip_AndNoMesh()
    {
        PolygonMesh mesh = ClipFigure.Open(ClipFigure.Model(ClipFigure.Step(), ClipFigure.Step("other", frames: 30)), "*");
        using var stream = new MemoryStream();

        FbxWriter.WriteClip(mesh, 1, stream);

        byte[] file = stream.ToArray();
        Assert.Empty(Objects(file, "Geometry"));
        Assert.Empty(Objects(file, "Pose"));
        Assert.Empty(Objects(file, "Deformer"));
        Assert.Equal(1 + mesh.Skin!.Bones.Count, Objects(file, "Model").Count());
        Model model = FbxReaderTests.Read(file);
        ModelAnimation clip = Assert.Single(model.Animations);
        Assert.Equal("other", clip.Name);
        Assert.Equal(
            [mesh.Skin.Armature, .. mesh.Skin.Bones.Select(bone => bone.Name)],
            model.Nodes.Select(node => node.Name).Where(name => name is not null)!
        );
        // Every bone stands where the clip of the mesh has it.
        Model whole = FbxReaderTests.Read(Write(mesh));
        Assert.InRange(ClipFigure.Off(ClipFigure.Open(whole, "other"), 0, model, 0), 0, 1e-5);
        Assert.Throws<ArgumentOutOfRangeException>(() => FbxWriter.WriteClip(mesh, 2, Stream.Null));
    }

    [Fact]
    public void AHumanoidsClip_HasASpeckOfSkinAtEachBone_AndMovesAsTheOther()
    {
        PolygonMesh mesh = ClipFigure.Open(ClipFigure.Model(ClipFigure.Step(), ClipFigure.Step("other", frames: 30)), "*");
        using var stream = new MemoryStream();

        FbxWriter.WriteHumanoidClip(mesh, 1, stream);

        byte[] file = stream.ToArray();
        Assert.Single(Objects(file, "Pose"));
        // The skin, and for each bone what of it goes with that bone.
        Assert.Equal(1 + mesh.Skin!.Bones.Count, Objects(file, "Deformer").Count());
        Model model = FbxReaderTests.Read(file);
        Assert.Equal("other", Assert.Single(model.Animations).Name);
        PolygonMesh read = PolygonModel.Open(model);
        Assert.Equal(mesh.Skin.Bones.Count, read.Sizes.Length);
        for (int bone = 0; bone < read.Sizes.Length; bone++)
        {
            Assert.Equal(mesh.Skin.Bones[bone].Name, read.Skin!.Bones[(int)read.Skin.Weights.Span[3 * bone].Joint0].Name);
            Assert.InRange((read.Points.Span[3 * bone] - mesh.Skin.Bones[bone].Place).Length(), 0, 0.01f);
        }

        Model whole = FbxReaderTests.Read(Write(mesh));
        Assert.InRange(ClipFigure.Off(ClipFigure.Open(whole, "other"), 0, model, 0), 0, 1e-5);
        Assert.Throws<ArgumentOutOfRangeException>(() => FbxWriter.WriteHumanoidClip(mesh, 2, Stream.Null));
    }

    [Fact]
    public void ATake_IsLaidOutAsInTheFilesThatEnginesKnow()
    {
        PolygonMesh mesh = ClipFigure.Open(ClipFigure.Model(ClipFigure.Step()), "*");

        FbxNode[] file = Records(Write(mesh));

        int nodes = 1 + mesh.Skin!.Bones.Count;
        FbxNode[] objects = file.Single(one => one.Name == "Objects").Children;
        Dictionary<string, int> counts = file.Single(one => one.Name == "Definitions")
            .Children.Where(one => one.Name == "ObjectType")
            .ToDictionary(one => (string)one.Properties[0], one => (int)one.Children[0].Properties[0]);
        foreach (
            (string kind, int count) in new[]
            {
                ("AnimationStack", 1),
                ("AnimationLayer", 1),
                ("AnimationCurveNode", 3 * nodes),
                ("AnimationCurve", 9 * nodes),
            }
        )
        {
            Assert.Equal(count, objects.Count(one => one.Name == kind));
            Assert.Equal(count, counts[kind]);
        }

        // A number is that of one record alone, and each record belongs to something.
        long[] ids = [.. objects.Select(one => (long)one.Properties[0])];
        Assert.Equal(ids.Length, ids.Distinct().Count());
        HashSet<long> children =
        [
            .. file.Single(one => one.Name == "Connections").Children.Select(one => (long)one.Properties[1]),
        ];
        Assert.All(
            objects.Where(one => one.Name is "AnimationCurveNode" or "AnimationCurve" or "AnimationLayer"),
            one => Assert.Contains((long)one.Properties[0], children)
        );
        FbxNode curve = objects.First(one => one.Name == "AnimationCurve");
        Assert.Equal(
            ["Default", "KeyVer", "KeyTime", "KeyValueFloat", "KeyAttrFlags", "KeyAttrDataFloat", "KeyAttrRefCount"],
            curve.Children.Select(one => one.Name)
        );
        Assert.Equal(13, ((long[])curve.Children[2].Properties[0]).Length);
        Assert.Equal(TicksPerSecond / 24.0, ((long[])curve.Children[2].Properties[0])[1], 0.5);
        FbxNode take = file.Single(one => one.Name == "Takes").Children.Single(one => one.Name == "Take");
        Assert.Equal("step", take.Properties[0]);
    }

    [Fact]
    public void ALayer_HasABlock_ThoughNothingIsInIt()
    {
        byte[] file = Write(Spin(30, 8, i => Turn(i, 0, 0)));

        // The record of the layer is the last of this name: before it come where it ends, how many properties, their size.
        int name = file.AsSpan().LastIndexOf((byte[])[14, .. "AnimationLayer"u8, (byte)'L']);
        int end = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(name - 12));
        int properties = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(name - 4));

        Assert.Equal(13, end - (name + 15 + properties));
        Assert.Equal(new byte[13], file[(end - 13)..end]);
    }

    [Fact]
    public void TheSameMesh_GivesTheSameBytes_AndWithoutClipsThoseOfAMeshThatNeverHadAny()
    {
        PolygonMesh with = ClipFigure.Open(ClipFigure.Model(ClipFigure.Step()), "*");
        PolygonMesh without = ClipFigure.Open(ClipFigure.Model(ClipFigure.Step()));

        Assert.Equal(Write(with), Write(with));
        Assert.Equal(Write(without), Write(with.With(clips: [])));
        Assert.DoesNotContain("TimeMode", System.Text.Encoding.ASCII.GetString(Write(without)));
    }

    [Fact]
    public void MoreKeysThanFitIntoMemory_AreRefused_ThoughNoBoneMoves()
    {
        PolygonMesh mesh = Spin(30, 8, i => Turn(i, 0, 0));
        int most = PolygonLimits.Default.MaxBoneFrames / mesh.Skin!.Bones.Count;
        mesh = mesh.With(clips: [new PolygonClip("still", 30, most + 1, [])]);

        Assert.All(
            (Action[])
                [
                    () => FbxWriter.Write(mesh, Stream.Null),
                    () => FbxWriter.WriteClip(mesh, 0, Stream.Null),
                    () => FbxWriter.WriteHumanoidClip(mesh, 0, Stream.Null),
                ],
            write =>
                Assert.StartsWith(
                    "an FBX file holds a key for each bone in each frame",
                    Assert.Throws<ModelLimitExceededException>(write).Message,
                    StringComparison.Ordinal
                )
        );
    }

    [Fact]
    public void AStop_IsHeard()
    {
        PolygonMesh mesh = ClipFigure.Open(ClipFigure.Model(ClipFigure.Step()), "*");
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => FbxWriter.WriteClip(mesh, 0, Stream.Null, stop.Token));
    }

    /// <summary>The leg with a clip that turns its knee alone, each frame as given.</summary>
    private static PolygonMesh Spin(double rate, int frames, Func<int, Quaternion> turn)
    {
        PolygonMesh leg = ClipFigure.Open(ClipFigure.Model(ClipFigure.Step()));
        PolygonSkin skin = leg.Skin!;
        int hip = 0;
        int knee = skin.Bones.ToList().FindIndex(bone => bone.Name == "knee");
        Quaternion above = skin.Bones[hip].Turn;
        return leg.With(
            clips:
            [
                new PolygonClip(
                    "spin",
                    rate,
                    frames,
                    [
                        new PolygonMotion(
                            knee,
                            Enumerable.Range(0, frames).Select(i => Quaternion.Normalize(above * turn(i))).ToArray(),
                            Enumerable.Repeat(skin.Bones[knee].Place, frames).ToArray()
                        ),
                    ]
                ),
            ]
        );
    }

    private static Quaternion Turn(float x, float y, float z) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, float.DegreesToRadians(z))
        * Quaternion.CreateFromAxisAngle(Vector3.UnitY, float.DegreesToRadians(y))
        * Quaternion.CreateFromAxisAngle(Vector3.UnitX, float.DegreesToRadians(x));

    private static byte[] Write(PolygonMesh mesh)
    {
        using var stream = new MemoryStream();
        FbxWriter.Write(mesh, stream);
        return stream.ToArray();
    }

    private static FbxNode[] Records(byte[] file) =>
        FbxParser.Parse(file, new ModelBudget(ModelLimits.Default), CancellationToken.None).Roots;

    private static PolygonMesh Reread(byte[] file) => ClipFigure.Open(FbxReaderTests.Read(file), "*");

    private static IEnumerable<FbxNode> Objects(byte[] file, string kind) =>
        Records(file).Single(one => one.Name == "Objects").Children.Where(one => one.Name == kind);

    private static long Setting(FbxNode node, string name) =>
        (long)
            node
                .Children.Single(one => one.Name == "Properties70")
                .Children.Single(one => (string)one.Properties[0] == name)
                .Properties[4];

    /// <summary>The farthest that a bone, or a place 10 cm beside it, is in any frame from where the other mesh has it.</summary>
    private static double Off(PolygonMesh one, int clip, PolygonMesh other, int same)
    {
        var frames = new ClipFrames(one.Skin!, one.Clips[clip]);
        var again = new ClipFrames(other.Skin!, other.Clips[same]);
        int[] numberOf =
        [
            .. one.Skin!.Bones.Select(bone => other.Skin!.Bones.ToList().FindIndex(another => another.Name == bone.Name)),
        ];
        double farthest = 0;
        for (int frame = 0; frame < one.Clips[clip].Frames; frame++)
        {
            frames.Take(frame);
            again.Take(frame);
            for (int bone = 0; bone < numberOf.Length; bone++)
            {
                foreach (Vector3 beside in (Vector3[])[default, new(0.1f, 0, 0), new(0, 0.1f, 0), new(0, 0, 0.1f)])
                {
                    var at = new Double3(one.Skin.Bones[bone].Place + beside);
                    farthest = Math.Max(farthest, (frames.Moved(bone, at) - again.Moved(numberOf[bone], at)).Length());
                }
            }
        }

        return farthest;
    }
}
