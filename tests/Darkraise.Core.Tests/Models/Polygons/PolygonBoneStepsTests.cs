using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>The steps that change bones, bend a mesh by them, cut pieces out and mark faces.</summary>
public sealed class PolygonBoneStepsTests
{
    // A chain along x, hip at 0, arm at 1, hand at 2, and a thumb and a finger that hang on the hand; a tail hangs on the hip.
    private static readonly PolygonBone[] Bones =
    [
        new("hip", -1, Vector3.Zero, Quaternion.Identity),
        new("arm", 0, new Vector3(1, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f)),
        new("hand", 1, new Vector3(2, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.4f)),
        new("thumb", 2, new Vector3(3, 1, 0), Quaternion.Identity),
        new("finger", 2, new Vector3(3, -1, 0), Quaternion.Identity),
        new("tail", 0, new Vector3(-1, 0, 0), Quaternion.Identity),
    ];

    private const int Hip = 0,
        Arm = 1,
        Hand = 2,
        Thumb = 3,
        Finger = 4,
        Tail = 5;

    [Theory]
    [InlineData(0.04f, 2)]
    [InlineData(0.06f, 1)]
    public void ADroppedBone_TakesThePiecesItCarriesMoreOfThanTheShare_AndHandsOnTheRest(float weight, int squares)
    {
        // One square goes whole with the hip; of the other each point goes with the tail a little.
        JointInfluences little = Two(Hip, 1 - weight, Tail, weight);
        PolygonMesh doll = Doll(4, _ => little);

        PolygonMesh left = Bone(drop: ["tail"], share: 0.05).Run(doll);

        left.Check();
        Assert.Equal(squares, left.Sizes.Length);
        Assert.Equal(["hip", "arm", "hand", "thumb", "finger"], left.Skin!.Bones.Select(bone => bone.Name));
        foreach (JointInfluences at in left.Skin.Weights.Span)
            Assert.Equal(1, WeightOf(at, Hip), 1e-6f);
    }

    [Fact]
    public void OfAPieceThatStays_ThePointsThatAreTheirsByAHalfGo_WithTheirFaces()
    {
        // A strip of ten squares; its last points go with the tail by a half, the ones before by a little less.
        PolygonMesh strip = Grid(10, 1);
        JointInfluences[] weights =
        [
            .. strip
                .Points.ToArray()
                .Select(at =>
                    at.X switch
                    {
                        10 => Two(Tail, .5f, Hip, .5f),
                        9 => Two(Tail, .49f, Hip, .51f),
                        _ => One(Hip),
                    }
                ),
        ];

        PolygonMesh left = Bone(drop: ["tail"], share: 0.2).Run(Rigged(strip, weights));

        Assert.Equal(9, left.Sizes.Length);
        Assert.Equal(20, left.Points.Length);
        Assert.Equal(9, left.Bounds().To.X);
        Assert.All(left.Skin!.Weights.ToArray(), at => Assert.Equal(1, WeightOf(at, Hip), 1e-6f));
    }

    [Fact]
    public void ADroppedBone_TakesAllThatHangOnIt()
    {
        PolygonMesh doll = Doll(4, _ => One(Finger));

        PolygonMesh left = Bone(drop: ["arm"]).Run(doll);

        Assert.Equal(1, left.Sizes.Length);
        Assert.Equal(["hip", "tail"], left.Skin!.Bones.Select(bone => bone.Name));
        Assert.Equal([-1, 0], left.Skin.Bones.Select(bone => bone.Parent));
    }

    [Fact]
    public void MergedWeights_AddUpOnTheNearestBoneAboveThatStays()
    {
        var all = new JointInfluences(Thumb, Finger, Hand, Arm, new Vector4(.4f, .3f, .2f, .1f));
        PolygonMesh doll = Doll(4, _ => all);

        PolygonMesh left = Bone(merge: ["hand"]).Run(doll);

        Assert.Equal(2, left.Sizes.Length);
        Assert.Equal(["hip", "arm", "tail"], left.Skin!.Bones.Select(bone => bone.Name));
        Assert.All(left.Skin.Weights.ToArray()[4..], at => Assert.Equal(1, WeightOf(at, Arm), 1e-6f));
    }

