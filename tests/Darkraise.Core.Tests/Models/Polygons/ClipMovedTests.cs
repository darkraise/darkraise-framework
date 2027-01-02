using System.Text;
using Darkraise.Imaging;
using Darkraise.Models.Gltf;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>A clip moved from the skeleton of one figure to that of another.</summary>
public sealed class ClipMovedTests
{
    private const int Frames = 12;

    private static readonly (string From, string To)[] s_limbs =
    [
        ("Arm", "ForeArm"),
        ("ForeArm", "Hand"),
        ("Hand", "HandMiddle1"),
        ("HandMiddle1", "HandMiddle2"),
        ("HandMiddle2", "HandMiddle3"),
        ("UpLeg", "Leg"),
        ("Leg", "Foot"),
        ("Foot", "ToeBase"),
    ];

    public static TheoryData<string, string> Pairs()
    {
        var data = new TheoryData<string, string>();
        foreach (string target in Targets.Keys)
            data.Add("t-pose", target);
        data.Add("one bone in the spine", "a-pose");
        data.Add("unreal, looks back", "a-pose");
        data.Add("unreal, looks back", "four bones in the spine");
        return data;
    }

    private static readonly Dictionary<string, TwoLegs> Sources = new()
    {
        ["t-pose"] = new(),
        ["one bone in the spine"] = new(Spine: 1),
        ["unreal, looks back"] = new(Tall: 1.3, Faces: 180, Lean: 0.05, Unreal: true),
    };

