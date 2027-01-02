using System.Numerics;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Polygons;
using Darkraise.Models.Rigging;
using Darkraise.Tests.Models.Rigging;
using static Darkraise.Tests.Models.Polygons.Polygons;
using BuiltFigures = Darkraise.Tests.Models.Building.Figures;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Clips made from typed poses.</summary>
public sealed class AnimateStepTests
{
    [Fact]
    public void AKey_IsMetExactly_AndBetweenTwoNothingGoesPastEither()
    {
        PolygonMesh mesh = Mesh(new TwoLegs());
        PoseKey[] keys = [Turned(0, 0), Turned(0.2, 40), Turned(0.3, 41), Turned(0.8, -20), Turned(1, -20)];

        PolygonClip clip = new AnimateStep("nod", 2, keys).Run(mesh).Clips.Single();

        Assert.Equal(("nod", 30, 61), (clip.Name, clip.Rate, clip.Frames));
        double[] lean = [.. Turns(mesh, clip, "Head").Select(turn => double.RadiansToDegrees(2 * Math.Atan2(turn.X, turn.W)))];
        foreach (PoseKey key in keys)
            Assert.Equal(key.Turn[0].Value.X, lean[(int)Math.Round(key.At * 60)], 3);
        for (int frame = 1; frame < 61; frame++)
        {
            PoseKey next = keys.First(key => key.At * 60 >= frame - 1e-9);
            PoseKey last = keys.Last(key => key.At * 60 < frame - 1e-9);
            (double a, double b) = (last.Turn[0].Value.X, next.Turn[0].Value.X);
            Assert.InRange(lean[frame], Math.Min(a, b) - 1e-3, Math.Max(a, b) + 1e-3);
            // It goes on the way of its two keys, never back.
            Assert.True((b - a) * (lean[frame] - lean[frame - 1]) >= -1e-3);
        }

        static PoseKey Turned(double at, float degrees) =>
            new(at) { Turn = [KeyValuePair.Create("Head", new Vector3(degrees, 0, 0))] };
    }

    [Fact]
    public void WhatAKeyDoesNotName_GoesOnToTheNextOneThatDoes()
    {
        PolygonMesh mesh = Mesh(new TwoLegs());

        PolygonClip clip = new AnimateStep(
            "made",
            1,
            [
                new(0) { Hips = default(Vector3) },
                new(0.5) { Turn = [KeyValuePair.Create("Head", new Vector3(0, 0, 30))] },
                new(1) { Hips = new Vector3(0, 0, -0.2f) },
            ]
        )
            .Run(mesh)
            .Clips.Single();

        Double3[] hips = Way(mesh, clip, "Hips");
        double leg = 0.45 + 0.4205;
        Assert.Equal(1 - (0.1 * leg), hips[15].Z, 3);
        Assert.Equal(1 - (0.2 * leg), hips[30].Z, 3);
        // The one key there is of the head holds from the beginning to the end.
        Assert.All(Turns(mesh, clip, "Head"), turn => Assert.Equal(30, turn.Angle, 3));
    }

    [Fact]
    public void ALoop_EndsAsItBegins_AndGoesOnThroughItsSeam()
    {
        PolygonMesh mesh = Mesh(new TwoLegs());
        PoseKey[] keys = [Up(0.1, 0), Up(0.6, -0.2f)];

        PolygonClip loop = new AnimateStep("made", 1, keys) { Loop = true }
            .Run(mesh)
            .Clips.Single();
        PolygonClip once = new AnimateStep("made", 1, keys).Run(mesh).Clips.Single();

        (double[] round, double[] straight) = (Heights(loop), Heights(once));
        Assert.Equal(round[0], round[30]);
        Assert.Equal(1, round[3], 3);
        Assert.InRange(round[0], round[28], round[2]);
        Assert.True(round[0] < 0.999);
        // One that runs once stands still before its first key and behind its last.
        Assert.Equal(1, straight[0], 5);
        Assert.Equal(straight[18], straight[30], 5);

        double[] Heights(PolygonClip clip) => [.. Way(mesh, clip, "Hips").Select(at => at.Z)];
        static PoseKey Up(double at, float up) => new(at) { Hips = new Vector3(0, 0, up) };
    }