    [Fact]
    public void ABoneThatNoneIsAbove_LeavesItsPointsWithout()
    {
        PolygonBone[] two = [new("a", -1, default, Quaternion.Identity), new("b", -1, default, Quaternion.Identity)];
        PolygonMesh square = Grid(1, 1);
        PolygonMesh mesh = square.With(
            skin: new PolygonSkin { Bones = two, Weights = new[] { One(0), One(1), One(1), Two(0, .5f, 1, .5f) } }
        );

        PolygonSkin left = Bone(merge: ["b"]).Run(mesh).Skin!;

        Assert.Equal(2, left.Unweighted);
        Assert.Equal(One(0), left.Weights.Span[0]);
        Assert.Equal(1, WeightOf(left.Weights.Span[3], 0), 1e-6f);
    }

    [Fact]
    public void ABoneHungElsewhere_StaysWhereItIs_AndSoDoesWhatHangsOnIt()
    {
        PolygonSkin skin = Bone(parent: [("hand", "tail")]).Run(Doll(4, _ => One(Hand))).Skin!;

        Assert.Equal([-1, 0, Tail, Hand, Hand, 0], skin.Bones.Select(bone => bone.Parent));
        Assert.Equal(
            Bones.Select(bone => (bone.Name, bone.Place, bone.Turn)),
            skin.Bones.Select(bone => (bone.Name, bone.Place, bone.Turn))
        );
    }

