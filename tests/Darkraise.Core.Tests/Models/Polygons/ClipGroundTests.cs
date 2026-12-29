using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models.Inspection;
using Darkraise.Models.Polygons;
using static Darkraise.Tests.Models.Polygons.Polygons;

namespace Darkraise.Tests.Models.Polygons;

/// <summary>Clips that are put on the ground, and feet that are held there.</summary>
public sealed class ClipGroundTests
{
    private const int Rate = 30;

    private static readonly string[] Both = ["Left", "Right"];

    [Theory]
    [InlineData(-0.05)]
    [InlineData(0.07)]
    public void AClip_IsLiftedAsAWhole_UntilItsLowestSoleTouches_AndAJumpStaysOne(double off)
    {
        // It goes up by 40 cm and comes down again.
        PolygonMesh mesh = Made(new TwoLegs(), 31, (_, _) => null, frame => new(0, 0, off + (0.4 * Hop(frame / 30.0))));

        PolygonClip put = new GroundStep(["made"], [], 0).Run(mesh).Clips[0];

        Double3[] hips = Way(mesh, put, "Hips");
        Assert.Equal(1, hips[0].Z, 5);
        Assert.Equal(1.4, hips[15].Z, 5);
        Assert.InRange(Lowest(mesh, put).Min(), -1e-5, 1e-5);
        for (int frame = 0; frame < 31; frame++)
            Assert.Equal(Way(mesh, mesh.Clips[0], "Head")[frame].Z - off, Way(mesh, put, "Head")[frame].Z, 5);
    }

    [Fact]
    public void AHeldFoot_StaysWhereItCameDown_WhileTheHipsSway()
    {
        // The hips go round above feet that a clip lets slide along with them.
        PolygonMesh mesh = Made(new TwoLegs(HasTwist: true), 61, Bent, Sway);

        PolygonClip put = new GroundStep(["*"], Both, 0).Run(mesh).Clips[0];

        foreach (string side in Both)
        {
            Double3[] foot = Way(mesh, put, side + "Foot");
            Assert.All(foot, at => Assert.InRange((at - foot[0]).Length(), 0, 0.001));
            Double3[] hip = Way(mesh, put, side + "UpLeg");
            Double3[] knee = Way(mesh, put, side + "Leg");
            for (int frame = 0; frame < foot.Length; frame++)
            {
                Assert.Equal(0.45, (knee[frame] - hip[frame]).Length(), 3);
                Assert.Equal(0.4205, (foot[frame] - knee[frame]).Length(), 3);
                // Knees bend forwards, and what lies between thigh and shin goes with the thigh.
                Assert.True(knee[frame].Y <= Math.Max(hip[frame].Y, foot[frame].Y) + 1e-4);
                Double3 twist = Way(mesh, put, side + "UpLegTwist")[frame];
                Assert.Equal(0.25, (twist - hip[frame]).Length(), 2);
            }
        }

        Assert.All(Lowest(mesh, put), low => Assert.InRange(low, -0.001, 0.001));
        // The hips go as they went, only lower: the whole clip was let down.
        Double3[] before = Way(mesh, mesh.Clips[0], "Hips");
        Double3[] after = Way(mesh, put, "Hips");
        Assert.True(before[0].Z - after[0].Z > 0.05);
        for (int frame = 0; frame < 61; frame++)
            Assert.InRange((before[frame] - before[0] - (after[frame] - after[0])).Length(), 0, 1e-6);
        static Double3 Sway(int frame)
        {
            (double sin, double cos) = Math.SinCos(2 * Math.PI * frame / 60);
            return new(0.03 * sin, 0.03 * (cos - 1), 0);
        }

        // Legs that are stretched could not follow.
        static DoubleTurn? Bent(string role, int frame) =>
            role.EndsWith("UpLeg", StringComparison.Ordinal) ? DoubleTurn.About('x', -20)
            : role.EndsWith("Leg", StringComparison.Ordinal) ? DoubleTurn.About('x', 20)
            : role.EndsWith("Foot", StringComparison.Ordinal) ? new DoubleTurn(0, 0, 0, 1)
            : null;
    }