    [Fact]
    public void Mirror_BringsTheOtherHalf_WithLeftAndRightExchanged()
    {
        PolygonMesh mesh = Mesh(new TwoLegs());
        var step = new AnimateStep(
            "made",
            1,
            [
                new(0)
                {
                    Hips = new Vector3(0.05f, 0, -0.1f),
                    Turn = [KeyValuePair.Create("spine", new Vector3(5, 6, 20))],
                    Aim =
                    [
                        KeyValuePair.Create("LeftArm", new Vector3(0.5f, -0.4f, -1)),
                        KeyValuePair.Create("RightArm", new Vector3(-0.3f, 0.6f, -1)),
                    ],
                    Feet =
                    [
                        KeyValuePair.Create("Left", new PoseFoot(new(0, 0.3f, 0.05f), 30)),
                        KeyValuePair.Create("Right", new PoseFoot(new(0, -0.3f, 0), -10)),
                    ],
                },
                new(0.25) { Hips = new Vector3(0, 0, 0) },
            ]
        )
        {
            Loop = true,
            Mirror = true,
        };

        PolygonClip clip = step.Run(mesh).Clips.Single();

        foreach (string bone in (string[])["Hips", "Head", "LeftHand", "RightHand", "LeftFoot", "RightLeg"])
        {
            string other =
                bone.StartsWith("Left", StringComparison.Ordinal) ? "Right" + bone[4..]
                : bone.StartsWith("Right", StringComparison.Ordinal) ? "Left" + bone[5..]
                : bone;
            (Double3[] one, Double3[] two) = (Way(mesh, clip, bone), Way(mesh, clip, other));
            for (int frame = 0; frame <= 15; frame++)
                Assert.InRange((new Double3(-one[frame].X, one[frame].Y, one[frame].Z) - two[frame + 15]).Length(), 0, 1e-5);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Limbs_PointWhereTheyAreAimed_AndFeetAreWhereTheyArePut(bool hasTwist)
    {
        var figure = new TwoLegs(ArmsDown: 40, HasTwist: hasTwist);
        PolygonMesh mesh = Mesh(figure);
        var arm = new Vector3(0.4f, -0.3f, 0.8f);
        var fore = new Vector3(0, -1, 0.2f);
        var foot = new PoseFoot(new Vector3(0.1f, -0.35f, 0.2f), 25);
        PoseKey[] keys =
        [
            .. ((double[])[0, 1]).Select(at => new PoseKey(at)
            {
                Hips = new Vector3(0, 0, -0.1f),
                Turn = [KeyValuePair.Create("spine", new Vector3(10, 0, -30))],
                Aim =
                [
                    KeyValuePair.Create("LeftArm", arm),
                    KeyValuePair.Create("LeftForeArm", fore),
                    KeyValuePair.Create("LeftHand", fore),
                ],
                Feet = [KeyValuePair.Create("Left", foot)],
            }),
        ];

        PolygonClip clip = new AnimateStep("made", 0.5, keys).Run(mesh).Clips.Single();

        Double3 At(string bone) => Way(mesh, clip, bone)[7];
        Near(new Double3(arm).Unit(), (At("LeftForeArm") - At("LeftArm")).Unit());
        Near(new Double3(fore).Unit(), (At("LeftHand") - At("LeftForeArm")).Unit());
        Near(new Double3(fore).Unit(), (At("LeftHandMiddle1") - At("LeftHand")).Unit());
        double leg = 0.45 + (new Double3(0, 0.02, -0.42).Length());
        // It rolls and does not slide: the toes stay flat where the flat foot has them, and so does their joint.
        Double3 ball = new Double3(0.1, -0.12, 0) + (new Double3(foot.At) * leg);
        Near(ball + new Double3(0, 0, 0.02), At("LeftToeBase"));
        Double3 toe = At("LeftToeBase") - At("LeftFoot");
        Near(DoubleTurn.About('x', 25).Turned(new Double3(0, -0.14, -0.06)), toe);
        Assert.Equal(0.45, (At("LeftLeg") - At("LeftUpLeg")).Length(), 4);
        // The knee is in front of the line from hip to ankle; the other foot stands where it stood, with a bent knee.
        Assert.True(At("LeftLeg").Y < (At("LeftUpLeg").Y + At("LeftFoot").Y) / 2);
        Near(new Double3(-0.1, 0.02, 0.08), At("RightFoot"));
        Assert.True(At("RightLeg").Y < -0.05);
        // The spine took the turn as a whole.
        DoubleTurn trunk = Turns(mesh, clip, "Spine3")[7];
        Assert.Equal(0, (trunk * (DoubleTurn.About('z', -30) * DoubleTurn.About('x', 10)).Back).Angle, 1);

        static void Near(Double3 want, Double3 got) => Assert.InRange((want - got).Length(), 0, 1e-4);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.15)]
    [InlineData(-0.05)]
    public void AFootThatIsUnderItsHip_LiftsItsShinStraightBack_HoweverWideTheFigureStands(double wide)
    {
        PolygonSkin narrow = new TwoLegs().Skin();
        PolygonMesh mesh = TwoLegs.Body(
            new PolygonSkin
            {
                Armature = narrow.Armature,
                Weights = narrow.Weights,
                Bones =
                [
                    .. narrow.Bones.Select(bone =>
                        bone.Name.EndsWith("Foot", StringComparison.Ordinal)
                        || bone.Name.EndsWith("ToeBase", StringComparison.Ordinal)
                            ? bone with
                            {
                                Place = bone.Place + new Vector3(Math.Sign(bone.Place.X) * (float)wide, 0, 0),
                            }
                            : bone
                    ),
                ],
            }
        );
        PoseKey Key(double at, double left, double right) =>
            new(at)
            {
                Feet =
                [
                    new("Left", new PoseFoot(new Vector3(0, 0.4f, 0.4f), 60) { Under = left }),
                    new("Right", new PoseFoot(default, 0) { Under = right }),
                ],
            };

        PolygonClip clip = new AnimateStep("made", 1, [Key(0, 1, 0), Key(1, 0, 0.5)]).Run(mesh).Clips.Single();

        Double3[] left = Way(mesh, clip, "LeftFoot");
        Double3[] right = Way(mesh, clip, "RightFoot");
        Assert.Equal(0.1, left[0].X, 4);
        Assert.Equal(0.1 + wide, left[^1].X, 4);
        Assert.Equal(-0.1 - wide, right[0].X, 4);
        Assert.Equal(-0.1 - (wide / 2), right[^1].X, 4);
        // From the front the shin hangs from the knee and does not swing outwards.
        Assert.InRange(left[0].X - Way(mesh, clip, "LeftLeg")[0].X, -0.06, 0.001);
    }

    /// <summary>On a level leg hips and foot both look along it: toes that point up keep its knee up.</summary>
    [Theory]
    [InlineData(1.0, -40)]
    [InlineData(1.0, -80)]
    [InlineData(1.1, -80)]
    public void AKneeStaysUp_OnALevelLegWithItsToesUp(double up, double pitch)
    {
        PolygonMesh mesh = Mesh(new TwoLegs());
        double leg = 0.45 + 0.4205;
        KeyValuePair<string, PoseFoot> kick = KeyValuePair.Create(
            "Left",
            new PoseFoot(new Vector3(0, -0.75f, (float)up), pitch) { Under = 1 }
        );

        PolygonClip clip = new AnimateStep("made", 1, [new(0) { Feet = [kick] }, new(1) { Feet = [kick] }])
            .Run(mesh)
            .Clips.Single();

        Double3 hip = Way(mesh, clip, "LeftUpLeg")[0];
        Double3 ankle = Way(mesh, clip, "LeftFoot")[0];
        Double3 knee = Way(mesh, clip, "LeftLeg")[0] - ((hip + ankle) * 0.5);
        string where = $"ankle {(ankle - hip).Z / leg:0.00} up, knee {knee.X / leg:0.00} beside, {knee.Z / leg:0.00} up";
        Assert.True(knee.Z > 0.2 * leg && Math.Abs(knee.X) < 0.12 * leg, where);
    }

    /// <summary>Toes that hang down look along the leg: they say nothing about where the knee goes.</summary>
    [Fact]
    public void AKneeStaysBeforeItsLeg_HoweverFarTheToesHangDown()
    {
        PolygonMesh mesh = Mesh(new TwoLegs());
        var step = new AnimateStep("made", 1, [Hanging(0, 0.6f), Hanging(1, -0.6f)]);

        PolygonClip clip = step.Run(mesh).Clips.Single();

        double leg = 0.45 + 0.4205;
        foreach (string side in FigureBones.Sides)
        {
            Double3[] hips = Way(mesh, clip, side + "UpLeg");
            Double3[] knees = Way(mesh, clip, side + "Leg");
            Double3[] ankles = Way(mesh, clip, side + "Foot");
            for (int frame = 0; frame < clip.Frames; frame++)
            {
                Double3 knee = knees[frame] - ((hips[frame] + ankles[frame]) * 0.5);
                Assert.True(Math.Abs(knee.X) < 0.1 * leg, $"{side}, frame {frame}: {knee.X / leg:0.00} leg lengths beside");
                Assert.True(knee.Y < 0, $"{side}, frame {frame}: {knee.Y / leg:0.00} leg lengths behind");
            }
        }

        static PoseKey Hanging(double at, float back) =>
            new(at)
            {
                Feet =
                [
                    .. FigureBones.Sides.Select(side =>
                        KeyValuePair.Create(side, new PoseFoot(new Vector3(0, back, 0.4f), 80) { Under = 1 })
                    ),
                ],
            };
    }

    [Theory]
    [InlineData(1, 30, "LeftToeBase")]
    [InlineData(1, 60, "LeftToeBase")]
    [InlineData(0.5, -25, "LeftFoot")]
    [InlineData(2, 0, "LeftFoot")]
    public void AFootRollsOverItsBallOrItsHeel_AndIsAsHighAsItIsPut(double tall, double pitch, string over)
    {
        PolygonMesh mesh = TwoLegs.Body(new TwoLegs(Tall: tall).Skin());
        PoseFoot[] ways = [new(new Vector3(0, -0.2f, 0), pitch), new(new Vector3(0, 0.1f, 0.15f), pitch)];
        PoseKey[] keys =
        [
            .. ways.Select((way, i) => new PoseKey(i) { Hips = new(0, 0, -0.15f), Feet = [KeyValuePair.Create("Left", way)] }),
        ];

        PolygonClip clip = new AnimateStep("roll", 0.5, keys).Run(mesh).Clips.Single();

        PolygonSkin skin = mesh.Skin!;
        double leg = tall * (0.45 + new Double3(0, 0.02, -0.42).Length());
        var frames = new ClipFrames(skin, clip);
        foreach ((int frame, PoseFoot way) in new[] { (0, ways[0]), (15, ways[1]) })
        {
            frames.Take(frame);
            Double3 put = new Double3(way.At) * leg;
            double lowest = new[] { "LeftFoot", "LeftToeBase" }
                .Select(name => skin.Number(name))
                .SelectMany(bone =>
                    Enumerable.Range(3 * bone, 3).Select(point => frames.Moved(bone, new Double3(mesh.Points.Span[point])).Z)
                )
                .Min();
            Assert.Equal(put.Z, lowest, 4);
            // The ball stays where it is; the heel is the point of the sole that is farthest back.
            int one = skin.Number(over);
            Vector3 rest = skin.Bones[one].Place with { Z = 0 };
            Vector3 pivot = over == "LeftFoot" ? rest + new Vector3(0, 0.02f, 0) : rest;
            Double3 off = frames.Moved(one, new Double3(pivot)) - new Double3(pivot) - put;
            Assert.InRange(new Double3(off.X, off.Y, 0).Length(), 0, over == "LeftFoot" ? 1e-4 : 0.02 * tall);
        }
    }

    [Fact]
    public void ALegThatIsAimed_IsNotHeldByItsFoot_AndAFootOutOfReachIsTold()
    {
        PolygonMesh mesh = Mesh(new TwoLegs());
        var kick = new Vector3(0, -1, 0.1f);
        var work = new PolygonWork(mesh);

        work.Do(
            new AnimateStep(
                "kick",
                1,
                [
                    .. ((double[])[0, 1]).Select(at => new PoseKey(at)
                    {
                        Aim = [KeyValuePair.Create("RightUpLeg", kick), KeyValuePair.Create("RightLeg", kick)],
                    }),
                ]
            )
        );
        Assert.Empty(work.Notes);
        work.Do(
            new AnimateStep(
                "far",
                1,
                [new(0), new(0.5) { Feet = [KeyValuePair.Create("Left", new PoseFoot(new Vector3(0, -2, 0), 0))] }, new(1)]
            )
        );

        PolygonClip clip = work.Mesh.Clips[0];
        Double3 way = Way(mesh, clip, "RightFoot")[10] - Way(mesh, clip, "RightLeg")[10];
        Assert.InRange((way.Unit() - new Double3(kick).Unit()).Length(), 0, 1e-4);
        work.Do(
            new AnimateStep(
                "grab",
                1,
                [
                    new(0) { Grip = [KeyValuePair.Create("Left", 1.0)] },
                    new(1) { Turn = [KeyValuePair.Create("LeftHandThumb1", new Vector3(1, 0, 0))] },
                ]
            )
        );
        Assert.Equal(2, work.Notes.Count);
        Assert.Equal(
            "the clip 'grab' moves what the mesh has no bones for: LeftHandThumb1, the grip of LeftHand, which has no fingers that show its palm",
            work.Notes[1]
        );
        string note = work.Notes[0];
        Assert.Contains("'far' asks the left foot for a place that its leg does not reach", note);
        Assert.Equal(
            0.45,
            (Way(mesh, work.Mesh.Clips[1], "LeftLeg")[15] - Way(mesh, work.Mesh.Clips[1], "LeftUpLeg")[15]).Length(),
            4
        );
    }

    [Fact]
    public void AMovedClipWithoutFingers_ClosesTheHandsAsTheTypedOneDoes()
    {
        PolygonSkin skin = WithThumbs(new TwoLegs(ArmsDown: 45).Skin());
        PolygonMesh mesh = TwoLegs.Mesh(skin);
        ClipSource bare = new TwoLegs(ArmsDown: 20, HasFingers: false).Clip(
            3,
            (role, frame) => role == "LeftArm" ? DoubleTurn.About('x', 30 * frame) : null
        );
        ClipSource handed = new TwoLegs(ArmsDown: 20).Clip(3, (_, _) => null);

        PolygonClip closed = new ClipStep(bare, "a", ClipWay.Moved) { Grip = 0.6 }
            .Run(mesh)
            .Clips.Single();
        PolygonClip open = new ClipStep(bare, "a", ClipWay.Moved).Run(mesh).Clips.Single();
        PolygonClip typed = new AnimateStep(
            "b",
            1,
            [.. ((double[])[0, 1]).Select(at => new PoseKey(at) { Grip = [new("Left", 0.6), new("Right", 0.6)] })]
        )
            .Run(mesh)
            .Clips.Single();

        foreach (string side in FigureBones.Sides)
        {
            foreach (string finger in (string[])["HandMiddle1", "HandMiddle3", "HandThumb1"])
            {
                (int hand, int bone) = (skin.Number(side + "Hand"), skin.Number(side + finger));
                for (int frame = 0; frame < 3; frame++)
                    Assert.InRange((OnHand(closed, frame, hand, bone) * OnHand(typed, 0, hand, bone).Back).Angle, 0, 0.05);
                Assert.DoesNotContain(open.Motions, motion => motion.Bone == bone);
            }
        }

        // Fingers that the clip has are its own.
        PolygonClip own = new ClipStep(handed, "a", ClipWay.Moved).Run(mesh).Clips.Single();
        PolygonClip same = new ClipStep(handed, "a", ClipWay.Moved) { Grip = 1 }
            .Run(mesh)
            .Clips.Single();
        Assert.Equal(own.Motions.Select(motion => motion.Bone), same.Motions.Select(motion => motion.Bone));
        Assert.Throws<MalformedFileException>(() => new ClipStep(bare, "a", ClipWay.AsItIs) { Grip = 1 }.Run(mesh));

        DoubleTurn OnHand(PolygonClip clip, int frame, int hand, int bone)
        {
            var frames = new ClipFrames(skin, clip);
            frames.Take(frame);
            return frames.Turns[hand].Back * frames.Turns[bone];
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    public void AGrip_ClosesTheFingersToThePalm(double armsDown)
    {
        // The palm of an arm that is stretched aside looks down; without a thumb or a second finger nobody can tell.
        PolygonSkin skin = WithThumbs(new TwoLegs(ArmsDown: armsDown).Skin());
        PolygonMesh mesh = TwoLegs.Mesh(skin);
        PoseKey[] keys = [new(0) { Grip = Both(0) }, new(1) { Grip = Both(1) }];

        PolygonClip clip = new AnimateStep("grab", 1, keys).Run(mesh).Clips.Single();

        foreach (string side in FigureBones.Sides)
        {
            Double3 tip(int frame) => Way(mesh, clip, side + "HandMiddle3")[frame] - Way(mesh, clip, side + "HandMiddle1")[frame];
            (Double3 open, Double3 closed) = (tip(0), tip(30));
            double sign = side == "Left" ? 1 : -1;
            (double sin, double cos) = Math.SinCos(double.DegreesToRadians(armsDown));
            var palm = new Double3(-sign * sin, 0, -cos);
            Assert.InRange((open.Unit() - new Double3(sign * cos, 0, -sin)).Length(), 0, 1e-4);
            Assert.True(Double3.Dot(closed, palm) > 0.8 * closed.Length());
        }

        static KeyValuePair<string, double>[] Both(double grip) =>
            [.. FigureBones.Sides.Select(side => KeyValuePair.Create(side, grip))];
    }

    [Fact]
    public void TheSameKeys_GiveATallAndASmallFigureTheSameAngles()
    {
        PoseKey[] keys = Run();
        PolygonMesh tall = Mesh(new TwoLegs(Tall: 1.8, ArmsDown: 10));
        PolygonMesh small = Mesh(new TwoLegs(Tall: 0.6, ArmsDown: 70, Unreal: true));

        PolygonClip one = new AnimateStep("run", 0.6, keys) { Loop = true, Mirror = true }
            .Run(tall)
            .Clips.Single();
        PolygonClip two = new AnimateStep("run", 0.6, keys) { Loop = true, Mirror = true }
            .Run(small)
            .Clips.Single();

        foreach (
            (string from, string to) in ((string, string)[])
                [("UpLeg", "Leg"), ("Leg", "Foot"), ("Arm", "ForeArm"), ("ForeArm", "Hand")]
        )
        {
            var names = new TwoLegs(Unreal: true);
            Double3[] a = Way(tall, one, "Left" + from);
            Double3[] b = Way(tall, one, "Left" + to);
            Double3[] c = Way(small, two, names.Named("Left" + from));
            Double3[] d = Way(small, two, names.Named("Left" + to));
            for (int frame = 0; frame < one.Frames; frame++)
                Assert.InRange(((b[frame] - a[frame]).Unit() - (d[frame] - c[frame]).Unit()).Length(), 0, 2e-3);
        }
    }

    [Fact]
    public void AFigureOfAPartsFile_PlaysIt()
    {
        FigureFile file = BuiltFigures.Read(WalkingDoll.Text);
        PolygonMesh mesh = PolygonModel.Open(FigureRig.Bind(file, FigureBuilder.Build(file)).Model);

        PolygonMesh run = new AnimateStep("run", 0.6, Run()) { Loop = true, Mirror = true }.Run(mesh);

        var found = ClipCheck.Of(run, "run", 0);
        Assert.True(found.Loop.IsClosed);
        Assert.True(found.Loop.Ratio < 0.9);
        Assert.Single(run.ToModel().Animations);
    }

    [Fact]
    public void AClipThatIsTyped_IsUsedByItsName_AtAnotherSpeed_AndWrittenAsWhatItIs()
    {
        using var folder = new TemporaryFolder();
        byte[] typed =
            """
            { "seconds": 0.8, "loop": true, "keys": [{ "at": 0, "hips": [0, 0, -0.1] }, { "at": 0.5, "hips": [0, 0, -0.2] }] }
            """u8.ToArray();
        var set = new Dictionary<string, AnimateStep> { ["bob"] = PolygonMeshFile.ReadTyped(typed, "bob") };

        PolygonMeshFile read = With(
            """{ "do": "animate", "as": "a", "use": "bob" }""",
            """, { "do": "animate", "as": "b", "use": "bob", "seconds": 2 }"""
        );

        AnimateStep[] steps = [.. read.Steps.Cast<AnimateStep>()];
        Assert.Equal(
            [("a", 0.8, true, 2), ("b", 2.0, true, 2)],
            steps.Select(step => (step.As, step.Seconds, step.Loop, step.Keys.Count))
        );
        using var again = new MemoryStream();
        read.Write(again);
        Assert.Equal(steps.Length, PolygonMeshFile.Read(again.ToArray()).Steps.Count);
        Assert.Equal("steps[0].use: there is no 'run'; there are bob", Wrong("""{ "do": "animate", "as": "a", "use": "run" }"""));
        Assert.Equal(
            "steps[0].loop: 'use' brings its own 'loop'",
            Wrong("""{ "do": "animate", "as": "a", "use": "bob", "loop": false }""")
        );
        Assert.Contains(
            "'at'",
            Assert
                .Throws<MalformedFileException>(() =>
                    PolygonMeshFile.ReadTyped("""{ "seconds": 1, "keys": [{}, {}] }"""u8.ToArray(), "x")
                )
                .Message
        );
        folder.Write("alone.json", Text("""{ "do": "animate", "as": "a", "use": "bob" }"""));
        Assert.Equal(
            "steps[0].use: there are no clips here that could be used",
            Assert.Throws<MalformedFileException>(() => PolygonMeshFile.Read(folder.Path("alone.json"))).Message
        );

        string Wrong(string step) => Assert.Throws<MalformedFileException>(() => With(step)).Message;

        PolygonMeshFile With(string step, string more = "")
        {
            folder.Write("used.json", Text(step, more));
            return PolygonMeshFile.Read(folder.Path("used.json"), set);
        }

        static string Text(string step, string more = "")
        {
            using var file = new MemoryStream();
            new PolygonMeshFile(Mesh(new TwoLegs()), []).Write(file);
            string text = Encoding.UTF8.GetString(file.ToArray());
            return text[..text.LastIndexOf('}')] + ", \"steps\": [" + step + more + "] }";
        }
    }

    [Fact]
    public void InAFile_ItIsReadAndWritten_AndEachWrongKeyIsRefusedAtItsPlace()
    {
        PolygonMesh mesh = Mesh(new TwoLegs());
        var step = (AnimateStep)
            StepsOf(
                    mesh,
                    """
                    { "do": "animate", "as": "wave", "seconds": 1.2, "bones": { "Head": "Head" }, "keys": [
                      { "at": 0, "hips": [0, -0.06, 0], "turn": { "spine": [4, 0, -12] }, "aim": { "LeftArm": [0.4, 0, 0.8] },
                        "feet": { "Left": { "at": [0, 0, 0.1], "pitch": 5, "under": 0.5 }, "Right": {} }, "grip": { "Left": 0.8 } },
                      { "at": 0.4 }] }
                    """
                )
                .Single();

        Assert.Equal(("wave", 1.2, false, false), (step.As, step.Seconds, step.Loop, step.Mirror));
        PoseKey key = step.Keys[0];
        Assert.Equal(new Vector3(0, -0.06f, 0), key.Hips);
        Assert.Equal(KeyValuePair.Create("spine", new Vector3(4, 0, -12)), Assert.Single(key.Turn));
        Assert.Equal(new PoseFoot(new(0, 0, 0.1f), 5) { Under = 0.5 }, key.Feet[0].Value);
        Assert.Equal(default, key.Feet[1].Value);
        byte[] once = Write(new PolygonMeshFile(mesh, [step]));
        Assert.Equal(once, Write(PolygonMeshFile.Read(once)));

        Refused("steps[0].keys: the list has 1 entries", "", "{ \"at\": 0 }");
        Refused("steps[0].keys[1]: its moment does not come after", "", "{ \"at\": 0.5 }, { \"at\": 0.5 }");
        Refused("steps[0].keys[1].at: 1.5 is out of range", "", "{ \"at\": 0.5 }, { \"at\": 1.5 }");
        Refused("steps[0].keys[1]: a loop is at 1 where it was at 0", "\"loop\": true,", "{ \"at\": 0 }, { \"at\": 1 }");
        Refused(
            "steps[0].keys[1]: its moment has to lie between 0 and 0.5",
            "\"loop\": true, \"mirror\": true,",
            "{ \"at\": 0 }, { \"at\": 0.7 }"
        );
        Refused("steps[0].keys: keys that are mirrored make a loop", "\"mirror\": true,", "{ \"at\": 0 }, { \"at\": 0.2 }");
        Refused(
            "steps[0].keys[0]: turn: 'Hed' is nothing that a bone can be",
            "",
            "{ \"at\": 0, \"turn\": { \"Hed\": [0, 0, 0] } }, { \"at\": 1 }"
        );
        Refused("steps[0].keys[0]: aim: 'Head' is nothing", "", "{ \"at\": 0, \"aim\": { \"Head\": [0, 0, 1] } }, { \"at\": 1 }");
        Refused(
            "steps[0].keys[1]: aim.LeftArm points nowhere",
            "",
            "{ \"at\": 0 }, { \"at\": 1, \"aim\": { \"LeftArm\": [0, 0, 0] } }"
        );
        Refused("steps[0].keys[0]: 'left' is no side", "", "{ \"at\": 0, \"grip\": { \"left\": 1 } }, { \"at\": 1 }");
        Refused(
            "steps[0].keys[0].grip.Left: 1.1 is out of range",
            "",
            "{ \"at\": 0, \"grip\": { \"Left\": 1.1 } }, { \"at\": 1 }"
        );
        Refused(
            "steps[0].keys[0].feet.Left.under: 1.1 is out of range",
            "",
            "{ \"at\": 0, \"feet\": { \"Left\": { \"under\": 1.1 } } }, { \"at\": 1 }"
        );
        Refused(
            "steps[0].keys[1]: LeftLeg is moved by where its foot is",
            "",
            "{ \"at\": 0, \"feet\": { \"Left\": {} } }, { \"at\": 1, \"aim\": { \"LeftLeg\": [0, 0, -1] } }"
        );
        Refused("steps[0].bones.Head: there is no bone", "\"bones\": { \"Head\": \"Hat\" },", "{ \"at\": 0 }, { \"at\": 1 }");
        Refused("steps[0].seconds: 0 is out of range", "\"seconds\": 0,", "{ \"at\": 0 }, { \"at\": 1 }", seconds: "");

        void Refused(string said, string more, string keys, string seconds = "\"seconds\": 1,") =>
            Assert.Contains(
                said,
                Assert
                    .Throws<MalformedFileException>(() =>
                        StepsOf(mesh, $"{{ \"do\": \"animate\", \"as\": \"made\", {seconds} {more} \"keys\": [{keys}] }}")
                    )
                    .Message
            );
    }

    [Fact]
    public void InCode_WhatCannotBeIsRefused_AndAStopIsHeard()
    {
        PolygonMesh mesh = Mesh(new TwoLegs());
        PoseKey[] keys = [new(0), new(1)];
        var step = new AnimateStep("made", 1, keys);

        Assert.Contains(PolygonSkin.None, Refused(step, Grid(1, 1)));
        Assert.Contains("has a clip 'made' already", Refused(step, step.Run(mesh)));
        Assert.Contains("longer than no time", Refused(step with { Seconds = 0 }, mesh));
        Assert.Contains("longer than no time", Refused(step with { Seconds = double.NaN }, mesh));
        Assert.Contains("2 to 256 keys", Refused(step with { Keys = [new(0)] }, mesh));
        Assert.Contains(
            "keys[0]: it holds a number that is none",
            Refused(step with { Keys = [new(0) { Hips = new(float.NaN) }, new(1)] }, mesh)
        );
        Assert.Contains("known as", Refused(step, ClipFigure.Open(ClipFigure.Model(ClipFigure.Step()), "*")));
        Assert.Throws<ModelLimitExceededException>(() => (step with { Seconds = 1e300 }).Run(mesh));
        Assert.Throws<ModelLimitExceededException>(() => step.Run(mesh, new PolygonLimits { MaxClips = 0 }));
        Assert.Throws<ModelLimitExceededException>(() => step.Run(mesh, new PolygonLimits { MaxBoneFrames = 100 }));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => step.Run(mesh, null, stop.Token));

        static string Refused(AnimateStep step, PolygonMesh mesh) =>
            Assert.Throws<MalformedFileException>(() => step.Run(mesh)).Message;
    }

    private static PolygonMesh Mesh(TwoLegs figure) => TwoLegs.Body(figure.Skin(), (float)(0.02 * figure.Tall));

    /// <summary>Half a run.</summary>
    private static PoseKey[] Run() =>
        [
            new(0)
            {
                Hips = new Vector3(0, 0, -0.12f),
                Turn = [KeyValuePair.Create("spine", new Vector3(12, 0, 10))],
                Aim =
                [
                    KeyValuePair.Create("LeftArm", new Vector3(0.2f, 0.7f, -0.7f)),
                    KeyValuePair.Create("LeftForeArm", new Vector3(0.1f, -0.7f, -0.6f)),
                    KeyValuePair.Create("RightArm", new Vector3(-0.2f, -0.6f, -0.8f)),
                    KeyValuePair.Create("RightForeArm", new Vector3(0.1f, -0.8f, 0.6f)),
                ],
                Feet =
                [
                    KeyValuePair.Create("Left", new PoseFoot(new Vector3(0, -0.35f, 0.02f), -5)),
                    KeyValuePair.Create("Right", new PoseFoot(new Vector3(0, 0.5f, 0.4f), 60)),
                ],
            },
            new(0.25)
            {
                Hips = new Vector3(0, 0, -0.02f),
                Feet =
                [
                    KeyValuePair.Create("Left", new PoseFoot(new Vector3(0, 0.45f, 0.1f), 40)),
                    KeyValuePair.Create("Right", new PoseFoot(new Vector3(0, -0.1f, 0.4f), 40)),
                ],
            },
        ];

    private static PolygonSkin WithThumbs(PolygonSkin skin)
    {
        PolygonBone[] thumbs =
        [
            .. FigureBones.Sides.Select(side =>
            {
                int hand = skin.Number(side + "Hand");
                // A thumb lies on the side that is in front.
                return new PolygonBone(
                    side + "HandThumb1",
                    hand,
                    skin.Bones[hand].Place + new Vector3(0, -0.04f, 0),
                    Quaternion.Identity
                );
            }),
        ];
        return new PolygonSkin { Bones = [.. skin.Bones, .. thumbs], Weights = skin.Weights };
    }

    private static Double3[] Way(PolygonMesh mesh, PolygonClip clip, string bone) =>
        [.. Frames(mesh, clip, bone).Select(at => at.Place)];

    /// <summary>How a bone is turned from its rest in each frame.</summary>
    private static DoubleTurn[] Turns(PolygonMesh mesh, PolygonClip clip, string bone) =>
        [.. Frames(mesh, clip, bone).Select(at => at.Turn)];

    private static (Double3 Place, DoubleTurn Turn)[] Frames(PolygonMesh mesh, PolygonClip clip, string bone)
    {
        var frames = new ClipFrames(mesh.Skin!, clip);
        int number = mesh.Skin!.Number(bone);
        return
        [
            .. Enumerable
                .Range(0, clip.Frames)
                .Select(frame =>
                {
                    frames.Take(frame);
                    DoubleTurn turn = frames.Turns[number] * frames.Rest[number].Back;
                    return (frames.Places[number], turn.W < 0 ? new DoubleTurn(-turn.X, -turn.Y, -turn.Z, -turn.W) : turn);
                }),
        ];
    }
}
