using System.Diagnostics;
using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Comparing;
using Darkraise.Models.Rigging;

namespace Darkraise.Tests.Models.Rigging;

public sealed class MotionFaultsTests
{
    [Fact]
    public void Find_ALegThatComesThroughItsTube_IsNamedWithBothPartsDepthAndPlace()
    {
        MotionFaults faults = Find(LegInTube(tube: MovedFigure.Still).Build());

        // The tube's lining behind the leg comes into sight too, which is the same fault from the other side.
        PartMeeting met = faults.Poking[0];
        Assert.Equal(("leg", "tube"), (met.Part, met.Other));
        // The leg turns by 15 degrees at row 100, so its front is 0.26 dots farther out for every row below that; the
        // tube's skin is 4 dots in front of it, and near the tube's lower end, row 160, the leg is seen at rest already.
        Assert.InRange(met.Depth / MovedFigure.MetresPerDot, 7, 12);
        FigurePlace place = FigurePlace.Of(met.Place, MovedFigure.MetresPerDot, 200);
        Assert.InRange(place.Row, 140, 160);
        Assert.InRange(place.Y, -5.01, -4);
        Assert.Equal(0.5, met.Time, 3);
        Assert.InRange(faults.PokingShare, 0.002, 0.1);
        Assert.InRange(met.Share, faults.PokingShare * 0.8, faults.PokingShare);
        Assert.Equal((2, 0), (faults.Parts, faults.TornEdges));
    }

    [Fact]
    public void Find_ALegThatComesThroughAWideGown_IsNamedToo()
    {
        // 65 dots of air round the leg, and at its lower end it swings out by 80.
        MotionFaults faults = Find(
            new MovedFigure { Swing = 30 }
                .Column("leg", MovedFigure.Swinging, 0, 0, 5, 100, 260)
                .Tube("gown", MovedFigure.Still, 70, 71, -100, 400)
                .Build()
        );

        Assert.Contains(faults.Poking, met => (met.Part, met.Other) == ("leg", "gown"));
        Assert.InRange(faults.PokingShare, 0.0005, 0.05);
    }

    [Fact]
    public void Find_ALegMadeOfABallByUnevenBones_IsJudgedAsTheSameLegModelledSo()
    {
        var thin = new Vector3(0.1f, 1, 0.1f);
        Model round = new MovedFigure { Swing = 15 }
            .Ball("leg", MovedFigure.Swinging, 0, 0, 150, 50)
            .Tube("tube", MovedFigure.Still, 8, 9, 90, 160)
            .Build();

        MotionFaults byBones = Find(
            With(
                round,
                round.Meshes,
                [round.Skins[0].InverseBindMatrices[0], Matrix4x4.CreateScale(thin) * round.Skins[0].InverseBindMatrices[1]]
            )
        );
        MeshPrimitive ball = round.Meshes[0].Primitives[0];
        var leg = new MeshPrimitive
        {
            Positions = ball.Positions.ToArray().Select(at => at * thin).ToArray(),
            Indices = ball.Indices,
            Influences = ball.Influences,
        };
        MotionFaults modelled = Find(
            With(round, [new ModelMesh { Primitives = [leg] }, round.Meshes[1]], round.Skins[0].InverseBindMatrices)
        );

        Assert.InRange(modelled.PokingShare, 0.01, 0.2);
        Assert.Equal(modelled.PokingShare, byBones.PokingShare, 4);
    }

    [Fact]
    public void Find_AClipThatStartsLate_IsLookedAtAsOneThatStartsAtNought()
    {
        MotionFaults early = Find(LegInTube(tube: MovedFigure.Still).Build());
        MotionFaults late = Find(LegInTube(tube: MovedFigure.Still, start: 8).Build());

        Assert.Equal(early.PokingShare, late.PokingShare, 6);
        Assert.Equal(early.Poking[0].Time + 8, late.Poking[0].Time, 3);
    }