    private static readonly Dictionary<string, TwoLegs> Targets = new()
    {
        ["the same"] = new(),
        ["a-pose"] = new(ArmsDown: 55),
        ["looks the other way"] = new(ArmsDown: 40, Faces: 180),
        ["looks sideways"] = new(Faces: 90),
        ["half as tall"] = new(Tall: 0.5, ArmsDown: 70),
        ["one bone in the spine"] = new(Spine: 1, ArmsDown: 30),
        ["four bones in the spine"] = new(Spine: 4, Lean: 0.08),
        ["bones between thigh and shin"] = new(ArmsDown: 45, HasTwist: true),
        ["shoulders in front"] = new(ArmsDown: 45, Lean: 0.06, Hunched: 0.1),
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void ItsLimbsPoint_ItsTrunkTwists_AndItsHipsGo_AsTheClipsDo(string from, string to)
    {
        (TwoLegs one, TwoLegs other) = (Sources[from], Targets[to]);
        ClipSource source = one.Clip(Frames, Boxing, frame => new(0.02 * frame, -0.05 * frame, -0.01 * frame));
        PolygonSkin skin = other.Skin();

        PolygonClip put = Move(skin, source);

        Assert.Equal((30, Frames), (put.Rate, put.Frames));
        (ClipFrames there, ClipFrames here) = (new(source.Skin, source.Clip), new(skin, put));
        DoubleTurn facing = DoubleTurn.About('z', other.Faces - one.Faces);
        for (int frame = 0; frame < Frames; frame++)
        {
            there.Take(frame);
            here.Take(frame);
            foreach (string side in FigureBones.Sides)
            {
                foreach ((string part, string next) in s_limbs)
                {
                    Double3 wanted = facing.Turned(Line(source.Skin, there, one, side + part, side + next));
                    Assert.InRange(Apart(wanted, Line(skin, here, other, side + part, side + next)), 0, 0.02);
                    Assert.InRange(Rolled(side + part, side + next), 0, 0.02);
                }
            }

            Assert.InRange(
                Apart(facing.Turned(Line(source.Skin, there, one, "Hips", "Neck")), Line(skin, here, other, "Hips", "Neck")),
                0,
                0.02
            );
            Assert.InRange(
                Apart(facing.Turned(Line(source.Skin, there, one, "Neck", "Head")), Line(skin, here, other, "Neck", "Head")),
                0,
                0.02
            );
            Assert.InRange(Math.Abs(Twist(source.Skin, there, one) - Twist(skin, here, other)), 0, 0.5);
            Double3 way = facing.Turned(new Double3(0.02 * frame, -0.05 * frame, -0.01 * frame) * (other.Tall / one.Tall));
            if (one.Faces != 0)
                way = DoubleTurn.About('z', one.Faces).Turned(way);
            Double3 gone = here.Places[skin.Number("Hips")] - new Double3(skin.Bones[skin.Number("Hips")].Place);
            Assert.InRange((gone - way).Length(), 0, 1e-5);
        }

        // By how much the bone is rolled otherwise than the clip's, were its rest first laid along that one's.
        double Rolled(string role, string next)
        {
            (int bone, int its) = (skin.Number(role), source.Skin.Number(one.Named(role)));
            Double3 theirs = facing.Turned(
                new Double3(source.Skin.Bones[source.Skin.Number(one.Named(next))].Place)
                    - new Double3(source.Skin.Bones[its].Place)
            );
            Double3 ours = new Double3(skin.Bones[skin.Number(next)].Place) - new Double3(skin.Bones[bone].Place);
            DoubleTurn turn = facing * there.Turns[its] * there.Rest[its].Back * facing.Back;
            DoubleTurn wanted = turn * DoubleTurn.Between(ours.Unit(), theirs.Unit()) * here.Rest[bone];
            return (here.Turns[bone] * wanted.Back).Angle;
        }
    }

    [Theory]
    [InlineData("LeftUpLeg")]
    [InlineData("Spine1")]
    public void AClipWhoseHipsDoNotCarryAll_IsMovedAsAnyOther(string loose)
    {
        ClipSource source = Sources["t-pose"].Clip(Frames, Boxing);
        PolygonSkin skin = Targets["a-pose"].Skin();
        int bone = source.Skin.Number(loose);
        var apart = new PolygonSkin
        {
            Bones = [.. source.Skin.Bones.Select((one, i) => i == bone ? one with { Parent = -1 } : one)],
            Weights = default,
        };

        PolygonClip put = Move(skin, source with { Skin = apart });

        (ClipFrames wanted, ClipFrames here) = (new(skin, Move(skin, source)), new(skin, put));
        for (int frame = 0; frame < Frames; frame++)
        {
            wanted.Take(frame);
            here.Take(frame);
            for (int i = 0; i < skin.Bones.Count; i++)
                Assert.InRange((here.Places[i] - wanted.Places[i]).Length(), 0, 1e-5);
        }
    }

    [Fact]
    public void ABoneBetweenThighAndShin_KeepsItsRest()
    {
        PolygonSkin skin = Targets["bones between thigh and shin"].Skin();
        PolygonClip put = Move(skin, Sources["t-pose"].Clip(Frames, Boxing));

        int twist = skin.Number("LeftUpLegTwist");

        Assert.DoesNotContain(put.Motions, motion => motion.Bone == twist);
    }

    [Fact]
    public void AnArmThatGoesAllTheWayRound_NeverJumps()
    {
        ClipSource source = new TwoLegs().Clip(
            73,
            (role, frame) => role == "LeftArm" ? DoubleTurn.About('y', 5 * frame) * DoubleTurn.About('x', 30) : null
        );
        PolygonSkin skin = Targets["a-pose"].Skin();

        PolygonClip put = Move(skin, source);

        foreach (PolygonMotion motion in put.Motions)
        {
            for (int frame = 1; frame < put.Frames; frame++)
            {
                DoubleTurn step =
                    DoubleTurn.Of(motion.Turns.Span[frame])!.Value * DoubleTurn.Of(motion.Turns.Span[frame - 1])!.Value.Back;
                Assert.InRange(step.Angle, 0, 5.01);
            }
        }
    }

    [Fact]
    public void AHandWithoutFingers_GoesOnFromItsForearm_AndItIsTold()
    {
        TwoLegs bare = new(ArmsDown: 60, HasFingers: false);
        var notes = new List<string>();
        PolygonSkin skin = bare.Skin();
        // The hands follow their arms, which bend.
        ClipSource source = new TwoLegs().Clip(
            2,
            (role, frame) => role is "LeftForeArm" && frame > 0 ? DoubleTurn.About('z', 70) : null
        );

        PolygonClip put = ClipMoved.Put(skin, source, source.Clip, [], notes, CancellationToken.None);

        var here = new ClipFrames(skin, put);
        here.Take(1);
        (int hand, int arm) = (skin.Number("LeftHand"), skin.Number("LeftForeArm"));
        DoubleTurn turned = here.Turns[hand] * here.Rest[hand].Back;
        Assert.InRange((turned * (here.Turns[arm] * here.Rest[arm].Back).Back).Angle, 0, 0.01);
        Assert.Contains(notes, note => note.Contains("no bone of the mesh is known as", StringComparison.Ordinal));
    }

    [Fact]
    public void AMissingLimb_IsRefused_AndBonesCanSayIt()
    {
        PolygonSkin skin = new TwoLegs().Skin();
        PolygonSkin odd = new()
        {
            Bones = [.. skin.Bones.Select(bone => bone.Name == "LeftLeg" ? bone with { Name = "b_12" } : bone)],
            Weights = default,
        };
        ClipSource source = new TwoLegs(Unreal: true).Clip(2, Boxing);

        string said = Assert.Throws<MalformedFileException>(() => Move(odd, source)).Message;

        Assert.Contains("no bone of the mesh is known as LeftLeg", said);
        // By the clip's bone, whose name tells it, or by what it is.
        foreach (string its in (string[])["calf_l", "LeftLeg"])
        {
            PolygonClip put = ClipMoved.Put(odd, source, source.Clip, [new("b_12", its)], null, CancellationToken.None);
            Assert.Contains(put.Motions, motion => odd.Bones[motion.Bone].Name == "b_12");
        }

        Assert.Contains(
            "the clip has no bone 'calf'; the nearest is 'calf_",
            Assert
                .Throws<MalformedFileException>(() =>
                    ClipMoved.Put(odd, source, source.Clip, [new("b_12", "calf")], null, CancellationToken.None)
                )
                .Message
        );
    }

    [Fact]
    public void AFile_MovesAClip_AndSaysSoAgainWhenItIsWritten()
    {
        using var folder = new TemporaryFolder();
        ClipSource source = new TwoLegs(Unreal: true).Clip(4, Boxing);
        PolygonMesh mesh = TwoLegs.Mesh(new TwoLegs(ArmsDown: 50).Skin());
        PolygonMesh other = TwoLegs.Mesh(source.Skin).With(clips: [source.Clip]);
        using (FileStream file = File.Create(folder.Path("clip.glb")))
            GlbWriter.Write(PolygonToModel.Of(other, shared: true, CancellationToken.None), file);
        string text = Encoding.UTF8.GetString(Write(new PolygonMeshFile(mesh, [])));
        folder.Write(
            "moved.json",
            text[..text.LastIndexOf('}')]
                + """, "steps": [{ "do": "clip", "from": "clip.glb", "as": "box", "way": "moved", "grip": 0.5, "bones": { "LeftLeg": "calf_l" } }] }"""
        );

        var read = PolygonMeshFile.Read(folder.Path("moved.json"));
        PolygonMesh moved = read.Steps[0].Run(read.Mesh);

        Assert.Contains("\"way\":\"moved\"", Encoding.UTF8.GetString(Write(read)).Replace(" ", "", StringComparison.Ordinal));
        ClipStep step = Assert.IsType<ClipStep>(read.Steps[0]);
        Assert.Equal((ClipWay.Moved, 0.5), (step.Way, step.Grip));
        folder.Write(
            "wrong.json",
            text[..text.LastIndexOf('}')]
                + """, "steps": [{ "do": "clip", "from": "clip.glb", "as": "box", "way": "as it is", "grip": 0.5 }] }"""
        );
        Assert.Contains(
            "steps[0].grip: only a clip whose way is \"moved\"",
            Assert.Throws<MalformedFileException>(() => PolygonMeshFile.Read(folder.Path("wrong.json"))).Message
        );
        PolygonClip direct = Move(mesh.Skin!, source);
        PolygonClip put = Assert.Single(moved.Clips);
        Assert.Equal(direct.Motions.Count, put.Motions.Count);
        var (a, b) = (new ClipFrames(mesh.Skin!, direct), new ClipFrames(mesh.Skin!, put));
        a.Take(3);
        b.Take(3);
        for (int bone = 0; bone < mesh.Skin!.Bones.Count; bone++)
            Assert.InRange((a.Places[bone] - b.Places[bone]).Length(), 0, 1e-5);
    }

    private static PolygonClip Move(PolygonSkin skin, ClipSource source) =>
        ClipMoved.Put(skin, source, source.Clip, [], null, CancellationToken.None);

    /// <summary>Each bone turned otherwise, the shoulders against the hips, and one leg high.</summary>
    private static DoubleTurn? Boxing(string role, int frame)
    {
        double t = frame / (double)Frames;
        return role switch
        {
            "Hips" => DoubleTurn.About('z', 20 * t) * DoubleTurn.About('x', 5),
            "Spine1" => DoubleTurn.About('z', 5 - (15 * t)) * DoubleTurn.About('x', 12 * t),
            "Spine2" => DoubleTurn.About('z', -20 * t) * DoubleTurn.About('x', 18 * t),
            "Spine3" => DoubleTurn.About('z', -35 * t) * DoubleTurn.About('x', 20 * t),
            "Neck" => DoubleTurn.About('x', 10 * t),
            "Head" => DoubleTurn.About('z', 10 * t),
            "LeftShoulder" => DoubleTurn.About('z', -50 * t),
            "RightShoulder" => DoubleTurn.About('y', -25 * t),
            "LeftArm" => DoubleTurn.About('z', -80 * t) * DoubleTurn.About('x', 40 * t),
            "LeftForeArm" => DoubleTurn.About('z', -120 * t) * DoubleTurn.About('x', 40 * t),
            "LeftHandMiddle2" => DoubleTurn.About('z', -160 * t),
            "RightArm" => DoubleTurn.About('y', -70 * t),
            "RightHand" => DoubleTurn.About('y', -90 * t) * DoubleTurn.About('x', 60),
            "LeftUpLeg" => DoubleTurn.About('x', -80 * t),
            "LeftLeg" => DoubleTurn.About('x', 30 * t),
            "RightFoot" => DoubleTurn.About('x', 25 * t),
            _ => null,
        };
    }

    private static Double3 Line(PolygonSkin skin, ClipFrames at, TwoLegs figure, string from, string to) =>
        at.Places[skin.Number(figure.Named(to))] - at.Places[skin.Number(figure.Named(from))];

    private static double Apart(Double3 a, Double3 b) => DoubleTurn.Between(a.Unit(), b.Unit()).Angle;

    /// <summary>How far the shoulders are turned against the hips about the trunk.</summary>
    private static double Twist(PolygonSkin skin, ClipFrames at, TwoLegs figure)
    {
        Double3 up = Line(skin, at, figure, "Hips", "Neck").Unit();
        Double3 hips = Flat(Line(skin, at, figure, "RightUpLeg", "LeftUpLeg"));
        Double3 shoulders = Flat(Line(skin, at, figure, "RightArm", "LeftArm"));
        return double.RadiansToDegrees(Math.Atan2(Double3.Dot(Double3.Cross(hips, shoulders), up), Double3.Dot(hips, shoulders)));

        Double3 Flat(Double3 line) => line - (up * Double3.Dot(line, up));
    }
}