    [Fact]
    public void AFigureThatFalls_LiesOnItsSkin_WhenItIsToLie()
    {
        // It tips over backwards about its hips, which sink to its feet: its trunk ends below the ground.
        PolygonMesh mesh = Made(
            new TwoLegs(),
            31,
            (role, frame) => role.EndsWith("Leg", StringComparison.Ordinal) ? null : DoubleTurn.About('x', -4 * frame),
            frame => new(0, 0, -0.03 * frame)
        );

        double[] alone = Lows(false);
        double[] lies = Lows(true);

        Assert.True(alone[^1] < -0.05);
        // Only the moments in which something is below the ground are lifted.
        Assert.All(alone.Zip(lies), low => Assert.Equal(Math.Max(low.First, 0), low.Second, 0.0001));

        double[] Lows(bool isToLie)
        {
            PolygonClip put = new GroundStep(["*"], [], 0) { Lies = isToLie }
                .Run(mesh)
                .Clips.Single();
            var frames = new ClipFrames(mesh.Skin!, put);
            return
            [
                .. Enumerable
                    .Range(0, put.Frames)
                    .Select(frame =>
                    {
                        frames.Take(frame);
                        // Each bone has a triangle of its own.
                        return Enumerable
                            .Range(0, mesh.Points.Length)
                            .Min(point => frames.Moved(point / 3, new Double3(mesh.Points.Span[point])).Z);
                    }),
            ];
        }
    }

    [Fact]
    public void HipsThatAreTooFar_NeverTearTheLegOff()
    {
        PolygonMesh mesh = Made(new TwoLegs(), 31, (_, _) => null, frame => new(0.02 * frame, 0, 0));

        PolygonClip put = new GroundStep(["made"], Both, 0)
        {
            Stands = [KeyValuePair.Create("Left", Always()), KeyValuePair.Create("Right", Always())],
        }
            .Run(mesh)
            .Clips[0];

        (Double3[] hip, Double3[] knee, Double3[] foot) = (
            Way(mesh, put, "LeftUpLeg"),
            Way(mesh, put, "LeftLeg"),
            Way(mesh, put, "LeftFoot")
        );
        for (int frame = 0; frame < 31; frame++)
        {
            Assert.Equal(0.45, (knee[frame] - hip[frame]).Length(), 4);
            Assert.InRange((foot[frame] - hip[frame]).Length(), 0, 0.8706);
        }

        static IReadOnlyList<(double, double)> Always() => [(0, 1)];
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWalkOnTheSpot_HasStandingFeetThatGoBackAtItsSpeed_AndNothingJerks(bool isMeasured)
    {
        // A walk of one second: each foot stands half of it, but goes back at two thirds of the speed only.
        PolygonMesh mesh = Walk();
        var step = new GroundStep(["made"], Both, 0.8);
        if (!isMeasured)
            step = step with
            {
                Stands =
                [
                    KeyValuePair.Create<string, IReadOnlyList<(double, double)>>("Left", [(0, 0.5)]),
                    KeyValuePair.Create<string, IReadOnlyList<(double, double)>>("Right", [(0.5, 1)]),
                ],
            };
        double before = ClipCheck.Of(mesh, "made", 0.8).Feet.MeanSlide;

        PolygonMesh put = step.Run(mesh);

        var after = ClipCheck.Of(put, "made", 0.8);
        Assert.InRange(before, 0.2, 0.6);
        Assert.InRange(after.Feet.MeanSlide, 0, isMeasured ? 0.05 : 0.12);
        Assert.True(after.Loop.IsClosed);
        Assert.InRange(after.Feet.Depth, 0, 0.002);
        foreach (string side in Both)
        {
            // Not one frame changes the speed of the foot more than its own steps did at the most, and a little.
            Assert.InRange(Jerk(Way(put, put.Clips[0], side + "Foot")), 0, Jerk(Way(mesh, mesh.Clips[0], side + "Foot")) + 0.012);
        }
    }

    [Fact]
    public void InAFile_ItIsReadAndWritten_AndEachWrongKeyIsRefusedAtItsPlace()
    {
        PolygonMesh mesh = Walk();
        var step = (GroundStep)
            StepsOf(
                    mesh,
                    """
                    { "do": "ground", "clips": ["made"], "hold": ["Right"], "speed": 1.5, "lies": true, "stands": { "Right": [[0.8, 0.1], [0.3, 0.4]] },
                      "bones": { "RightFoot": "RightFoot" } }
                    """
                )
                .Single();

        Assert.Equal((("made", "Right"), 1.5), ((step.Clips.Single(), step.Hold.Single()), step.Speed));
        Assert.True(step.Lies);
        Assert.Equal([(0.8, 0.1), (0.3, 0.4)], step.Stands.Single().Value);
        Assert.Equal(KeyValuePair.Create("RightFoot", "RightFoot"), Assert.Single(step.Bones));
        byte[] once = Write(new PolygonMeshFile(mesh, [step]));
        Assert.Equal(once, Write(PolygonMeshFile.Read(once)));

        Refused("steps[0].clips[0]: there is no clip 'mde'; the nearest is 'made'", "\"clips\": [\"mde\"]");
        Refused("steps[0].hold[0]: \"Left\" or \"Right\"", "\"clips\": [\"*\"], \"hold\": [\"left\"]");
        Refused("steps[0].hold[1]: this one is named already", "\"clips\": [\"*\"], \"hold\": [\"Left\", \"Left\"]");
        Refused("steps[0].stands.Left: only a foot that 'hold' names", "\"clips\": [\"*\"], \"stands\": { \"Left\": [[0, 1]] }");
        Refused(
            "steps[0].bones.Fot: 'Fot' is nothing that a bone can be",
            "\"clips\": [\"*\"], \"bones\": { \"Fot\": \"Hips\" }"
        );
        Refused(
            "steps[0].bones.LeftFoot: there is no bone of this name",
            "\"clips\": [\"*\"], \"bones\": { \"LeftFoot\": \"LeftFot\" }"
        );

        void Refused(string said, string keys) =>
            Assert.Contains(
                said,
                Assert.Throws<MalformedFileException>(() => StepsOf(mesh, $"{{ \"do\": \"ground\", {keys} }}")).Message
            );
    }

    [Fact]
    public void InCode_WhatIsNotThereIsRefused()
    {
        PolygonMesh mesh = Walk();
        Assert.Contains("no clip 'run'", Refused(new GroundStep(["run"], [], 0)));
        Assert.Contains(
            "'LeftFot'",
            Refused(new GroundStep(["*"], ["Left"], 0) { Bones = [KeyValuePair.Create("LeftFoot", "LeftFot")] })
        );
        Assert.Contains(
            "known as LeftUpLeg",
            Assert
                .Throws<MalformedFileException>(() =>
                    new GroundStep(["*"], ["Left"], 0).Run(ClipFigure.Open(ClipFigure.Model(ClipFigure.Step()), "*"))
                )
                .Message
        );
        Assert.Contains(
            PolygonSkin.None,
            Assert.Throws<MalformedFileException>(() => new GroundStep(["*"], [], 0).Run(Grid(1, 1))).Message
        );
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => new GroundStep(["*"], Both, 0).Run(mesh, null, stop.Token));

        string Refused(GroundStep step) => Assert.Throws<MalformedFileException>(() => step.Run(mesh)).Message;
    }

