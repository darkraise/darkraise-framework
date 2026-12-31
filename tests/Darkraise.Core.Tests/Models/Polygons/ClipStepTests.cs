using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Gltf;
using Darkraise.Models.Inspection;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.ClipFigure;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>The step that takes a clip from another file, onto the same skeleton.</summary>
public sealed class ClipStepTests
{
    [Fact]
    public void OntoTheSameSkeleton_EveryFrameIsTheClips_BitForBit()
    {
        PolygonClip there = Open(Model(Step()), "*").Clips[0];

        PolygonClip put = Assert.Single(Put(Source(Model(Step()))).Clips);

        Assert.Equal(("walk", there.Rate, there.Frames), (put.Name, put.Rate, put.Frames));
        Assert.Equal(there.Motions.Count, put.Motions.Count);
        foreach ((PolygonMotion one, PolygonMotion other) in there.Motions.Zip(put.Motions))
        {
            Assert.Equal(one.Bone, other.Bone);
            Assert.Equal(one.Turns.ToArray(), other.Turns.ToArray());
            Assert.Equal(one.Places.ToArray(), other.Places.ToArray());
        }
    }

    [Fact]
    public void WhereTheClipsBonesAreLonger_EveryBoneStillStandsWhereTheClipHasIt()
    {
        Model longer = Longer(Model(Step()), Toe, 3);
        ClipSource source = Source(longer);

        PolygonMesh mesh = Put(source);

        // The toe has no key there, and its bone alone is longer: following the knee here it would end 3 cm short.
        Assert.Contains(mesh.Clips[0].Motions, motion => mesh.Skin!.Bones[motion.Bone].Name == "toe");
        var here = new ClipFrames(mesh.Skin!, mesh.Clips[0]);
        var there = new ClipFrames(source.Skin, source.Clip);
        for (int frame = 0; frame < source.Clip.Frames; frame++)
        {
            here.Take(frame);
            there.Take(frame);
            for (int bone = 0; bone < 3; bone++)
                Assert.InRange((here.Places[bone] - there.Places[bone]).Length(), 0, 1e-6);
        }
    }

    [Fact]
    public void ASkeletonAlone_IsEnoughForAClip()
    {
        Model whole = Model(Step());
        var alone = new Model
        {
            Nodes = [.. whole.Nodes.Select(node => Like(node, isBare: true))],
            SceneRoots = whole.SceneRoots,
            Animations = whole.Animations,
        };

        PolygonMesh mesh = Put(Source(alone));

        Assert.InRange(Off(mesh, 0, whole, 0), 0, 2e-6);
    }

    [Fact]
    public void Bones_SayWhichIsWhich_AndTheMeshsOwnNamesStay()
    {
        Model other = Renamed(Model(Step()), Knee, "Bip Knee");
        var step = new ClipStep(Source(other), "walk", ClipWay.AsItIs) { Bones = [KeyValuePair.Create("knee", "Bip Knee")] };

        PolygonMesh mesh = step.Run(Open(Model()));

        Assert.InRange(Off(mesh, 0, Model(Step()), 0), 0, 2e-6);
        string said = Refused(step with { Bones = [KeyValuePair.Create("knee", "Bip Kne")] });
        Assert.Contains("no bone 'Bip Kne'; the nearest is 'Bip Knee'", said);
        Assert.Contains("the mesh has no bone 'kne'", Refused(step with { Bones = [KeyValuePair.Create("kne", "Bip Knee")] }));
    }

    [Fact]
    public void ABoneThatOnlyTheClipHas_IsTold_AndOneThatOnlyTheMeshHas_GoesAlong()
    {
        var work = new PolygonWork(Open(Model()));

        work.Do(new ClipStep(Source(Renamed(Model(Step()), Knee, "other")), "walk", ClipWay.AsItIs));

        Assert.Contains("1 bones that the mesh does not have", Assert.Single(work.Notes));
        Assert.DoesNotContain(work.Mesh.Clips[0].Motions, motion => work.Mesh.Skin!.Bones[motion.Bone].Name == "knee");
    }