    [Fact]
    public void Find_AClipThatDoesNotGoRound_IsLookedAtToItsEnd()
    {
        MotionFaults faults = Find(
            new MovedFigure
            {
                Lift = 0.5,
                Swing = 15,
                EndsFarOut = true,
            }
                .Column("leg", MovedFigure.Still, 0, 0, 5, 100, 200)
                .Column("arm", MovedFigure.Swinging, 20, 0, 3, 100, 160)
                .LeaveBehind(20, 3, 160)
                .Build()
        );

        Assert.Equal((0.005, 0.5), (Math.Round(faults.Highest.Metres, 6), Math.Round(faults.Highest.Time, 3)));
        Assert.Equal(0.5, Assert.Single(faults.Torn).Time, 3);
    }

    [Fact]
    public void Find_ALegThatTakesItsTubeAlong_HasNoFault()
    {
        MotionFaults faults = Find(LegInTube(tube: MovedFigure.Swinging).Build());

        Assert.Empty(faults.Poking);
        Assert.Empty(faults.Sinking);
        Assert.Empty(faults.Torn);
        Assert.Equal((0, 0, 0), (faults.PokingShare, faults.SinkingShare, faults.TornEdges));
        Assert.Equal(1, faults.LongestStretch, 3);
    }

    [Fact]
    public void Find_TheSameFigureAsOneMesh_OrWithHairAsASecondNode_GivesTheSame()
    {
        MotionFaults parts = Find(WithHair().Build());
        MotionFaults one = Find(ModelPieces.TakeApart(WithHair().Build(("figure", [0, 1, 2]))));
        MotionFaults two = Find(ModelPieces.TakeApart(WithHair().Build(("body", [0, 1]), ("hair", [2]))));

        Assert.Equal("leg", parts.Poking[0].Part);
        Assert.StartsWith("figure#", one.Poking[0].Part, StringComparison.Ordinal);
        Assert.StartsWith("body#", two.Poking[0].Part, StringComparison.Ordinal);
        foreach (MotionFaults other in new[] { one, two })
        {
            Assert.Equal(parts.PokingShare, other.PokingShare, 6);
            Assert.Equal(parts.Poking[0].Depth, other.Poking[0].Depth, 6);
            Assert.Equal(parts.SinkingShare, other.SinkingShare, 6);
            Assert.Equal(3, other.Parts);
        }

        static MovedFigure WithHair() => LegInTube(tube: MovedFigure.Still).Ball("hair", MovedFigure.Still, 0, 0, 40, 12);
    }

    [Fact]
    public void Find_AHandThatSinksIntoAThigh_IsInTheSecondNumberAlone()
    {
        // The hand hangs 20 dots behind the thigh and swings into it.
        MotionFaults faults = Find(
            new MovedFigure { Pivot = (0, 20, 100), Swing = 17 }
                .Column("thigh", MovedFigure.Still, 0, 0, 10, 130, 200)
                .Ball("hand", MovedFigure.Swinging, 0, 20, 160, 4)
                .Build()
        );

        Assert.Empty(faults.Poking);
        Assert.Equal(0, faults.PokingShare);
        // And as much of the thigh is inside the hand.
        PartMeeting met = faults.Sinking[0];
        Assert.Equal(("hand", "thigh"), (met.Part, met.Other));
        Assert.True(met.Depth > 5 * MovedFigure.MetresPerDot, $"{met.Depth}");
        Assert.InRange(faults.SinkingShare, 0.005, 0.1);
    }

    [Fact]
    public void Find_ASleeveThatSwingsPastASkirt_IsNoFault()
    {
        // Half a dot beside the skirt, so that its inner side is hidden by it at rest and comes into sight in the swing.
        MotionFaults faults = Find(
            new MovedFigure { Pivot = (24.5, 0, 60), Swing = 40 }
                .Column("skirt", MovedFigure.Still, 0, 0, 20, 100, 200)
                .Column("sleeve", MovedFigure.Swinging, 24.5, 0, 4, 60, 150)
                .Build()
        );

        Assert.Empty(faults.Poking);
        Assert.Empty(faults.Sinking);
    }