    /// <summary>A second of walking on the spot, 31 frames, the left foot down in the first half.</summary>
    private static PolygonMesh Walk()
    {
        return Made(new TwoLegs(), 31, Stride, _ => new(0, 0, -0.03));

        static DoubleTurn? Stride(string role, int frame)
        {
            if (!role.EndsWith("Leg", StringComparison.Ordinal))
                return null;
            double t = ((frame / 30.0) + (role[0] == 'L' ? 0 : 0.5)) % 1;
            // In the first half the thigh goes back, in the second it swings to the front with the knee bent.
            double thigh = t < 0.5 ? -8 + (32 * t) : 8 - (32 * (t - 0.5));
            double knee = t < 0.5 ? 0 : 45 * Hop(2 * (t - 0.5));
            return DoubleTurn.About(
                'x',
                role.EndsWith("UpLeg", StringComparison.Ordinal) ? thigh - (knee / 2) : thigh + (knee / 2)
            );
        }
    }

    private static double Hop(double t) => Math.Pow(Math.Sin(Math.PI * t), 2);

    private static PolygonMesh Made(TwoLegs figure, int frames, Func<string, int, DoubleTurn?> turn, Func<int, Double3> way)
    {
        ClipSource source = figure.Clip(frames, turn, way);
        return TwoLegs.Body(source.Skin).With(clips: [source.Clip with { Rate = Rate }]);
    }

    private static Double3[] Way(PolygonMesh mesh, PolygonClip clip, string bone)
    {
        var frames = new ClipFrames(mesh.Skin!, clip);
        return
        [
            .. Enumerable
                .Range(0, clip.Frames)
                .Select(frame =>
                {
                    frames.Take(frame);
                    return frames.Places[mesh.Skin!.Number(bone)];
                }),
        ];
    }

    private static double[] Lowest(PolygonMesh mesh, PolygonClip clip)
    {
        var standing = StandingMoments.Of(
            mesh.With(clips: [clip]).ToModel(),
            mesh.With(clips: [clip]).ToModel().Animations[0],
            0,
            Rate
        );
        return [.. Enumerable.Range(0, clip.Frames).Select(frame => standing.Feet.Min(foot => foot.Lowest[frame]))];
    }

    private static double Jerk(Double3[] way) =>
        Enumerable.Range(1, way.Length - 2).Max(i => (way[i + 1] - (way[i] * 2) + way[i - 1]).Length());
}