    [Fact]
    public void BonesThatPointOtherwiseAtRest_AreTold()
    {
        Model bent = Model(Step());
        bent = Rebound(Changed(bent, Toe, node => Like(node, rest: Bent(node))));
        var work = new PolygonWork(Open(Model()));

        work.Do(new ClipStep(Source(bent), "walk", ClipWay.AsItIs));

        Assert.Contains("'toe' of the clip is turned 20 degrees otherwise at rest", Assert.Single(work.Notes));

        static NodeTransform Bent(ModelNode node) =>
            node.Rest!.Value with
            {
                Rotation = node.Rest!.Value.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 9),
            };
    }

    [Fact]
    public void NoBoneOfTheSameName_IsRefused_WithTheNamesOfBoth()
    {
        Model other = Model(Step());
        foreach (int node in (int[])[Hip, Knee, Toe])
            other = Renamed(other, node, $"B{node}");

        string said = Refused(new ClipStep(Source(other), "walk", ClipWay.AsItIs));

        Assert.Contains("'B2'", said);
        Assert.Contains("'hip'", said);
    }

    [Fact]
    public void ASpan_TakesItsFrames_FromTheFirstOne()
    {
        ClipSource source = Source(Model(Step(frames: 25)));

        PolygonClip part = Put(source, step => step with { Span = (0.25, 0.75) }).Clips[0];

        Assert.Equal(13, part.Frames);
        Assert.Equal(source.Clip.Motions[0].Places.Slice(6, 13).ToArray(), part.Motions[0].Places.ToArray());
        Assert.Contains("from 0 to 1 seconds", Refused(new ClipStep(source, "walk", ClipWay.AsItIs) { Span = (0.5, 1.5) }));
        Assert.Contains("no two frames", Refused(new ClipStep(source, "walk", ClipWay.AsItIs) { Span = (0.5, 0.501) }));
    }

    [Fact]
    public void AnOpenLoop_IsClosed_InItsLastQuarterAlone_WithoutAJump()
    {
        // Two thirds of a round that is even in itself, so that much is left to close.
        Model model = Model(Round(frames: 24, period: 36));

        PolygonMesh open = Put(Source(model));
        PolygonMesh closed = Put(Source(model), step => step with { Loop = true });

        Assert.False(Loop(open).IsClosed);
        LoopFacts facts = Loop(closed);
        Assert.True(facts.IsClosed, $"{facts}");
        Assert.InRange(facts.Ratio, 0, 0.99);
        Assert.Equal(25, closed.Clips[0].Frames);
        foreach ((PolygonMotion one, PolygonMotion other) in open.Clips[0].Motions.Zip(closed.Clips[0].Motions))
        {
            Assert.Equal(one.Turns[..18].ToArray(), other.Turns[..18].ToArray());
            Assert.Equal(one.Places[..18].ToArray(), other.Places[..18].ToArray());
            Assert.InRange(Vector3.Distance(other.Places.Span[0], other.Places.Span[24]), 0, 1e-6f);
        }

        Assert.InRange(Largest(closed.Clips[0]), 0, 3 * Largest(open.Clips[0]));
    }

    [Fact]
    public void ALoopThatLacksItsLastFrameOnly_GetsIt_AndKeepsTheOthersNearly()
    {
        PolygonMesh whole = Put(Source(Model(Round(frames: 37, period: 36))));

        PolygonMesh closed = Put(Source(Model(Round(frames: 36, period: 36))), step => step with { Loop = true });
        PolygonMesh again = Put(Source(Model(Round(frames: 37, period: 36))), step => step with { Loop = true });

        Assert.Equal(37, closed.Clips[0].Frames);
        Assert.InRange(Farthest(whole.Clips[0], closed.Clips[0]), 0, 0.002);
        // One that runs round already stays as it is.
        Assert.Equal(whole.Clips[0].Motions[0].Places.ToArray(), again.Clips[0].Motions[0].Places.ToArray());
    }

    [Fact]
    public void AFigureThatTravels_GoesOnTravellingWhenItsLoopIsClosed()
    {
        float[] times = [.. Enumerable.Range(0, 24).Select(frame => frame / 24f)];
        var walk = new ModelAnimation
        {
            Name = "walk",
            Channels = [Places(Hip, times, t => new(3 + (120 * t), 0, 90 + (4 * MathF.Sin(MathF.Tau * t))))],
        };

        PolygonClip closed = Put(Source(Model(walk)), step => step with { Loop = true }).Clips[0];

        ReadOnlySpan<Vector3> at = closed.Motions[0].Places.Span;
        Assert.InRange(Vector3.Distance(at[0], at[24]), 1.19f, 1.21f);
        Assert.InRange(MathF.Abs(at[0].Z - at[24].Z), 0, 1e-5f);
    }

    [Fact]
    public void AClip_IsFoundByItsName_OrTheEndOfIt()
    {
        Model two = Model(Step("Rig|walk"), Step("Rig|run"), Step("Other|run"));

        Assert.Equal("Rig|walk", ClipSource.Open(two, "walk").Clip.Name);
        Assert.Equal("Other|run", ClipSource.Open(two, "Other|run").Clip.Name);
        Assert.Contains("'Rig|run', 'Other|run'", Says(() => ClipSource.Open(two, "run")));
        Assert.Contains("'Rig|walk', 'Rig|run', 'Other|run'", Says(() => ClipSource.Open(two, "jump")));
        Assert.Contains("has 3 clips, and 'clip' has to name one", Says(() => ClipSource.Open(two)));
        Assert.Contains("the model has no clip", Says(() => ClipSource.Open(Model())));

        static string Says(Func<ClipSource> open) => Assert.Throws<MalformedFileException>(open).Message;
    }

    [Fact]
    public void AMeshFile_NamesTheOtherFile_WhichIsReadOnce_AndTold()
    {
        using var folder = new TemporaryFolder();
        Save(folder, "leg.glb", Model());
        Save(folder, "clips.glb", Model(Step("a"), Step("b", frames: 25)));
        folder.Write(
            "leg.json",
            FileOf(
                """{ "do": "clip", "from": "clips.glb", "clip": "a", "as": "walk", "way": "as it is" }, { "do": "clip", "from": "clips.glb", "clip": "b", "as": "run", "way": "as it is", "span": [0, 0.5], "loop": true, "bones": { "toe": "toe" } }"""
            )
        );

        PolygonMeshFile file = PolygonMeshFile.Read(folder.Path("leg.json"));

        Assert.Equal([folder.Path("leg.glb"), folder.Path("clips.glb")], file.FilesRead);
        var work = new PolygonWork(file.Mesh);
        foreach (PolygonStep step in file.Steps)
            work.Do(step);
        Assert.Equal([("walk", 13), ("run", 14)], work.Mesh.Clips.Select(clip => (clip.Name, clip.Frames)));

        // Written with the whole path, so that it can lie elsewhere.
        using var written = new MemoryStream();
        file.Write(written);
        string text = Encoding.UTF8.GetString(written.ToArray());
        folder.Write("again.json", text);
        PolygonStep[] again = [.. PolygonMeshFile.Read(folder.Path("again.json")).Steps];
        Assert.Equal(((ClipStep)file.Steps[1]).Span, ((ClipStep)again[1]).Span);
        Assert.Equal(((ClipStep)file.Steps[1]).Bones, ((ClipStep)again[1]).Bones);
        Assert.True(((ClipStep)again[1]).Loop);
    }

    [Theory]
    [InlineData("\"from\": \"clips.glb\"", "\"from\": \"gone.glb\"", "steps[0].from", "gone.glb")]
    [InlineData("\"clip\": \"a\"", "\"clip\": \"c\"", "steps[0].clip", "there are 'a', 'b'")]
    [InlineData("\"clip\": \"a\", ", "", "steps[0]", "'clip' has to name one: 'a', 'b'")]
    [InlineData("\"as\": \"walk\"", "\"as\": \"there\"", "steps[0].as", "has a clip of this name already")]
    [InlineData("\"way\": \"as it is\"", "\"way\": \"as is\"", "steps[0].way", "\"as it is\"")]
    [InlineData("\"span\": [0, 0.5]", "\"span\": [0.5, 0.5]", "steps[0].span[1]", "after the first")]
    [InlineData("\"knee\": \"knee\"", "\"kne\": \"knee\"", "steps[0].bones.kne", "nearest is 'knee'")]
    [InlineData("\"knee\": \"knee\"", "\"knee\": \"kne\"", "steps[0].bones.knee", "nearest is 'knee'")]
    public void AWrongStep_IsRefusedAtItsPlace(string right, string wrong, string place, string says)
    {
        const string Step1 =
            """{ "do": "clip", "from": "clips.glb", "clip": "a", "as": "walk", "way": "as it is", "span": [0, 0.5], "bones": { "knee": "knee" } }""";
        using var folder = new TemporaryFolder();
        Save(folder, "leg.glb", Model(Step("there")));
        Save(folder, "clips.glb", Model(Step("a"), Step("b")));
        folder.Write("right.json", FileOf(Step1));
        PolygonMeshFile.Read(folder.Path("right.json"));
        Assert.Contains(right, Step1, StringComparison.Ordinal);
        folder.Write("wrong.json", FileOf(Step1.Replace(right, wrong, StringComparison.Ordinal)));

        string said = Assert.Throws<MalformedFileException>(() => PolygonMeshFile.Read(folder.Path("wrong.json"))).Message;

        Assert.StartsWith(place + ":", said);
        Assert.Contains(says, said);
    }

    [Fact]
    public void Limits_HoldWhatTheClipsHaveTogether()
    {
        ClipSource source = Source(Model(Step()));
        PolygonMesh mesh = Open(Model());

        Throws(new PolygonLimits { MaxClips = 0 });
        Throws(new PolygonLimits { MaxFrames = 12 });
        Throws(new PolygonLimits { MaxBoneFrames = 25 });

        void Throws(PolygonLimits limits) =>
            Assert.Throws<ModelLimitExceededException>(() => new ClipStep(source, "walk", ClipWay.AsItIs).Run(mesh, limits));
    }

    private static string FileOf(string steps) =>
        $$"""{ "version": 1, "model": "leg.glb", "clips": ["*"], "steps": [{{steps}}] }""";

    private static void Save(TemporaryFolder folder, string name, Model model)
    {
        using FileStream file = File.Create(folder.Path(name));
        GlbWriter.Write(model, file);
    }

    private static ClipSource Source(Model model) => ClipSource.Open(model, null, "clips.glb");

    private static PolygonMesh Put(ClipSource source, Func<ClipStep, ClipStep>? change = null)
    {
        var step = new ClipStep(source, "walk", ClipWay.AsItIs);
        PolygonMesh mesh = (change?.Invoke(step) ?? step).Run(Open(Model()));
        mesh.Check();
        return mesh;
    }

    private static string Refused(ClipStep step) => Assert.Throws<MalformedFileException>(() => step.Run(Open(Model()))).Message;

    private static LoopFacts Loop(PolygonMesh mesh)
    {
        Model model = mesh.ToModel();
        return LoopInspection.Of(model, model.Animations[0]);
    }

    private static double Largest(PolygonClip clip) =>
        clip.Motions.Max(motion =>
            Enumerable.Range(1, clip.Frames - 1).Max(f => Vector3.Distance(motion.Places.Span[f - 1], motion.Places.Span[f]))
        );

    private static double Farthest(PolygonClip one, PolygonClip other) =>
        one
            .Motions.Zip(other.Motions)
            .Max(pair =>
                Enumerable.Range(0, one.Frames).Max(f => Vector3.Distance(pair.First.Places.Span[f], pair.Second.Places.Span[f]))
            );

    /// <summary>A motion that comes round after some frames.</summary>
    private static ModelAnimation Round(int frames, int period)
    {
        float[] times = [.. Enumerable.Range(0, frames).Select(frame => frame / 30f)];
        float turn = MathF.Tau * 30 / period;
        return new ModelAnimation
        {
            Name = "round",
            Channels =
            [
                Places(Hip, times, t => new(3 + (2 * MathF.Sin(turn * t)), 0, 90 + (3 * MathF.Cos(turn * t)))),
                Turns(Hip, times, t => Turned(20 + (10 * MathF.Sin(turn * t)), 5, 0)),
                Turns(Knee, times, t => Turned(-15 - (30 * MathF.Cos(turn * t)), 0, 30)),
            ],
        };
    }

    private static Model Renamed(Model model, int node, string name) => Changed(model, node, one => Like(one, name));

    /// <summary>The model with one of its bones some centimetres longer.</summary>
    private static Model Longer(Model model, int node, float by) =>
        Changed(
            model,
            node,
            one => Like(one, rest: one.Rest!.Value with { Translation = one.Rest!.Value.Translation + new Vector3(0, by, 0) })
        );

    /// <summary>With its skin bound to the bones as its nodes have them now: this is how it rests.</summary>
    private static Model Rebound(Model model) =>
        new()
        {
            Nodes = model.Nodes,
            SceneRoots = model.SceneRoots,
            Meshes = model.Meshes,
            Skins =
            [
                .. model.Skins.Select(skin => new ModelSkin
                {
                    Joints = skin.Joints,
                    InverseBindMatrices =
                    [
                        .. skin.Joints.Select(joint =>
                            Matrix4x4.Invert(model.WorldTransform(joint), out Matrix4x4 back) ? back : default
                        ),
                    ],
                }),
            ],
            Animations = model.Animations,
        };

    private static ModelNode Like(ModelNode node, string? name = null, NodeTransform? rest = null, bool isBare = false) =>
        new()
        {
            Name = name ?? node.Name,
            Parent = node.Parent,
            Children = node.Children,
            Rest = rest ?? node.Rest,
            LocalTransform = rest?.ToMatrix() ?? node.LocalTransform,
            Mesh = isBare ? null : node.Mesh,
            Skin = isBare ? null : node.Skin,
        };

    private static Model Changed(Model model, int node, Func<ModelNode, ModelNode> change) =>
        new()
        {
            Nodes = [.. model.Nodes.Select((one, i) => i == node ? change(one) : one)],
            SceneRoots = model.SceneRoots,
            Meshes = model.Meshes,
            Skins = model.Skins,
            Animations = model.Animations,
        };
}