    [Fact]
    public void Names_AreChangedAtOnce_AndTheNextPartKnowsTheNewOnes()
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1);
        PolygonSkin skin = Bone(
                rename: [("thumb", "finger"), ("finger", "thumb"), ("arm", "Arm")],
                parent: [("thumb", "Arm")],
                add: new PolygonNewBone("socket", "Arm", new Vector3(7, 8, 9), turn)
            )
            .Run(Doll(4, _ => One(Finger)))
            .Skin!;

        Assert.Equal(["hip", "Arm", "hand", "finger", "thumb", "tail", "socket"], skin.Bones.Select(bone => bone.Name));
        Assert.Equal([-1, 0, Arm, Hand, Arm, 0, Arm], skin.Bones.Select(bone => bone.Parent));
        Assert.Equal(new PolygonBone("socket", Arm, new Vector3(7, 8, 9), turn), skin.Bones[6]);
        Assert.Equal(One(Finger), skin.Weights.Span[4]);
    }

    [Theory]
    [InlineData(""" "rename": { "arm": "hand" } """, "rename.arm", "'hand' is there already")]
    [InlineData(""" "rename": { "thumb": "x", "finger": "x" } """, "rename.finger", "'x' is there already")]
    [InlineData(""" "rename": { "arn": "x" } """, "rename.arn", "nearest is 'arm'")]
    [InlineData(""" "drop": ["hat"] """, "drop[0]", "no bone named 'hat'")]
    [InlineData(""" "drop": ["hip"] """, "drop", "no bone would be left")]
    [InlineData(""" "drop": ["arm"], "merge": ["hand"] """, "merge[0]", "dropped already")]
    [InlineData(""" "drop": ["arm"], "parent": { "tail": "arm" } """, "parent.tail", "no bone named 'arm'")]
    [InlineData(""" "parent": { "arm": "thumb" } """, "parent.arm", "'thumb' hangs on it already")]
    [InlineData(""" "add": [{ "name": "arm", "at": [0,0,0] }] """, "add[0].name", "there already")]
    [InlineData(""" "add": [{ "name": "x", "parent": "y", "at": [0,0,0] }] """, "add[0].parent", "no bone named 'y'")]
    [InlineData(""" "share": 1.5 """, "share", "0 to 1")]
    public void WhatCannotBeDoneToTheBones_IsRefusedAtItsPlace_BeforeAnythingIsDone(string keys, string place, string said)
    {
        string bones = string.Join(
            ',',
            Bones.Select(bone =>
                $$"""{ "name": "{{bone.Name}}", "place": [0,0,0] {{(bone.Parent < 0 ? "" : $", \"parent\": \"{Bones[bone.Parent].Name}\"")}} }"""
            )
        );

        string message = Assert
            .Throws<MalformedFileException>(() =>
                Read(
                    $$"""{{Triangle}}, "bones": [{{bones}}], "steps": [{ "do": "turn", "degrees": 1 }, { "do": "bones", {{keys}} }]"""
                )
            )
            .Message;

        Assert.StartsWith($"steps[1].{place}: ", message);
        Assert.Contains(said, message);
    }

    [Fact]
    public void LaterSteps_KnowTheBonesAsTheOneBeforeLeftThem()
    {
        const string Hips = """ "bones": [{ "name": "hip", "place": [0,0,0] }] """;
        const string Renamed = """{ "do": "bones", "rename": { "hip": "Hips" } }""";
        PolygonMeshFile file = Read(
            $$"""{{Triangle}}, {{Hips}}, "steps": [{{Renamed}}, { "do": "pose", "turn": { "Hips": ["z", 5] } }]"""
        );

        Assert.Equal([new PolygonTurn("Hips", 'z', 5)], Assert.IsType<PoseStep>(file.Steps[1]).Turns);
        Assert.StartsWith(
            "steps[1].turn.hip: there is no bone of this name; the nearest is 'Hips'",
            Assert
                .Throws<MalformedFileException>(() =>
                    Read($$"""{{Triangle}}, {{Hips}}, "steps": [{{Renamed}}, { "do": "pose", "turn": { "hip": ["z", 5] } }]""")
                )
                .Message
        );
    }

    [Fact]
    public void AfterTheStep_CarriedTellsTheLargestShareOfAPieceEachBoneHas()
    {
        PolygonMesh doll = Doll(4, i => i == 0 ? One(Arm) : Two(Arm, .5f, Hand, .5f));
        var work = new PolygonWork(doll);
        Assert.Null(work.Carried);

        work.Do(Bone(rename: [("arm", "Arm")]));

        Assert.Equal(["hip", "Arm", "hand"], work.Carried!.Keys);
        Assert.Equal(1, work.Carried["hip"], 1e-6);
        Assert.Equal(2.5 / 4, work.Carried["Arm"], 1e-6);
        Assert.Equal(1.5 / 4, work.Carried["hand"], 1e-6);
    }

    [Theory]
    [InlineData("thumb")]
    [InlineData("hand thumb finger tip")]
    public void AnAim_TurnsTheLineToTheMiddleOfTheOthers_TheShortestWay(string with)
    {
        PolygonMesh doll = Bone(add: new PolygonNewBone("tip", "thumb", new Vector3(4, 2, 1), Quaternion.Identity))
            .Run(Doll(4, _ => One(Hand)));
        var to = new Vector3(0, -2, 1);
        string[] others = with.Split(' ');
        Vector3 before = Middle(doll.Skin!, others) - Bones[Arm].Place;

        PolygonMesh posed = new PoseStep([new PolygonAim("arm", others, to)], []).Run(doll);

        Vector3 after = Middle(posed.Skin!, others) - posed.Skin!.Bones[Arm].Place;
        Near(Bones[Arm].Place, posed.Skin.Bones[Arm].Place);
        Near(Vector3.Normalize(to) * before.Length(), after);
        // The shortest turn is about the one line that stands on both directions.
        Vector3 axis = Vector3.Normalize(Vector3.Cross(before, to));
        float angle = MathF.Acos(Vector3.Dot(Vector3.Normalize(before), Vector3.Normalize(to)));
        var turn = Quaternion.CreateFromAxisAngle(axis, angle);
        Same(turn * Bones[Arm].Turn, posed.Skin.Bones[Arm].Turn);
        Same(turn * Bones[Hand].Turn, posed.Skin.Bones[Hand].Turn);
        Assert.Equal(Bones[Tail], posed.Skin.Bones[Tail]);
        // The first square goes with the hip and stays, the second with the hand.
        Assert.Equal(doll.Points.ToArray()[..4], posed.Points.ToArray()[..4]);
        for (int i = 4; i < 8; i++)
            Near(Bones[Arm].Place + Vector3.Transform(doll.Points.Span[i] - Bones[Arm].Place, turn), posed.Points.Span[i]);
    }

    [Fact]
    public void AimsAndTurnsDownAChain_EachSeeWhatTheOneBeforeDid()
    {
        var pose = new PoseStep(
            [new("arm", ["hand"], Vector3.UnitZ), new("hand", ["thumb", "finger"], Vector3.UnitX)],
            [new("thumb", 'z', 90), new("arm", 'x', 180)]
        );

        PolygonMesh posed = pose.Run(Doll(4, _ => One(Thumb)));

        // Up by the arm, out by the hand; then half round about x through the arm's joint: down.
        PolygonBone[] bones = [.. posed.Skin!.Bones];
        Near(new Vector3(1, 0, -1), bones[Hand].Place);
        Near(new Vector3(2, 0, -1), (bones[Thumb].Place + bones[Finger].Place) / 2);
        Assert.Equal(Bones[Hip], bones[Hip]);
        // It is the rest from now on: to do nothing changes nothing, and a turn begins there.
        PolygonMesh again = new PoseStep([], []).Run(posed);
        Assert.Equal(posed.Points.ToArray(), again.Points.ToArray());
        PolygonMesh back = new PoseStep([], [new("arm", 'x', -180)]).Run(posed);
        Near(new Vector3(1, 0, 1), back.Skin!.Bones[Hand].Place);
    }

    [Fact]
    public void APosedPoint_LiesBetweenItsBones_AndItsNormalTurnsWithIt()
    {
        PolygonMesh doll = Doll(
            4,
            i =>
                i == 0 ? Two(Hip, .5f, Arm, .5f)
                : i == 1 ? default
                : One(Arm)
        );
        PolygonMesh dressed = doll.With(normals: Enumerable.Repeat(Vector3.UnitX, doll.Corners.Length).ToArray());

        PolygonMesh posed = new PoseStep([], [new("arm", 'z', 90)]).Run(dressed);

        Vector3 Turned(Vector3 at) => new(1 - at.Y, at.X - 1, at.Z);
        Vector3[] before = doll.Points.ToArray();
        Near((before[4] + Turned(before[4])) / 2, posed.Points.Span[4]);
        // No bone moves the next one.
        Assert.Equal(before[5], posed.Points.Span[5]);
        Near(Turned(before[6]), posed.Points.Span[6]);
        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 normal = doll.Corners.Span[corner] switch
            {
                < 4 or 5 => Vector3.UnitX,
                4 => Vector3.Normalize(new Vector3(1, 1, 0)),
                _ => Vector3.UnitY,
            };
            Near(normal, posed.Normals.Span[corner]);
        }
    }

    [Fact]
    public void AnAimStraightBack_IsATurnByHalf_AndOneWithoutADirectionIsRefused()
    {
        PolygonMesh doll = Doll(4, _ => One(Hand));

        PolygonMesh posed = new PoseStep([new("arm", ["hand"], -Vector3.UnitX)], []).Run(doll);

        Near(Vector3.Zero, posed.Skin!.Bones[Hand].Place);
        Assert.Equal(doll.Points.Length, posed.Points.Length);
        Assert.Contains("does not hang on", Refused(new("arm", ["tail"], Vector3.UnitX)));
        Assert.Contains("does not hang on", Refused(new("arm", ["arm"], Vector3.UnitX)));
        Assert.Contains("the nearest is 'hand'", Refused(new("arm", ["hands"], Vector3.UnitX)));
        PolygonMesh onOnePlace = Bone(add: new PolygonNewBone("x", "arm", Bones[Arm].Place, Quaternion.Identity)).Run(doll);
        Assert.Contains(
            "has no direction",
            Assert
                .Throws<MalformedFileException>(() => new PoseStep([new("arm", ["x"], Vector3.UnitX)], []).Run(onOnePlace))
                .Message
        );

        string Refused(PolygonAim aim) => Assert.Throws<MalformedFileException>(() => new PoseStep([aim], []).Run(doll)).Message;
    }

    [Theory]
    [InlineData(""" "aim": { "arm": { "with": [], "to": [1,0,0] } } """, "aim.arm.with", "1 to")]
    [InlineData(""" "aim": { "arm": { "with": ["hand"], "to": [0,0,0] } } """, "aim.arm.to", "no direction")]
    [InlineData(""" "aim": { "arm": { "with": ["hans"], "to": [0,0,1] } } """, "aim.arm.with[0]", "'hand'")]
    [InlineData(""" "aim": { "amr": { "with": ["hand"], "to": [0,0,1] } } """, "aim.amr", "'arm'")]
    [InlineData(""" "turn": { "arm": ["w", 3] } """, "turn.arm[0]", "\"x\"")]
    [InlineData(""" "turn": { "arm": ["x", 361] } """, "turn.arm[1]", "-360 to 360")]
    [InlineData(""" "rest": false """, "rest", "always")]
    public void AWrongPose_IsRefusedAtItsPlace(string keys, string place, string said)
    {
        const string Two =
            """ "bones": [{ "name": "arm", "place": [0,0,0] }, { "name": "hand", "parent": "arm", "place": [1,0,0] }] """;

        string message = Assert
            .Throws<MalformedFileException>(() => Read($$"""{{Triangle}}, {{Two}}, "steps": [{ "do": "pose", {{keys}} }]"""))
            .Message;

        Assert.StartsWith($"steps[0].{place}: ", message);
        Assert.Contains(said, message);
    }

    [Theory]
    [InlineData("""{ "do": "bones" }""", "steps[0]: the mesh has no bones")]
    [InlineData("""{ "do": "pose" }""", "steps[0]: the mesh has no bones")]
    [InlineData("""{ "do": "mark", "as": "a" }""", "steps[0]: it has to say which faces")]
    [InlineData("""{ "do": "mark", "as": "a", "materials": ["b"] }""", "steps[0].materials[0]: ")]
    [InlineData("""{ "do": "mark", "as": "a", "materials": ["a"], "by": "x" }""", "steps[0].by: \"share\" or \"main\"")]
    [InlineData("""{ "do": "mark", "as": "a", "rects": [[0,0,1,1]] }""", "steps[0]: there is no UV layer")]
    [InlineData("""{ "do": "cut", "rects": [[0,0,1,1]] }""", "steps[0]: there is no UV layer")]
    [InlineData(
        """{ "do": "mark", "as": "a", "materials": ["a"] }, { "do": "mark", "as": "a", "materials": ["a"] }""",
        "steps[1].as: another mark"
    )]
    public void AStepTheMeshHasNothingFor_IsRefused(string steps, string said) =>
        Assert.StartsWith(
            said,
            Assert.Throws<MalformedFileException>(() => Read($$"""{{Triangle}}, "steps": [{{steps}}]""")).Message
        );

    [Theory]
    [InlineData("[0.5, 0, 0.5, 1]")]
    [InlineData("[0, 1, 1, 0]")]
    [InlineData("[0, 0, 1]")]
    public void ARectangleWithoutArea_IsRefused(string rect) =>
        Assert.StartsWith(
            "steps[0].rects[0]: ",
            Assert
                .Throws<MalformedFileException>(() => Read($$"""{{Leaf}}, "steps": [{ "do": "cut", "rects": [{{rect}}] }]"""))
                .Message
        );

    [Fact]
    public void ACut_TakesWholePiecesAlone_AndCountsFromTheUpperLeft()
    {
        // Three strips of two squares: one in the upper left of the sheet, one half in it, one below it.
        PolygonMesh strip = Grid(2, 1);
        PolygonMesh three = Together(strip, Scaled(strip, 1, new Vector3(0, 5, 0)), Scaled(strip, 1, new Vector3(0, 10, 0)));
        Vector2[] corner = [new(0, 0), new(.1f, 0), new(.1f, .1f), new(0, .1f)];
        Vector2[] uvs =
        [
            .. new Vector2[]
            {
                new(.1f, .8f),
                new(.3f, .8f),
                new(.1f, .8f),
                new(.7f, .8f),
                new(.1f, .1f),
                new(.3f, .1f),
            }.SelectMany(at => corner.Select(c => at + c)),
        ];

        PolygonMesh cut = new CutStep([new(0, 0, .5, .5)]).Run(With(three, uvs));

        cut.Check();
        Assert.Equal(4, cut.Sizes.Length);
        Assert.Equal([5f, 6, 10, 11], cut.Points.ToArray().Select(at => at.Y).Distinct().Order());
        // Two rectangles do not take together what lies half in one and half in the other.
        Assert.Equal(4, new CutStep([new(0, 0, .5, .5), new(.5, 0, 1, .5)]).Run(With(three, uvs)).Sizes.Length);
        // The right and the lower side are not in it, the left and the upper one are.
        Vector2[] exact =
        [
            .. Enumerable.Range(0, 6).SelectMany(_ => new Vector2[] { new(.25f, .5f), new(.5f, .5f), new(.5f, 1), new(.25f, 1) }),
        ];
        Assert.Equal(6, new CutStep([new(.25, 0, .5, 1)]).Run(With(three, exact)).Sizes.Length);
        Assert.Equal(6, new CutStep([new(.25, 0, 1, .5)]).Run(With(three, exact)).Sizes.Length);
        Assert.Throws<MalformedFileException>(() => new CutStep([new(.25, 0, .75, .75)]).Run(With(three, exact)));
    }

    [Fact]
    public void AMark_TakesFacesByEachRule_AndByTwoAtOnce()
    {
        // Four squares in a row with points 0 to 4: arm, arm, half arm and half hand with a little more hand, hand, thumb.
        PolygonMesh row = Grid(4, 1);
        JointInfluences[] at = [One(Arm), One(Arm), Two(Arm, .45f, Hand, .55f), One(Hand), One(Thumb)];
        PolygonMesh mesh = Rigged(row, [.. at, .. at])
            .With(
                materials: [new("a", Vector3.One), new("b", Vector3.One)],
                uvs: [new("UVMap", row.Corners.ToArray().Select(point => new Vector2(point % 5 / 4f, point / 5 / 2f)).ToArray())]
            );
        mesh = Painted(mesh, [0, 1, 0, 1]);

        // On the mean of its corners: 1, 0.725, 0.225, 0 with the arm.
        Marked([true, true, false, false], new MarkStep("m") { Bones = ["arm"] });
        Marked([true, false, false, false], new MarkStep("m") { Bones = ["arm"], By = PolygonFaceRule.Main });
        Marked([true, true, true, true], new MarkStep("m") { Bones = ["arm"], Below = true });
        // A half is not over a half.
        Marked([false, false, true, false], new MarkStep("m") { Bones = ["hand"] });
        Marked([false, false, true, false], new MarkStep("m") { Bones = ["hand"], By = PolygonFaceRule.Main });
        Marked(
            [false, false, true, true],
            new MarkStep("m")
            {
                Bones = ["hand"],
                By = PolygonFaceRule.Main,
                Below = true,
            }
        );
        Marked([false, false, true, true], new MarkStep("m") { Bones = ["hand", "thumb"] });
        Marked([false, true, false, true], new MarkStep("m") { Materials = ["b"] });
        Marked([true, false, true, false], new MarkStep("m") { Without = ["b"] });
        Marked([true, false, false, false], new MarkStep("m") { Rects = [new(0, .5, .3, 1.1)] });
        Marked([true, false, false, true], new MarkStep("m") { Rects = [new(0, .5, .3, 1.1), new(.7, .5, 1.1, 1.1)] });
        Marked([false, true, false, false], new MarkStep("m") { Bones = ["arm"], Materials = ["b"] });
        Marked([true, false, false, false], new MarkStep("m") { Bones = ["arm"], Without = ["b"] });
        Marked(
            [false, false, false, true],
            new MarkStep("m")
            {
                Bones = ["arm"],
                Below = true,
                Materials = ["b"],
                Rects = [new(.7, .5, 1.1, 1.1)],
            }
        );

        void Marked(bool[] expected, MarkStep step)
        {
            PolygonMark mark = Assert.Single(step.Run(mesh).Marks);
            Assert.Equal("m", mark.Name);
            Assert.Equal(expected, mark.Faces.ToArray());
        }
    }

    [Fact]
    public void TheSteps_WrittenAndReadAgain_AreTheSame()
    {
        const string Steps = """
            { "do": "bones", "drop": ["c"], "share": 0.1, "merge": ["d"], "rename": { "b": "B" }, "parent": { "e": "B" },
              "add": [{ "name": "f", "parent": "B", "at": [1,2,3], "turn": [0,0,0.6,0.8] }, { "name": "g", "at": [0,0,0] }] },
            { "do": "cut", "rects": [[0.125,0.25,0.5,0.75], [0.1,0.2,0.3,0.4]] },
            { "do": "pose", "aim": { "a": { "with": ["B", "e"], "to": [0,0,-1] } }, "turn": { "B": ["y", -12.5] }, "rest": true },
            { "do": "mark", "as": "x", "bones": ["B"], "below": true, "by": "main", "materials": ["green"], "rects": [[0,0,1,1]] },
            { "do": "mark", "as": "y", "without": ["green"] }
            """;
        string bones = string.Join(
            ',',
            "abcde".Select(name =>
                $$"""{ "name": "{{name}}", "place": [0,0,0] {{(name == 'a' ? "" : ", \"parent\": \"a\"")}} }"""
            )
        );
        PolygonMeshFile file = Read($$"""{{Leaf}}, "bones": [{{bones}}], "steps": [{{Steps}}]""");

        byte[] written = Write(file);
        PolygonMeshFile again = PolygonMeshFile.Read(written);

        Assert.Equal(written, Write(again));
        var step = Assert.IsType<BonesStep>(again.Steps[0]);
        Assert.Equal(["c"], step.Drop);
        Assert.Equal(.1, step.Share);
        Assert.Equal(["d"], step.Merge);
        Assert.Equal([KeyValuePair.Create("b", "B")], step.Rename);
        Assert.Equal([KeyValuePair.Create("e", "B")], step.Parent);
        Assert.Equal(
            [
                new PolygonNewBone("f", "B", new Vector3(1, 2, 3), new Quaternion(0, 0, .6f, .8f)),
                new PolygonNewBone("g", null, default, Quaternion.Identity),
            ],
            step.Add
        );
        Assert.Equal([new(.125, .25, .5, .75), new(.1, .2, .3, .4)], Assert.IsType<CutStep>(again.Steps[1]).Rects);
        var pose = Assert.IsType<PoseStep>(again.Steps[2]);
        Assert.Equal("a", Assert.Single(pose.Aims).Bone);
        Assert.Equal(["B", "e"], pose.Aims[0].With);
        Assert.Equal(-Vector3.UnitZ, pose.Aims[0].To);
        Assert.Equal([new("B", 'y', -12.5)], pose.Turns);
        var mark = Assert.IsType<MarkStep>(again.Steps[3]);
        Assert.Equal(("x", true, PolygonFaceRule.Main), (mark.As, mark.Below, mark.By));
        Assert.Equal(["B"], mark.Bones);
        Assert.Equal(["green"], mark.Materials);
        Assert.Equal([new(0, 0, 1, 1)], mark.Rects);
        Assert.Equal(["green"], Assert.IsType<MarkStep>(again.Steps[4]).Without);
    }

    [Fact]
    public void WhatIsMoreThanAllowed_IsRefused()
    {
        PolygonMesh doll = Doll(4, _ => One(Hand));
        var few = new PolygonLimits { MaxBones = 6, MaxMarks = 1 };

        Assert.Contains(
            "7 bones, allowed are 6",
            Assert
                .Throws<MalformedFileException>(() =>
                    Bone(add: new PolygonNewBone("x", null, default, Quaternion.Identity)).Run(doll, few)
                )
                .Message
        );
        PolygonMesh one = new MarkStep("a") { Materials = ["a"] }.Run(doll, few);
        Assert.Throws<ModelLimitExceededException>(() => new MarkStep("b") { Materials = ["a"] }.Run(one, few));
        Assert.Throws<MalformedFileException>(() => new MarkStep("a") { Materials = ["a"] }.Run(one));
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        foreach (
            PolygonStep step in new PolygonStep[]
            {
                Bone(drop: ["tail"]),
                new PoseStep([], []),
                new CutStep([new(0, 0, 1, 1)]),
                new MarkStep("m") { Bones = ["arm"] },
            }
        )
        {
            PolygonMesh mesh = With(doll, new Vector2[doll.Corners.Length]).With(skin: doll.Skin);
            Assert.Throws<OperationCanceledException>(() => step.Run(mesh, cancellationToken: stopped.Token));
        }
    }

    /// <summary>Two squares apart: the first goes whole with the hip, the second as it is told point by point.</summary>
    private static PolygonMesh Doll(int points, Func<int, JointInfluences> weights)
    {
        PolygonMesh square = Grid(1, 1);
        return Rigged(
            Together(square, Scaled(square, 1, new Vector3(2, 0.5f, 0.25f))),
            [.. Enumerable.Repeat(One(Hip), 4), .. Enumerable.Range(0, points).Select(weights)]
        );
    }

    private static PolygonMesh Rigged(PolygonMesh mesh, JointInfluences[] weights) =>
        mesh.With(skin: new PolygonSkin { Bones = Bones, Weights = weights });

    private static PolygonMesh Painted(PolygonMesh mesh, int[] materials) =>
        new()
        {
            Name = mesh.Name,
            Points = mesh.Points,
            Sizes = mesh.Sizes,
            Corners = mesh.Corners,
            Materials = mesh.Materials,
            FaceMaterials = materials,
            Uvs = mesh.Uvs,
            Skin = mesh.Skin,
        };

    private static BonesStep Bone(
        string[]? drop = null,
        double share = 0.05,
        string[]? merge = null,
        (string, string)[]? rename = null,
        (string, string)[]? parent = null,
        params PolygonNewBone[] add
    ) => new(drop ?? [], share, merge ?? [], Pairs(rename), Pairs(parent), add);

    private static KeyValuePair<string, string>[] Pairs((string From, string To)[]? pairs) =>
        [.. (pairs ?? []).Select(pair => KeyValuePair.Create(pair.From, pair.To))];

    private static JointInfluences One(int bone) => new((ushort)bone, 0, 0, 0, Vector4.UnitX);

    private static JointInfluences Two(int a, float weightA, int b, float weightB) =>
        new((ushort)a, (ushort)b, 0, 0, new Vector4(weightA, weightB, 0, 0));

    private static float WeightOf(JointInfluences at, int bone) =>
        (at.Joint0 == bone ? at.Weights.X : 0)
        + (at.Joint1 == bone ? at.Weights.Y : 0)
        + (at.Joint2 == bone ? at.Weights.Z : 0)
        + (at.Joint3 == bone ? at.Weights.W : 0);

    private static Vector3 Middle(PolygonSkin skin, string[] names) =>
        names.Select(name => skin.Bones.Single(bone => bone.Name == name).Place).Aggregate((a, b) => a + b) / names.Length;

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 2e-6f, $"{expected} expected, {actual} is there");

    /// <summary>One turn; it is the same with all four numbers negated.</summary>
    private static void Same(Quaternion expected, Quaternion actual) =>
        Assert.True(
            MathF.Min((expected - actual).Length(), (expected + actual).Length()) < 2e-6f,
            $"{expected} expected, {actual} is there"
        );
}
