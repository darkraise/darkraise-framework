using System.Globalization;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
using Darkraise.Models.Building;
using Darkraise.Models.Polygons;
using Darkraise.Tests.Models.Building;
using Darkraise.Tests.Models.Rigging;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Bones from marks on a picture.</summary>
public sealed class SkeletonTests
{
    private static readonly Dictionary<string, string> BoneOf = new(StringComparer.Ordinal)
    {
        ["Shoulder"] = "Arm",
        ["Elbow"] = "ForeArm",
        ["Wrist"] = "Hand",
        ["Hip"] = "UpLeg",
        ["Knee"] = "Leg",
        ["Ankle"] = "Foot",
        ["Toe"] = "ToeBase",
    };

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 90)]
    [InlineData(true, -130)]
    public void EachJoint_LiesInTheMiddleOfTheLimbAtItsMark(bool armsDown, float turn)
    {
        TubeFigure figure = TubeFigure.Make(armsDown, turn: turn);
        PolygonView view = TubeFigure.Front with { Turn = turn };

        PolygonMesh rigged = new SkeletonStep(view, figure.Dots(view)).Run(figure.Mesh);

        rigged.Check();
        PolygonSkin skin = rigged.Skin!;
        Assert.Equal(22, skin.Bones.Count);
        Assert.Equal(rigged.Points.Length, skin.Unweighted);
        foreach ((string mark, Vector3 at) in figure.Marks.Where(mark => mark.Key is not ("neck" or "head")))
        {
            string side = mark.StartsWith("Left", StringComparison.Ordinal) ? "Left" : "Right";
            Near(at, Place(skin, side + BoneOf[mark[side.Length..]]), 0.006f, mark);
        }

        Near(figure.Marks["neck"], Place(skin, "Neck"), 0.006f, "neck");
        Assert.Equal(1.72f, Place(skin, "Head").Z, 0.003f);
    }

    [Fact]
    public void HipsSpineAndCollarBones_LieBetweenTheMarks()
    {
        PolygonSkin skin = Rigged(TubeFigure.Make());

        // Two metres high: the hips stand 0.041 of that over the legs' joints.
        Near(new(0, 0.002f, 0.932f), Place(skin, "Hips"), 0.006f, "hips");
        Vector3 neck = Place(skin, "Neck");
        Near(Vector3.Lerp(Place(skin, "Hips"), neck, 0.558f), Place(skin, "Spine1"), 1e-5f, "spine");
        Near(neck + new Vector3(0.036f, 0, -0.06f), Place(skin, "LeftShoulder"), 0.004f, "left collar bone");
        Near(neck + new Vector3(-0.036f, 0, -0.06f), Place(skin, "RightShoulder"), 0.004f, "right collar bone");
        Assert.Equal(["Hips", "Spine", "Spine1", "Spine2", "Neck"], Above(skin, "Head").Reverse());
        Assert.Equal(
            ["Hips", "Spine", "Spine1", "Spine2", "LeftShoulder", "LeftArm", "LeftForeArm"],
            Above(skin, "LeftHand").Reverse()
        );
        Assert.Equal(["Hips", "RightUpLeg", "RightLeg", "RightFoot"], Above(skin, "RightToeBase").Reverse());
    }

    [Theory]
    [InlineData("Left")]
    [InlineData("Right")]
    public void ASideLeftOut_IsMirrored(string side)
    {
        TubeFigure figure = TubeFigure.Make(armsDown: true);
        PolygonSkin whole = Rigged(figure);

        PolygonSkin half = new SkeletonStep(
            TubeFigure.Front,
            figure.Dots(which: mark => !mark.StartsWith(side, StringComparison.Ordinal))
        )
            .Run(figure.Mesh)
            .Skin!;

        Assert.Equal(whole.Bones.Select(bone => bone.Name), half.Bones.Select(bone => bone.Name));
        foreach (PolygonBone bone in whole.Bones)
            Near(bone.Place, Place(half, bone.Name), 0.002f, bone.Name);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 90)]
    public void EveryBone_LooksAlongItsYToTheNext_RolledAsAFigureWithItsArmsOut(bool armsDown, float turn)
    {
        PolygonView view = TubeFigure.Front with { Turn = turn };
        TubeFigure figure = TubeFigure.Make(armsDown, turn: turn);
        PolygonSkin skin = new SkeletonStep(view, figure.Dots(view)).Run(figure.Mesh).Skin!;
        Quaternion around = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, turn * MathF.PI / 180);
        Vector3 left = Vector3.Transform(Vector3.UnitX, around);

        foreach (
            (string bone, string next) in new[]
            {
                ("Hips", "Spine"),
                ("Neck", "Head"),
                ("LeftArm", "LeftForeArm"),
                ("RightForeArm", "RightHand"),
                ("LeftUpLeg", "LeftLeg"),
                ("RightFoot", "RightToeBase"),
            }
        )
            Near(Vector3.Normalize(Place(skin, next) - Place(skin, bone)), Axis(skin, bone, Vector3.UnitY), 1e-4f, bone);
        // Trunk and legs have their X at the figure's left, an arm that is out its Z at the floor, one that hangs at the body.
        foreach (string bone in new[] { "Hips", "Spine2", "Head", "LeftUpLeg", "RightLeg", "LeftFoot" })
            Assert.True(Vector3.Dot(left, Axis(skin, bone, Vector3.UnitX)) > 0.97f, bone);
        foreach ((string bone, float to) in new[] { ("LeftForeArm", -1f), ("RightForeArm", 1f) })
        {
            Vector3 palm = Axis(skin, bone, Vector3.UnitZ);
            Assert.True(Vector3.Dot(armsDown ? left * to : -Vector3.UnitZ, palm) > 0.95f, $"{bone} {palm}");
        }
    }

    [Fact]
    public void AFinger_GetsThreeBonesFromItsKnuckleToItsTip()
    {
        TubeFigure figure = TubeFigure.Make(fingers: true);
        PolygonMesh body = new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh);
        // From above, the hand alone.
        var above = new PolygonView("hand")
        {
            Up = 90,
            Size = 800,
            Parallel = true,
            Box = new PolygonBox(new(0.85f, 0, 0), new(1, 1, 1)),
        };

        PolygonSkin skin = new SkeletonStep(
            above,
            figure.Dots(above, mark => TubeFigure.IsFinger(mark) && mark.StartsWith("Left", StringComparison.Ordinal))
        )
            .Run(body)
            .Skin!;

        Assert.Equal(22 + (2 * 4 * 3), skin.Bones.Count);
        foreach (string finger in new[] { "Index", "Middle", "Ring", "Pinky" })
        {
            (Vector3 knuckle, Vector3 tip) = (figure.Marks[$"Left{finger}Knuckle"], figure.Marks[$"Left{finger}Tip"]);
            foreach ((int joint, float at) in new[] { (1, 0f), (2, 0.45f), (3, 0.75f) })
                Near(
                    Vector3.Lerp(knuckle, tip, at),
                    Place(skin, $"LeftHand{finger}{joint}"),
                    joint == 1 ? 0.03f : 0.003f,
                    $"{finger} {joint}"
                );
            Vector3 along = Axis(skin, $"LeftHand{finger}3", Vector3.UnitY);
            Assert.True(Vector3.Dot(Vector3.Normalize(tip - knuckle), along) > 0.98f, $"{finger} {along}");
            // The right hand had no marks.
            Near(Place(skin, $"LeftHand{finger}2") * new Vector3(-1, 1, 1), Place(skin, $"RightHand{finger}2"), 0.004f, finger);
        }

        Assert.Equal("LeftHandIndex2", Above(skin, "LeftHandIndex3").First());
        Assert.Equal("LeftHand", Above(skin, "LeftHandIndex1").First());
        Assert.Equal(Place(body.Skin!, "LeftHand"), Place(skin, "LeftHand"));
    }

    // A picture seldom shows both hands well, so each may have a step and a picture of its own.
    [Fact]
    public void EachHandInAStepOfItsOwn_KeepsItsOwnMarks()
    {
        TubeFigure figure = TubeFigure.Make(fingers: true);
        PolygonMesh body = new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh);
        var above = new PolygonView("above")
        {
            Up = 90,
            Size = 4000,
            Parallel = true,
        };
        KeyValuePair<string, Vector2>[] Hand(string side, float down) =>
            [
                .. figure
                    .Dots(above, mark => TubeFigure.IsFinger(mark) && mark.StartsWith(side, StringComparison.Ordinal))
                    // The right hand is marked nearer to the elbow, so that a mirrored mark is told from one of its own.
                    .Select(mark => KeyValuePair.Create(mark.Key, mark.Value + new Vector2(down, 0))),
            ];

        PolygonMesh left = new SkeletonStep(above, Hand("Left", 0)).Run(body);
        PolygonSkin both = new SkeletonStep(above, Hand("Right", 20)).Run(left).Skin!;
        PolygonSkin again = new SkeletonStep(above, Hand("Left", 0)).Run(body.With(skin: both)).Skin!;

        Assert.Equal(left.Skin!.Bones.Select(bone => bone.Name), both.Bones.Select(bone => bone.Name));
        Assert.Equal(Place(left.Skin!, "LeftHandRing2"), Place(both, "LeftHandRing2"));
        float moved = Vector3.Distance(Place(left.Skin!, "RightHandRing2"), Place(both, "RightHandRing2"));
        Assert.InRange(moved, 0.005f, 0.02f);
        Assert.Equal(Place(both, "RightHandRing2"), Place(again, "RightHandRing2"));
    }

    // Closer than the cubes tell apart, as a thumb lies under the index finger.
    [Fact]
    public void AFinger_LiesInTheMiddleOfItself_WithAnotherCloseBehindIt()
    {
        TubeFigure figure = TubeFigure.Make(fingers: true);
        PolygonMesh body = new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh);
        var under = new Vector3(0, 0, -0.028f);
        PolygonMesh thumb = TubeFigure.Tube(
            Vector3.Lerp(figure.Marks["LeftIndexKnuckle"], figure.Marks["LeftIndexTip"], 0.2f) + under,
            figure.Marks["LeftIndexTip"] + under,
            0.012f
        );
        PolygonMesh mesh = Together([figure.Mesh, thumb]);
        mesh = mesh.With(skin: new PolygonSkin { Bones = body.Skin!.Bones, Weights = new JointInfluences[mesh.Points.Length] });
        var above = new PolygonView("above")
        {
            Up = 90,
            Size = 4000,
            Parallel = true,
        };

        PolygonSkin skin = new SkeletonStep(
            above,
            figure.Dots(above, mark => TubeFigure.IsFinger(mark) && mark.StartsWith("Left", StringComparison.Ordinal))
        )
            .Run(mesh)
            .Skin!;

        foreach ((int joint, float at) in new[] { (2, 0.45f), (3, 0.75f) })
            Near(
                Vector3.Lerp(figure.Marks["LeftIndexKnuckle"], figure.Marks["LeftIndexTip"], at),
                Place(skin, $"LeftHandIndex{joint}"),
                0.002f,
                $"index {joint}"
            );
    }

    // A hand that hangs before a thigh is seen before it, and there its bones lie.
    [Fact]
    public void AFinger_LiesInWhatThePictureShows_AndNotInWhatIsBehindIt()
    {
        TubeFigure figure = TubeFigure.Make(fingers: true);
        // It reaches nowhere beyond the figure, so that the picture stays the same.
        PolygonMesh wall = TubeFigure.Tube(new(0.75f, 0, 0.6f), new(0.95f, 0, 0.6f), 0.15f);
        PolygonMesh body = new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh);
        PolygonMesh mesh = Together([figure.Mesh, wall]);
        mesh = mesh.With(skin: new PolygonSkin { Bones = body.Skin!.Bones, Weights = new JointInfluences[mesh.Points.Length] });
        var above = new PolygonView("above")
        {
            Up = 90,
            Size = 4000,
            Parallel = true,
        };

        PolygonSkin skin = new SkeletonStep(
            above,
            figure.Dots(above, mark => TubeFigure.IsFinger(mark) && mark.StartsWith("Left", StringComparison.Ordinal))
        )
            .Run(mesh)
            .Skin!;

        Near(
            Vector3.Lerp(figure.Marks["LeftIndexKnuckle"], figure.Marks["LeftIndexTip"], 0.45f),
            Place(skin, "LeftHandIndex2"),
            0.005f,
            "index"
        );
    }

    [Fact]
    public void ABodyAndItsFingersOnOnePicture_GetTheirBonesInOneStep()
    {
        TubeFigure figure = TubeFigure.Make(fingers: true);

        PolygonSkin skin = new SkeletonStep(
            TubeFigure.Front,
            figure.Dots(which: mark => !TubeFigure.IsFinger(mark) || mark.Contains("Index", StringComparison.Ordinal))
        )
            .Run(figure.Mesh)
            .Skin!;

        Assert.Equal(22 + 6, skin.Bones.Count);
        // The hand looks to the knuckle now, not along the forearm.
        Near(
            Vector3.Normalize(Place(skin, "LeftHandIndex1") - Place(skin, "LeftHand")),
            Axis(skin, "LeftHand", Vector3.UnitY),
            1e-4f,
            "hand"
        );
    }

    [Fact]
    public void ABuiltFigureWithASkirt_GetsItsOwnJointsBack()
    {
        FigureFile file = Figures.Read(WalkingDoll.Text);
        PolygonMesh doll = PolygonModel.Open(FigureBuilder.Build(file).Model);
        var joints = new Dictionary<string, Vector3>
        {
            ["neck"] = new(0, 0, 62),
            ["head"] = new(0, 0, 54),
            ["LeftShoulder"] = new(18, 0, 68),
            ["LeftElbow"] = new(27, 0, 94),
            ["LeftWrist"] = new(33, -1, 118),
            ["LeftHip"] = new(8, 0, 108),
            ["LeftKnee"] = new(8, 0, 150),
            ["LeftAnkle"] = new(8, 2, 188),
            ["LeftToe"] = new(8, -7, 195),
        };
        // The picture is as high as the doll, 180 dots of a centimetre.
        PolygonView view = TubeFigure.Front with
        {
            Room = 1,
            Size = 900,
        };

        PolygonSkin skin = new SkeletonStep(
            view,
            [
                .. joints.Select(joint =>
                    KeyValuePair.Create(joint.Key, new Vector2(450 + (joint.Value.X * 5), (joint.Value.Z - 20) * 5))
                ),
            ]
        )
            .Run(doll)
            .Skin!;

        foreach ((string mark, Vector3 dots) in joints.Where(joint => joint.Key is not ("neck" or "head")))
            Near(
                new(dots.X / 100, dots.Y / 100, (200 - dots.Z) / 100),
                Place(skin, "Left" + BoneOf[mark["Left".Length..]]),
                0.02f,
                mark
            );
    }

    [Fact]
    public void BonesThatWereThere_GoForThoseOfABody()
    {
        TubeFigure figure = TubeFigure.Make();
        PolygonMesh first = new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh);

        Assert.Equal(22, new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(first).Skin!.Bones.Count);
    }

    [Theory]
    [InlineData("LeftElbow", 900, 900, "marks.LeftElbow: it lies beside the figure on the picture 'front'")]
    [InlineData("LeftElbow", 1200, 90, "marks.LeftElbow: it lies outside the picture, which has 1000 dots a side")]
    [InlineData("LeftElbow", float.NaN, 90, "marks.LeftElbow: it lies outside the picture")]
    [InlineData("LeftElbo", 500, 90, "marks.LeftElbo: there is no such mark; the nearest is 'LeftElbow'")]
    [InlineData("LeftThumbTip", 500, 90, "marks.LeftThumbTip: 'LeftThumbKnuckle' is missing beside it")]
    public void AWrongMark_IsRefusedByItsName(string mark, float x, float y, string expected)
    {
        TubeFigure figure = TubeFigure.Make();
        KeyValuePair<string, Vector2>[] marks =
        [
            .. figure.Dots().Where(one => one.Key != mark),
            KeyValuePair.Create(mark, new Vector2(x, y)),
        ];

        MalformedFileException e = Assert.Throws<MalformedFileException>(() =>
            new SkeletonStep(TubeFigure.Front, marks).Run(figure.Mesh)
        );

        Assert.StartsWith(expected, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("neck", "'neck' is missing")]
    [InlineData("LeftKnee", "'LeftKnee' is missing; only a whole side can be left out")]
    public void AMissingMark_IsNamed(string mark, string expected)
    {
        TubeFigure figure = TubeFigure.Make();

        MalformedFileException e = Assert.Throws<MalformedFileException>(() =>
            new SkeletonStep(TubeFigure.Front, figure.Dots(which: one => one != mark && !TubeFigure.IsFinger(one))).Run(
                figure.Mesh
            )
        );

        Assert.Equal($"marks: {expected}", e.Message);
    }

    [Fact]
    public void AMirroredMarkBesideTheFigure_AsksForTheOtherSide()
    {
        TubeFigure figure = TubeFigure.Make();
        // The right arm of a figure whose left one is not out.
        PolygonMesh oneArm = Of(
            [.. figure.Mesh.Points.ToArray().Select(point => point.X < -0.4f ? new Vector3(-0.2f, 0, 1) : point)],
            FacesOf(figure.Mesh)
        );
        KeyValuePair<string, Vector2>[] marks = figure.Dots(which: mark => !mark.StartsWith("Right", StringComparison.Ordinal));
        // Framed by a box as wide as before, the marks stay where they were.
        PolygonView view = TubeFigure.Front with
        {
            Fit = PolygonFit.Front,
        };

        MalformedFileException e = Assert.Throws<MalformedFileException>(() =>
            new SkeletonStep(view, Shifted(marks, figure, oneArm, view)).Run(oneArm)
        );

        Assert.StartsWith(
            "marks.LeftElbow: mirrored at the neck it lies beside the figure; mark the right side too",
            e.Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void AViewThatCannotBeMarked_IsRefused()
    {
        TubeFigure figure = TubeFigure.Make();
        foreach (
            PolygonView view in new[]
            {
                TubeFigure.Front with
                {
                    Up = 60,
                },
                TubeFigure.Front with
                {
                    On = ["Hips"],
                },
                TubeFigure.Front with
                {
                    Pose = [new PolygonTurn("Hips", 'x', 10)],
                },
            }
        )
        {
            MalformedFileException e = Assert.Throws<MalformedFileException>(() =>
                new SkeletonStep(
                    view,
                    [KeyValuePair.Create("neck", new Vector2(500, 200)), .. figure.Dots(which: mark => mark is not "neck")]
                ).Run(figure.Mesh)
            );
            Assert.StartsWith("view: ", e.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FingersWithoutAHand_AreRefused()
    {
        TubeFigure figure = TubeFigure.Make(fingers: true);

        MalformedFileException e = Assert.Throws<MalformedFileException>(() =>
            new SkeletonStep(TubeFigure.Front, figure.Dots(which: TubeFigure.IsFinger)).Run(figure.Mesh)
        );

        Assert.Contains("there is no bone 'LeftHand' for it to hang on", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFile_AsksForItByAView_AndLaterStepsKnowItsBones()
    {
        TubeFigure figure = TubeFigure.Make();

        PolygonMeshFile file = PolygonMeshFile.Read(
            File(figure, Marks(figure), """, { "do": "pose", "turn": { "LeftArm": ["y", 40] } }""")
        );

        var work = new PolygonWork(file.Mesh);
        foreach (PolygonStep step in file.Steps)
            work.Do(step);
        Assert.Equal(22, work.Mesh.Skin!.Bones.Count);
        PolygonMeshFile again = PolygonMeshFile.Read(Write(file));
        SkeletonStep skeleton = Assert.IsType<SkeletonStep>(again.Steps[0]);
        Assert.Equal(((SkeletonStep)file.Steps[0]).Marks, skeleton.Marks);
        Assert.Equal("front", skeleton.View.Name);
        Assert.Equal(1000, skeleton.View.Size);
    }

    [Fact]
    public void TheMarkedPicture_MayShowTheBonesThatTheStepMakes()
    {
        TubeFigure figure = TubeFigure.Make();
        string text = System.Text.Encoding.UTF8.GetString(File(figure, Marks(figure), ""));

        // However the writer spaces them.
        text = System.Text.RegularExpressions.Regex.Replace(text, "\"name\": *\"front\"", "\"name\": \"front\", \"bones\": true");
        Assert.Contains("\"bones\": true", text, StringComparison.Ordinal);

        PolygonMeshFile file = PolygonMeshFile.Read(System.Text.Encoding.UTF8.GetBytes(text));

        Assert.True(Assert.Single(file.Views).Bones);
        Assert.True(Assert.IsType<SkeletonStep>(file.Steps[0]).View.Bones);
    }

    [Fact]
    public void AFingerMarkedAgain_IsOneBoneForTheStepsBehindIt()
    {
        TubeFigure figure = TubeFigure.Make(fingers: true);
        string fingers = Marks(figure, mark => TubeFigure.IsFinger(mark) && mark.StartsWith("Left", StringComparison.Ordinal));
        // One name for two bones would be refused, and an exchange of two names is none.
        string again = $", {{ \"do\": \"skeleton\", \"view\": \"front\", {fingers} }}";
        const string Swap =
            """, { "do": "bones", "rename": { "LeftHandIndex1": "RightHandIndex1", "RightHandIndex1": "LeftHandIndex1" } }""";

        PolygonMeshFile file = PolygonMeshFile.Read(
            File(figure, Marks(figure), again + again + Swap),
            new PolygonLimits { MaxBones = 22 + 24 }
        );

        var work = new PolygonWork(file.Mesh);
        foreach (PolygonStep step in file.Steps)
            work.Do(step);
        Assert.Equal(22 + 24, work.Mesh.Skin!.Bones.Count);
    }

    [Theory]
    [InlineData(false, "steps[0]: skeleton: the bone '")]
    [InlineData(true, "steps[0]: backs: a point would lie farther out")]
    public void WhatAStepPutsPastTheReachOfAFile_IsRefusedThere(bool backs, string expected)
    {
        // A sheet at the very end of what a file may hold: the middle of what is behind a mark lies past it, and so do its backs.
        // For its backs it leans, or no ray gets off it out there.
        float lean = backs ? 0.3f : 0;
        PolygonMesh sheet = Of(
            [new(-500, 1e6f - lean, 0), new(500, 1e6f - lean, 0), new(500, 1e6f, 1000), new(-500, 1e6f, 1000)],
            [0, 1, 2, 3]
        );
        TubeFigure figure = TubeFigure.Make();
        PolygonStep step = backs
            ? new BacksStep(
                1,
                64,
                2,
                [
                    [],
                ]
            )
            : new SkeletonStep(TubeFigure.Front, figure.Dots());

        string said = Assert.Throws<ModelLimitExceededException>(() => new PolygonWork(sheet).Do(step)).Message;

        Assert.StartsWith(expected, said, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.2f, 0.34f)]
    [InlineData(0.12f, 0.54f)]
    [InlineData(0.24f, 0.36f)]
    [InlineData(0.02f, 0.1f)]
    public void AFootOfAnyLength_HasItsBallNearItsFront(float heel, float front)
    {
        TubeFigure figure = TubeFigure.Make(heel: heel, front: front);

        PolygonSkin skin = new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh).Skin!;

        Near(figure.Marks["LeftToe"], Place(skin, "LeftToeBase"), 0.006f, "left");
        Near(figure.Marks["RightToe"], Place(skin, "RightToeBase"), 0.006f, "right");
    }

    [Fact]
    public void WhatStandsOnTheFloorBesideAFoot_DoesNotMoveItsBall()
    {
        TubeFigure figure = TubeFigure.Make();
        // The train of a cape behind the heels, and a staff before the left foot and beside it.
        PolygonMesh train = Scaled(Cube(), 1);
        train = Of(
            [
                .. train
                    .Points.ToArray()
                    .Select(point => new Vector3(point.X * 0.4f, 0.55f + (point.Y * 0.3f), 0.01f + (point.Z * 0.01f))),
            ],
            FacesOf(train)
        );
        PolygonMesh dressed = Together(figure.Mesh, train, TubeFigure.Tube(new(0.5f, -0.4f, 0), new(0.5f, -0.4f, 1.2f), 0.02f));
        PolygonView view = TubeFigure.Front;

        PolygonSkin skin = new SkeletonStep(view, Shifted(figure.Dots(view), figure, dressed, view)).Run(dressed).Skin!;

        Near(figure.Marks["LeftToe"], Place(skin, "LeftToeBase"), 0.006f, "left");
        Near(figure.Marks["RightToe"], Place(skin, "RightToeBase"), 0.006f, "right");
    }

    [Theory]
    [InlineData("\"front\"", "\"frnt\"", "steps[0].view: there is no view of this name; the nearest is 'front'")]
    [InlineData("\"LeftKnee\"", "\"LeftKnie\"", "steps[0].marks.LeftKnie: there is no such mark; the nearest is 'LeftKnee'")]
    [InlineData("\"LeftKnee\": [", "\"LeftKnee\": [2000, ", "steps[0].marks.LeftKnee")]
    [InlineData("\"LeftKnee\": [", "\"LeftKnee\": [2000], \"\": [", "steps[0].marks.: there is no such mark")]
    public void AFileWithAWrongMark_IsRefusedAtItsPlace(string from, string to, string expected)
    {
        TubeFigure figure = TubeFigure.Make();
        string marks = $"\"view\": \"front\", {Marks(figure)}".Replace(from, to, StringComparison.Ordinal);

        MalformedFileException e = Assert.Throws<MalformedFileException>(() =>
            PolygonMeshFile.Read(File(figure, marks, "", named: true))
        );

        Assert.Contains(expected, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MoreBonesThanAllowed_AreRefused()
    {
        TubeFigure figure = TubeFigure.Make();

        Assert.Throws<ModelLimitExceededException>(() =>
            new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh, new PolygonLimits { MaxBones = 21 })
        );
        Assert.Throws<ModelLimitExceededException>(() =>
            PolygonMeshFile.Read(File(figure, Marks(figure), ""), new PolygonLimits { MaxBones = 21 })
        );
    }

    [Fact]
    public void AStop_IsHeard()
    {
        TubeFigure figure = TubeFigure.Make();
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh, null, stop.Token)
        );
    }

    private static PolygonSkin Rigged(TubeFigure figure) =>
        new SkeletonStep(TubeFigure.Front, figure.Dots()).Run(figure.Mesh).Skin!;

    private static string Marks(TubeFigure figure, Func<string, bool>? which = null) =>
        "\"marks\": { "
        + string.Join(
            ", ",
            figure
                .Dots(which: which)
                .Select(mark => string.Create(CultureInfo.InvariantCulture, $"\"{mark.Key}\": [{mark.Value.X}, {mark.Value.Y}]"))
        )
        + " }";

    private static byte[] File(TubeFigure figure, string marks, string then, bool named = false)
    {
        string mesh = System.Text.Encoding.UTF8.GetString(
            Write(new PolygonMeshFile(figure.Mesh, []) { Views = [TubeFigure.Front] })
        );
        string view = named ? "" : "\"view\": \"front\", ";
        return System.Text.Encoding.UTF8.GetBytes(
            $$"""{{mesh.TrimEnd()[..^1]}}, "steps": [{ "do": "skeleton", {{view}}{{marks}} }{{then}}] }"""
        );
    }

    /// <summary>The marks of one mesh as the same view shows their places on another.</summary>
    private static KeyValuePair<string, Vector2>[] Shifted(
        KeyValuePair<string, Vector2>[] marks,
        TubeFigure figure,
        PolygonMesh other,
        PolygonView view
    )
    {
        (float one, float two) = (view.CameraOf(figure.Mesh).ParallelHeight!.Value, view.CameraOf(other).ParallelHeight!.Value);
        Vector3 off = view.CameraOf(other).Target - view.CameraOf(figure.Mesh).Target;
        return
        [
            .. marks.Select(mark =>
            {
                Vector2 middle = new(view.Size / 2f);
                Vector2 metres = (mark.Value - middle) * (one / view.Size);
                return KeyValuePair.Create(mark.Key, middle + ((metres - new Vector2(off.X, -off.Y)) * (view.Size / two)));
            }),
        ];
    }

    private static Vector3 Place(PolygonSkin skin, string bone) => skin.Bones.Single(one => one.Name == bone).Place;

    private static Vector3 Axis(PolygonSkin skin, string bone, Vector3 axis) =>
        Vector3.Transform(axis, skin.Bones.Single(one => one.Name == bone).Turn);

    private static IEnumerable<string> Above(PolygonSkin skin, string bone)
    {
        for (int at = skin.Bones.Single(one => one.Name == bone).Parent; at >= 0; at = skin.Bones[at].Parent)
            yield return skin.Bones[at].Name;
    }

    private static void Near(Vector3 expected, Vector3 actual, float within, string what) =>
        Assert.True(Vector3.Distance(expected, actual) <= within, $"{what}: {actual}, expected {expected}");
}