    [Fact]
    public void Find_APointLeftBehind_Tears()
    {
        MotionFaults faults = Find(
            new MovedFigure { Swing = 30 }
                .Column("leg", MovedFigure.Swinging, 0, 0, 5, 100, 200)
                .LeaveBehind(0, -5, 180)
                .Build()
        );

        TornPart torn = Assert.Single(faults.Torn);
        Assert.Equal("leg", torn.Part);
        // The six edges round the point are torn, or as many of them as lead the way it was left behind.
        Assert.InRange(torn.Edges, 4, 6);
        Assert.Equal(torn.Edges, faults.TornEdges);
        Assert.InRange(torn.Stretch, 10, 40);
        Assert.Equal(torn.Stretch, faults.LongestStretch, 6);
        FigurePlace place = FigurePlace.Of(torn.Place, MovedFigure.MetresPerDot, 200);
        Assert.InRange(place.Row, 177, 183);
        Assert.Equal(0.5, torn.Time, 3);
        // One piece cannot come through another.
        Assert.Equal(1, faults.Parts);
    }

    [Fact]
    public void Find_ASeamThatOpens_TearsAlsoWhenTheBonesStandTurned()
    {
        // Two bands that share a row of points, the lower one's on a bone of its own that moves away sideways.
        const int Points = 25;
        Matrix4x4[] rest =
        [
            Matrix4x4.CreateFromYawPitchRoll(0.4f, 1.1f, -0.7f) * Matrix4x4.CreateTranslation(0.11f, 1.3f, 0.07f),
            Matrix4x4.CreateFromYawPitchRoll(-0.9f, 0.3f, 2.1f) * Matrix4x4.CreateTranslation(-0.23f, 0.9f, 0.31f),
        ];
        var bands = new MeshPrimitive[2];
        for (int band = 0; band < 2; band++)
        {
            float top = 2 - band;
            uint[] indices =
            [
                .. Enumerable
                    .Range(0, Points - 1)
                    .Select(i => (uint)i)
                    .SelectMany(i => new[] { i, i + Points, i + 1, i + 1, i + Points, i + Points + 1 }),
            ];
            bands[band] = new MeshPrimitive
            {
                Positions = Enumerable
                    .Range(0, 2 * Points)
                    .Select(i => new Vector3((i % Points / 24f) + 0.013f, top - (i / Points), 0.17f))
                    .ToArray(),
                Indices = indices,
                Influences = Enumerable
                    .Repeat(new JointInfluences((ushort)band, 0, 0, 0, new Vector4(1, 0, 0, 0)), 2 * Points)
                    .ToArray(),
            };
        }

        Vector3 from = rest[1].Translation;
        MotionFaults faults = Find(
            new Model
            {
                SceneRoots = [0, 1, 2],
                Nodes =
                [
                    new ModelNode
                    {
                        Name = "cloth",
                        Mesh = 0,
                        Skin = 0,
                    },
                    .. rest.Select(at => new ModelNode { LocalTransform = at, Rest = Of(at) }),
                ],
                Meshes = [new ModelMesh { Primitives = bands }],
                Skins = [new ModelSkin { Joints = [1, 2], InverseBindMatrices = [.. rest.Select(Inverse)] }],
                Animations =
                [
                    new ModelAnimation
                    {
                        Channels =
                        [
                            new AnimationChannel
                            {
                                Node = 2,
                                Path = AnimationPath.Translation,
                                Times = new float[] { 0, 1 },
                                Values = new float[] { from.X, from.Y, from.Z, from.X, from.Y, from.Z - 0.3f },
                            },
                        ],
                    },
                ],
            }
        );

        Assert.Equal(Points, faults.TornEdges);
        Assert.Equal("cloth", Assert.Single(faults.Torn).Part);

        static NodeTransform Of(Matrix4x4 at) =>
            NodeTransform.Identity with
            {
                Translation = at.Translation,
                Rotation = Quaternion.CreateFromRotationMatrix(at),
            };

        static Matrix4x4 Inverse(Matrix4x4 at) => Matrix4x4.Invert(at, out Matrix4x4 inverse) ? inverse : default;
    }

