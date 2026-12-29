using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Figures and clips that are not as usual: no clip is spoiled without a word, and none ends the program.</summary>
public sealed class ClipOddFiguresTests
{
    private static readonly string[] Both = ["Left", "Right"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFigureThatTravelsByItsHips_GoesOnTravellingWhenItsLoopIsClosed_AlsoBelowAnotherBone(bool isTurned)
    {
        PolygonSkin skin = WithRoot(new TwoLegs(ArmsDown: 40).Skin(), isTurned);
        ClipSource source = new TwoLegs().Clip(
            24,
            (role, frame) => role == "LeftArm" ? DoubleTurn.About('x', 20 * Math.Sin(2 * Math.PI * frame / 24)) : null,
            frame => new(0, -0.08 * frame, 0)
        );

        PolygonClip put = new ClipStep(source, "walk", ClipWay.Moved) { Loop = true }
            .Run(TwoLegs.Mesh(skin))
            .Clips.Single();

        Double3[] hips = Way(skin, put, "Hips");
        Assert.Equal(25, hips.Length);
        for (int frame = 1; frame < hips.Length; frame++)
            Assert.Equal(-0.08, hips[frame].Y - hips[frame - 1].Y, 0.002);
    }

    [Fact]
    public void AnArmThatEndsElsewhere_IsNoTravelling()
    {
        // The hand is half the figure's height from where it began, and has to come back to it.
        ClipSource source = new TwoLegs().Clip(24, (role, frame) => role == "LeftArm" ? DoubleTurn.About('z', -5 * frame) : null);
        PolygonSkin skin = new TwoLegs().Skin();

        PolygonClip put = new ClipStep(source, "wave", ClipWay.Moved) { Loop = true }
            .Run(TwoLegs.Mesh(skin))
            .Clips.Single();

        Double3[] hand = Way(skin, put, "LeftHand");
        Assert.True((hand[12] - hand[0]).Length() > 0.4);
        Assert.InRange((hand[^1] - hand[0]).Length(), 0, 1e-5);
    }

    [Fact]
    public void AClipOfHardlyAnyFramesASecond_IsTakenAtTheLeastThereIs()
    {
        Model slow = ClipFigure.Model(ClipFigure.Step());
        ModelAnimation clip = slow.Animations[0];
        slow = ClipFigure.Model(
            new ModelAnimation
            {
                Name = clip.Name,
                Channels = clip.Channels,
                Rate = 0.0005,
            }
        );

        PolygonMesh mesh = ClipFigure.Open(slow, "*");

        Assert.Equal(0.001, mesh.Clips.Single().Rate);
        mesh.Check();
    }

    [Fact]
    public void AClipThatAStepWouldPutTooFarOut_IsRefusedByItsBoneAndFrame()
    {
        // It goes 40 m a frame, and the one that closes the loop is 10 m too far.
        const float Far = PolygonMeshFile.Largest - 150;
        ClipSource source = new TwoLegs().Clip(
            4,
            (role, frame) => role == "Head" ? DoubleTurn.About('z', 9 * frame) : null,
            frame => new(0, Far + (40 * frame), 0)
        );
        var work = new PolygonWork(TwoLegs.Mesh(new TwoLegs().Skin()));

        string said = Assert
            .Throws<ModelLimitExceededException>(() => work.Do(new ClipStep(source, "gone", ClipWay.AsItIs) { Loop = true }))
            .Message;

        Assert.Contains("steps[0]: clip: the clip 'gone' would have the bone 'Hips' in frame 4 nowhere, or too far out", said);
    }

    [Theory]
    [InlineData(0.1, 0, true)]
    [InlineData(1, 0.5, true)]
    [InlineData(1, 0.001, false)]
    public void AsItIs_TellsWhenTheClipsFigureIsOfOtherSizeOrStandsElsewhere(double tall, double off, bool isTold)
    {
        ClipSource source = new TwoLegs(Tall: tall).Clip(2, (_, _) => null);
        source = source with
        {
            Skin = new PolygonSkin
            {
                Bones = [.. source.Skin.Bones.Select(bone => bone with { Place = bone.Place + new Vector3((float)off, 0, 0) })],
                Weights = default,
            },
        };
        // Turned otherwise from figure to figure, which would be told as well.
        PolygonSkin skin = new TwoLegs().Skin();
        skin = new PolygonSkin
        {
            Bones = [.. skin.Bones.Zip(source.Skin.Bones, (own, their) => own with { Turn = their.Turn })],
            Weights = default,
        };

        string[] told = Told(TwoLegs.Mesh(skin), new ClipStep(source, "walk", ClipWay.AsItIs));

        Assert.Equal(isTold, told.Any(note => note.Contains("m from where that of the mesh does", StringComparison.Ordinal)));
    }

    [Fact]
    public void Limits_CountOnlyTheBonesThatGetAMotion()
    {
        ClipSource source = new TwoLegs().Clip(10, (_, _) => null);
        source = source with { Clip = source.Clip with { Motions = [.. source.Clip.Motions.Where(motion => motion.Bone == 0)] } };

        PolygonMesh mesh = TwoLegs.Mesh(source.Skin);
        PolygonMesh put = new ClipStep(source, "nod", ClipWay.AsItIs).Run(mesh, new PolygonLimits { MaxBoneFrames = 10 });

        Assert.Single(put.Clips[0].Motions);
        Assert.Contains(
            "hold 10 turns",
            Assert
                .Throws<ModelLimitExceededException>(() =>
                    new ClipStep(source, "nod", ClipWay.AsItIs).Run(mesh, new PolygonLimits { MaxBoneFrames = 9 })
                )
                .Message
        );
    }

    [Theory]
    [InlineData(ClipWay.AsItIs)]
    [InlineData(ClipWay.Moved)]
    public void TakingAClip_HearsAStopThatComesInTheMiddle(ClipWay way)
    {
        using var stop = new CancellationTokenSource();
        ClipSource source = new TwoLegs().Clip(10, (_, _) => null);
        source = source with { Clip = source.Clip with { Motions = new Stopping(source.Clip.Motions, stop) } };
        PolygonMesh mesh = TwoLegs.Mesh(new TwoLegs().Skin());

        Assert.ThrowsAny<OperationCanceledException>(() => new ClipStep(source, "walk", way).Run(mesh, null, stop.Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Bones_SayWhichIsWhich_AlsoWhereANameTellsAWrongOne(bool isMesh)
    {
        // "Left leg" is a thigh here, and its own name says shin; so is it with the clip's, the other way round.
        string[][] odd =
        [
            ["LeftUpLeg", "Left leg"],
            ["LeftLeg", "Left knee"],
            ["LeftFoot", "Left ankle"],
        ];
        PolygonSkin usual = new TwoLegs().Skin();
        var strange = new PolygonSkin
        {
            Bones =
            [
                .. usual.Bones.Select(bone =>
                    bone with
                    {
                        Name = odd.FirstOrDefault(pair => pair[0] == bone.Name)?[1] ?? bone.Name,
                    }
                ),
            ],
            Weights = default,
        };
        ClipSource source = new TwoLegs().Clip(
            2,
            (role, frame) => role == "LeftUpLeg" && frame == 1 ? DoubleTurn.About('x', -60) : null
        );
        PolygonMesh mesh = TwoLegs.Mesh(isMesh ? strange : usual);
        if (!isMesh)
            source = source with { Skin = strange };

        PolygonClip put = new ClipStep(source, "kick", ClipWay.Moved)
        {
            Bones =
            [
                .. odd.Select(pair => isMesh ? KeyValuePair.Create(pair[1], pair[0]) : KeyValuePair.Create(pair[0], pair[1])),
            ],
        }
            .Run(mesh)
            .Clips.Single();

        Double3[] knee = Way(mesh.Skin!, put, isMesh ? "Left knee" : "LeftLeg");
        Assert.Equal(0.45 * Math.Sin(Math.PI / 3), knee[0].Y - knee[1].Y, 3);
    }

    [Fact]
    public void AMovedClip_TellsWhatItLeavesOut()
    {
        TwoLegs figure = new();
        ClipSource source = figure.Clip(3, (role, frame) => role == "LeftUpLeg" ? DoubleTurn.About('x', -5 * frame) : null);
        PolygonSkin skin = source.Skin;
        int tail = skin.Bones.Count;
        var bones = new PolygonBone("Tail", 0, new Vector3(0, 0.2f, 0.9f), Quaternion.Identity);
        var still = new PolygonBone("Belt", 0, new Vector3(0, 0, 0.9f), Quaternion.Identity);
        source = source with
        {
            Skin = new PolygonSkin { Bones = [.. skin.Bones, bones, still], Weights = default },
            Clip = source.Clip with
            {
                Motions =
                [
                    .. source.Clip.Motions.Select(motion =>
                        skin.Bones[motion.Bone].Name == "Head"
                            ? motion with
                            {
                                Scales = new Vector3[] { new(1), new(2), new(1) },
                            }
                            : motion
                    ),
                    Motion(tail, bones, 1),
                    Motion(tail + 1, still, 0),
                ],
            },
        };

        string[] told = Told(TwoLegs.Mesh(source.Skin), new ClipStep(source, "wag", ClipWay.Moved));

        string left = Assert.Single(told, note => note.Contains("'Tail'", StringComparison.Ordinal));
        Assert.Contains("'bones'", left);
        Assert.DoesNotContain("'Belt'", left);
        Assert.Contains(
            told,
            note => note.Contains("size", StringComparison.Ordinal) && note.Contains("'Head'", StringComparison.Ordinal)
        );

        static PolygonMotion Motion(int bone, PolygonBone at, float by) =>
            new(
                bone,
                (Quaternion[])
                    [.. Enumerable.Range(0, 3).Select(frame => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, by * frame * 0.3f))],
                (Vector3[])[at.Place, at.Place, at.Place]
            );
    }

    [Fact]
    public void AFigureWithoutASpine_LosesTheLeanOfTheTrunk_AndItIsTold()
    {
        ClipSource source = new TwoLegs().Clip(2, (role, _) => role == "Spine2" ? DoubleTurn.About('x', 20) : null);

        string[] told = Told(TwoLegs.Mesh(new TwoLegs(Spine: 0).Skin()), new ClipStep(source, "bow", ClipWay.Moved));

        Assert.Contains(told, note => note.Contains("no bone between hips and neck", StringComparison.Ordinal));
        told = Told(TwoLegs.Mesh(new TwoLegs(Spine: 1).Skin()), new ClipStep(source, "bow", ClipWay.Moved));
        Assert.DoesNotContain(told, note => note.Contains("between hips and neck", StringComparison.Ordinal));
    }

    [Fact]
    public void AGripThatClosesNoHand_IsTold()
    {
        ClipSource source = new TwoLegs(HasFingers: false).Clip(2, (_, _) => null);

        // A middle finger alone does not show where the palm is.
        string[] told = Told(TwoLegs.Mesh(new TwoLegs().Skin()), new ClipStep(source, "fist", ClipWay.Moved) { Grip = 0.8 });

        Assert.Contains(
            told,
            note =>
                note.Contains("the grip of LeftHand", StringComparison.Ordinal)
                && note.Contains("the grip of RightHand", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void AFingerThatHangsOnNothing_IsRefusedWhenItIsSaid_AndLeftOutWhenOnlyItsNameSaysSo()
    {
        PolygonSkin skin = new TwoLegs().Skin();
        PolygonMesh mesh = With("stray");
        ClipSource source = new TwoLegs(HasFingers: false).Clip(2, (_, _) => null);
        var step = new ClipStep(source, "fist", ClipWay.Moved) { Grip = 0.5 };

        Assert.Contains(
            "'stray' of the mesh, its LeftHandIndex1, does not hang on 'LeftHand'",
            Assert
                .Throws<MalformedFileException>(() =>
                    (step with { Bones = [KeyValuePair.Create("stray", "LeftHandIndex1")] }).Run(mesh)
                )
                .Message
        );
        Assert.Single(step.Run(With("LeftHandIndex1")).Clips);

        PolygonMesh With(string name) =>
            TwoLegs.Mesh(
                new PolygonSkin
                {
                    Bones = [.. skin.Bones, new PolygonBone(name, -1, new Vector3(0.7f, -0.02f, 1.4f), Quaternion.Identity)],
                    Weights = default,
                }
            );
    }

    [Theory]
    [InlineData("LeftUpLeg")]
    [InlineData("Spine1")]
    public void WhatDoesNotHangOnTheHips_IsRefusedByItsName(string bone)
    {
        PolygonSkin skin = WithRoot(new TwoLegs().Skin(), false);
        int number = skin.Number(bone);
        skin = new PolygonSkin
        {
            Bones = [.. skin.Bones.Select((one, i) => i == number ? one with { Parent = 0 } : one)],
            Weights = default,
        };

        string said = Refused(TwoLegs.Mesh(skin), new AnimateStep("still", 1, [new(0), new(1)]));

        Assert.Contains("does not hang on 'Hips'", said);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.00001)]
    public void ALegWithoutAShin_IsRefused(double shin)
    {
        PolygonSkin skin = new TwoLegs().Skin();
        Vector3 ankle = skin.Bones[skin.Number("LeftFoot")].Place;
        PolygonMesh mesh = TwoLegs.Mesh(
            new PolygonSkin
            {
                Bones =
                [
                    .. skin.Bones.Select(bone =>
                        bone.Name == "LeftLeg" ? bone with { Place = ankle + new Vector3(0, 0, (float)shin) } : bone
                    ),
                ],
                Weights = default,
            }
        );

        Assert.Contains("'LeftLeg', the LeftLeg, has no length", Refused(mesh, new AnimateStep("still", 1, [new(0), new(1)])));
    }

    [Fact]
    public void AVeryShortShin_IsNoneTheWorse()
    {
        PolygonSkin skin = new TwoLegs().Skin();
        Vector3 ankle = skin.Bones[skin.Number("LeftFoot")].Place;
        PolygonMesh mesh = TwoLegs.Body(
            new PolygonSkin
            {
                Bones =
                [
                    .. skin.Bones.Select(bone =>
                        bone.Name == "LeftLeg" ? bone with { Place = ankle + new Vector3(0, 0, 0.0004f) } : bone
                    ),
                ],
                Weights = default,
            }
        );

        mesh = new AnimateStep("still", 1, [new(0), new(1)]).Run(mesh);

        mesh.Check();
        Assert.Single(mesh.Clips);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(20, false)]
    [InlineData(90, true)]
    [InlineData(180, true)]
    [InlineData(-90, true)]
    public void AFigureThatLooksElsewhere_IsToldOf_WhereAStepTakesItToLookAlongMinusY(double faces, bool isTold)
    {
        PolygonMesh mesh = TwoLegs.Body(new TwoLegs(Faces: faces).Skin());
        var walk = new AnimateStep("walk", 1, [new(0), new(1)]);
        mesh = walk.Run(mesh);

        Asked(walk with { As = "other" });
        Asked(new GroundStep(["walk"], Both, 1));
        Asked(new CheckStep("walk", 1));
        Assert.DoesNotContain(Told(mesh, new CheckStep("walk", 0)), IsOfIt);

        void Asked(PolygonStep step)
        {
            string[] told = Told(mesh, step);
            Assert.Equal(isTold, told.Any(IsOfIt));
            if (!isTold)
                return;
            // What it says to do puts it right.
            double back = faces == 180 ? 180 : -faces;
            Assert.Contains(
                told,
                note =>
                    note.Contains($"\"turn\" by {back.ToString(CultureInfo.InvariantCulture)} degrees", StringComparison.Ordinal)
                    || (faces == 180 && note.Contains("\"turn\" by -180 degrees", StringComparison.Ordinal))
            );
            Assert.DoesNotContain(Told(new TurnStep(back).Run(mesh), step), IsOfIt);
        }

        static bool IsOfIt(string note) => note.Contains("does not look along -Y", StringComparison.Ordinal);
    }

    [Fact]
    public void AFile_TellsWhatTheReaderLeftOutOfAClip()
    {
        // The second node is given as a matrix, which no clip can move.
        const string Clip = """
            { "asset": { "version": "2.0" }, "scenes": [{ "nodes": [0] }], "scene": 0,
              "nodes": [{ "name": "Hips", "children": [1] }, { "name": "B", "matrix": [1,0,0,0, 0,1,0,0, 0,0,1,0, 0,1,0,1] }],
              "animations": [{ "name": "a", "samplers": [{ "input": 0, "output": 1 }], "channels": [
                { "sampler": 0, "target": { "node": 0, "path": "rotation" } }, { "sampler": 0, "target": { "node": 1, "path": "rotation" } }] }],
              "buffers": [{ "byteLength": 40, "uri": "data:application/octet-stream;base64,BYTES" }],
              "bufferViews": [{ "buffer": 0, "byteLength": 8 }, { "buffer": 0, "byteOffset": 8, "byteLength": 32 }],
              "accessors": [{ "bufferView": 0, "componentType": 5126, "count": 2, "type": "SCALAR", "min": [0], "max": [1] },
                { "bufferView": 1, "componentType": 5126, "count": 2, "type": "VEC4" }] }
            """;
        using var folder = new TemporaryFolder();
        string bytes = Polygons.Base64<float>(0, 1, 0, 0, 0, 1, 0, 0, 0.6f, 0.8f).Trim('"');
        folder.Write("clip.gltf", Clip.Replace("BYTES", bytes, StringComparison.Ordinal));
        string text = System.Text.Encoding.UTF8.GetString(
            Polygons.Write(new PolygonMeshFile(TwoLegs.Mesh(new TwoLegs().Skin()), []))
        );
        folder.Write("job.json", $"{text[..text.LastIndexOf('}')]}, \"steps\": [{Step("a")}, {Step("b")}] }}");

        var file = PolygonMeshFile.Read(folder.Path("job.json"));
        var work = new PolygonWork(file.Mesh);
        foreach (PolygonStep step in file.Steps)
            work.Do(step);

        // Once, however many steps take from it.
        Assert.Single(work.Notes, note => note.Contains("given as a matrix", StringComparison.Ordinal));

        static string Step(string name) => $$"""{ "do": "clip", "from": "clip.gltf", "as": "{{name}}", "way": "as it is" }""";
    }

    [Fact]
    public void AFile_IsHeldToTheLimitOfAllClipsItsStepsTake_AndTakesOneItNamesTwiceOnce()
    {
        using var folder = new TemporaryFolder();
        PolygonMesh leg = ClipFigure.Open(ClipFigure.Model(ClipFigure.Step("a"), ClipFigure.Step("b")), "*");
        long each = leg.Clips[0].BoneFrames;
        using (FileStream file = File.Create(folder.Path("leg.glb")))
            Darkraise.Models.Gltf.GlbWriter.Write(ClipFigure.Model(ClipFigure.Step("a"), ClipFigure.Step("b")), file);
        var limits = new PolygonLimits { MaxBoneFrames = (int)each };

        Save("a", "a", "a");
        Assert.Equal(3, PolygonMeshFile.Read(folder.Path("job.json"), limits).Steps.Count);
        Save("a", "b");
        Assert.Contains(
            "steps[1].from: ",
            Assert.Throws<ModelLimitExceededException>(() => PolygonMeshFile.Read(folder.Path("job.json"), limits)).Message
        );

        void Save(params string[] clips) =>
            folder.Write(
                "job.json",
                $$"""{ "version": 1, "model": "leg.glb", "steps": [{{string.Join(
                    ", ",
                    clips.Select((clip, i) => $$"""{ "do": "clip", "from": "leg.glb", "clip": "{{clip}}", "as": "n{{i}}", "way": "as it is" }""")
                )}}] }"""
            );
    }

    [Fact]
    public void AnFbx_IsRefused_BeforeItsKeysFillTheMemory()
    {
        // Three clips that move nothing: small as a mesh, but a key for each bone in each frame there.
        PolygonMesh mesh = TwoLegs.Mesh(new TwoLegs().Skin());
        mesh = mesh.With(clips: [.. Enumerable.Range(0, 6).Select(i => new PolygonClip($"c{i}", 30, 36_000, []))]);

        string said = Assert
            .Throws<ModelLimitExceededException>(() => Darkraise.Models.Fbx.FbxWriter.Write(mesh, Stream.Null))
            .Message;

        Assert.Contains("a key for each bone in each frame", said);
    }

    private static string[] Told(PolygonMesh mesh, PolygonStep step)
    {
        var work = new PolygonWork(mesh);
        work.Do(step);
        return [.. work.Notes, .. work.Checks.SelectMany(check => check.Notes)];
    }

    private static string Refused(PolygonMesh mesh, PolygonStep step) =>
        Assert.Throws<MalformedFileException>(() => step.Run(mesh)).Message;

    private static Double3[] Way(PolygonSkin skin, PolygonClip clip, string bone)
    {
        var frames = new ClipFrames(skin, clip);
        return
        [
            .. Enumerable
                .Range(0, clip.Frames)
                .Select(frame =>
                {
                    frames.Take(frame);
                    return frames.Places[skin.Number(bone)];
                }),
        ];
    }

    /// <summary>The same with a bone on the ground that all others hang on.</summary>
    private static PolygonSkin WithRoot(PolygonSkin skin, bool isTurned) =>
        new()
        {
            Bones =
            [
                new PolygonBone(
                    "Root",
                    -1,
                    default,
                    isTurned ? Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1) : Quaternion.Identity
                ),
                .. skin.Bones.Select(bone => bone with { Parent = bone.Parent + 1 }),
            ],
            Weights = default,
        };

    /// <summary>Motions that ask for a stop once they are looked through.</summary>
    private sealed class Stopping(IReadOnlyList<PolygonMotion> motions, CancellationTokenSource stop)
        : IReadOnlyList<PolygonMotion>
    {
        public PolygonMotion this[int index] => motions[index];

        public int Count => motions.Count;

        public IEnumerator<PolygonMotion> GetEnumerator()
        {
            stop.Cancel();
            return motions.GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