    [Fact]
    public void Find_TwoBodiesOfOneMeshThatOnlyTouch_TearNothingWhenTheyPart()
    {
        // The arm stands with its lid on the body's and tips over, away from it.
        MotionFaults faults = Find(
            new MovedFigure { Swing = 30, Pivot = (0, 20, 100) }
                .Column("body", MovedFigure.Still, 0, 0, 5, 50, 100)
                .Column("arm", MovedFigure.Swinging, 0, 0, 5, 100, 200)
                .Build(("figure", [0, 1]))
        );

        Assert.Empty(faults.Torn);
        Assert.Equal(1, faults.LongestStretch, 3);
    }

    [Fact]
    public void Find_AFigureLiftedOffTheGround_IsTold()
    {
        MotionFaults faults = Find(
            new MovedFigure { Lift = 0.5 }
                .Column("leg", MovedFigure.Still, 0, 0, 5, 100, 200)
                .Build()
        );

        Assert.Equal(0, faults.Lowest.Metres, 6);
        Assert.Equal((0.005, 0.5), (Math.Round(faults.Highest.Metres, 6), Math.Round(faults.Highest.Time, 3)));
        Assert.Equal(0.005, faults.GroundGap, 6);
    }

    [Fact]
    public void Find_AFootThatGoesIntoTheGround_IsToldToo()
    {
        MotionFaults faults = Find(
            new MovedFigure { Lift = -0.7 }
                .Column("leg", MovedFigure.Still, 0, 0, 5, 100, 200)
                .Build()
        );

        Assert.Equal((-0.007, 0.5), (Math.Round(faults.Lowest.Metres, 6), Math.Round(faults.Lowest.Time, 3)));
        Assert.Equal(0.007, faults.GroundGap, 6);
    }

    [Fact]
    public void Find_Stopped_Stops()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Model model = LegInTube(tube: MovedFigure.Still).Build();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            MotionFaults.Find(model, model.Animations[0], MovedFigure.MetresPerDot, stop.Token)
        );
    }

    [Fact]
    public void Find_StoppedWhileItLooksForThePartsNearEachOther_StopsSoon()
    {
        // So many parts, all apart, that to hold each against each other takes most of a minute.
        const int Parts = 100_000;
        var many = new Model
        {
            SceneRoots = [.. Enumerable.Range(0, Parts)],
            Nodes =
            [
                .. Enumerable
                    .Range(0, Parts)
                    .Select(i => new ModelNode { Mesh = 0, LocalTransform = Matrix4x4.CreateTranslation(2 * i, 0, 0) }),
            ],
            Meshes = [Pyramid()],
        };
        using var stop = new CancellationTokenSource();
        long started = Stopwatch.GetTimestamp();
        stop.CancelAfter(TimeSpan.FromSeconds(3));

        Assert.ThrowsAny<OperationCanceledException>(() =>
            MotionFaults.Find(many, new ModelAnimation(), MovedFigure.MetresPerDot, stop.Token)
        );

        Assert.InRange(Stopwatch.GetElapsedTime(started).TotalSeconds, 2.9, 20);
    }

    [Fact]
    public void Find_ManyPartsThatAllMeet_KeepsLittleAndFindsWhatSinks()
    {
        // Bars along x and bars along y, whose boxes all cross while no point of one lies in another: 18 million pairs.
        const int Bars = 3_000;
        const float Length = Bars + 2;
        Matrix4x4 alongX = Matrix4x4.CreateScale(Length, 0.5f, 1);
        Matrix4x4 alongY = Matrix4x4.CreateScale(0.5f, Length, 1);
        ModelNode Bar(string name, Matrix4x4 at) =>
            new()
            {
                Name = name,
                Mesh = 0,
                LocalTransform = at,
            };
        var small = new NodeTransform(new Vector3(-50), Quaternion.Identity, new Vector3(0.05f));
        var model = new Model
        {
            SceneRoots = [.. Enumerable.Range(0, (2 * Bars) + 1)],
            Nodes =
            [
                .. Enumerable.Range(0, Bars).Select(i => Bar($"x{i}", alongX * Matrix4x4.CreateTranslation(-1, i, 0))),
                .. Enumerable.Range(0, Bars).Select(i => Bar($"y{i}", alongY * Matrix4x4.CreateTranslation(i, -1, 0))),
                new ModelNode
                {
                    Name = "small",
                    Mesh = 0,
                    Rest = small,
                    LocalTransform = small.ToMatrix(),
                },
            ],
            Meshes = [Pyramid()],
            Animations =
            [
                new ModelAnimation
                {
                    Channels =
                    [
                        new AnimationChannel
                        {
                            Node = 2 * Bars,
                            Path = AnimationPath.Translation,
                            Interpolation = AnimationInterpolation.Step,
                            Times = new float[] { 0 },
                            // Into the first bar along x, between two along y, in the clip's only moment.
                            Values = new[] { (Bars * 0.2f) - 0.3f, 0.1f, 0.2f },
                        },
                    ],
                },
            ],
        };
        long before = GC.GetAllocatedBytesForCurrentThread();

        MotionFaults faults = Find(model);

        Assert.Equal(["small in x0"], faults.Sinking.Select(met => $"{met.Part} in {met.Other}"));
        // This thread makes the figure at rest by itself; its pairs alone would be 72 MB.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 60_000_000);
    }

    /// <summary>A closed body of four triangles in the corner of a box of 1.</summary>
    private static ModelMesh Pyramid() =>
        new()
        {
            Primitives =
            [
                new MeshPrimitive
                {
                    Positions = new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ },
                    Indices = new uint[] { 0, 2, 1, 0, 1, 3, 0, 3, 2, 1, 2, 3 },
                },
            ],
        };

    /// <summary>The model with other meshes and another skin.</summary>
    private static Model With(Model model, IReadOnlyList<ModelMesh> meshes, IReadOnlyList<Matrix4x4> inverseBind) =>
        new()
        {
            SceneRoots = model.SceneRoots,
            Nodes = model.Nodes,
            Meshes = meshes,
            Skins = [new ModelSkin { Joints = model.Skins[0].Joints, InverseBindMatrices = inverseBind }],
            Animations = model.Animations,
        };

    [Theory]
    [InlineData(1)]
    [InlineData(33)]
    public void The_ground_is_looked_at_between_the_moments_of_the_skin_too(int moment)
    {
        // The figure is under the ground at one sixty-fourth of the clip alone: half as many moments would not see it.
        Model model = new MovedFigure().Column("leg", MovedFigure.Still, 0, 0, 5, 100, 200).Build();
        AnimationChannel lift = model.Animations[0].Channels.Single(channel => channel.Path == AnimationPath.Translation);
        const float Step = 1f / MotionFaults.GroundMoments;
        float at = moment * Step;
        var clip = new ModelAnimation
        {
            Channels =
            [
                new AnimationChannel
                {
                    Node = lift.Node,
                    Path = AnimationPath.Translation,
                    Times = new[] { 0, at - (Step / 2), at, at + (Step / 2), 1 },
                    Values = new float[] { 0, 0, 0, 0, 0, 0, 0, -0.5f, 0, 0, 0, 0, 0, 0, 0 },
                },
            ],
        };

        MotionFaults faults = MotionFaults.Find(model, clip, MovedFigure.MetresPerDot);

        Assert.InRange(faults.Lowest.Time, at - 1e-4, at + 1e-4);
        Assert.InRange(faults.Highest.Metres - faults.Lowest.Metres, 0.499, 0.501);
    }

    private static MovedFigure LegInTube(int tube, float start = 0) =>
        new MovedFigure { Swing = 15, Start = start }
            .Column("leg", MovedFigure.Swinging, 0, 0, 5, 100, 200)
            .Tube("tube", tube, 8, 9, 90, 160);

    private static MotionFaults Find(Model model) => MotionFaults.Find(model, model.Animations[0], MovedFigure.MetresPerDot);
}
