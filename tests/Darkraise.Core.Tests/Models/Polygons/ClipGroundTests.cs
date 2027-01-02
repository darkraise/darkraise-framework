using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Models;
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

    [Theory]
    [InlineData(0.002)]
    [InlineData(0.03)]
    public void AFootThatIsThrownForwardsCloseToTheGround_IsNoStandingOne(double up)
    {
        // It lunges by half a leg in a tenth of a second and stands there.
        PolygonMesh mesh = TwoLegs.Body(new TwoLegs().Skin());
        mesh = new AnimateStep(
            "lunge",
            1,
            [Key(0, 0, 0), Key(0.4, 0, 0), Key(0.45, -0.25f, up), Key(0.5, -0.5f, 0), Key(1, -0.5f, 0)]
        ).Run(mesh);
        double far = Forwards(mesh.Clips[0]);

        PolygonMesh put = new GroundStep(["lunge"], Both, 0).Run(mesh);

        Assert.InRange(far, 0.3, 0.6);
        Assert.Equal(far, Forwards(put.Clips[0]), 2);
        ClipCheck check = ClipCheck.Of(put, "lunge");
        Assert.All(check.Standing.Feet, foot => Assert.InRange(foot.Strays, 0, 0.002));
        Assert.All(check.Standing.Feet, foot => Assert.True(foot.Stands[0] && foot.Stands[^1]));

        static PoseKey Key(double at, float forwards, double up) =>
            new(at)
            {
                Hips = new Vector3(0, forwards / 2, -0.15f),
                Feet =
                [
                    new("Left", new PoseFoot(new Vector3(0, forwards, (float)up), 0)),
                    new("Right", new PoseFoot(Vector3.Zero, 0)),
                ],
            };

        double Forwards(PolygonClip clip)
        {
            Double3[] foot = Way(mesh, clip, "LeftFoot");
            return foot[0].Y - foot[^1].Y;
        }
    }

    [Fact]
    public void AFootThatIsDraggedToAnotherPlace_TakesAStepThere_AndIsNotHeldWhereItWas()
    {
        // Half a leg back in half a second, flat on the ground: no faster than a foot that drifts, but it ends up elsewhere.
        PolygonMesh mesh = new AnimateStep("draw back", 1.5, [Key(0, -0.5f), Key(0.33, -0.5f), Key(0.67, 0), Key(1, 0)]).Run(
            TwoLegs.Body(new TwoLegs().Skin())
        );

        PolygonMesh put = new GroundStep(["draw back"], Both, 0).Run(mesh);

        Double3[] before = Way(mesh, mesh.Clips[0], "LeftFoot");
        Double3[] after = Way(put, put.Clips[0], "LeftFoot");
        Assert.InRange(before[^1].Y - before[0].Y, 0.3, 0.6);
        for (int frame = 0; frame < before.Length; frame++)
            Assert.InRange(Math.Abs(after[frame].Y - before[frame].Y), 0, 0.03);
        Assert.InRange(after.Max(at => at.Z) - after[0].Z, 0.03, 0.12);
        Assert.All(ClipCheck.Of(put, "draw back").Standing.Feet, foot => Assert.InRange(foot.Strays, 0, 0.002));

        static PoseKey Key(double at, float forwards) =>
            new(at)
            {
                Hips = new Vector3(0, forwards / 2, -0.15f),
                Feet = [new("Left", new PoseFoot(new Vector3(0, forwards, 0), 0)), new("Right", new PoseFoot(Vector3.Zero, 0))],
            };
    }

    [Fact]
    public void AFootThatGoesBackWithTheGround_IsPutDownOnIt_WhereOnlyItsLandingTouches()
    {
        // Two leg lengths a second: it lands with its toes down and then goes back 4 % of a leg above the ground.
        const double Speed = 2 * 0.87;
        PolygonMesh mesh = new AnimateStep(
            "run",
            1,
            [
                Foot(0, -0.35f, 0, 20),
                Foot(0.05, -0.25f, 0.04f, 0),
                Foot(0.35, 0.35f, 0.04f, 0),
                Foot(0.6, 0.3f, 0.4f, 0),
                Foot(0.85, -0.35f, 0.3f, 0),
            ]
        )
        {
            Loop = true,
        }.Run(TwoLegs.Body(new TwoLegs().Skin()));
        double before = Left(mesh).Share;

        PolygonMesh put = new GroundStep(["run"], Both, Speed).Run(mesh);

        Assert.InRange(before, 0, 0.1);
        Assert.InRange(Left(put).Share, 0.25, 0.45);
        Assert.InRange(ClipCheck.Of(put, "run", Speed).Feet.Feet.Single(foot => foot.Name == "LeftFoot").MeanSlide, 0, 0.2);

        static StandingFoot Left(PolygonMesh mesh) =>
            ClipCheck.Of(mesh, "run", Speed).Standing.Feet.Single(foot => foot.Name == "LeftFoot");

        static PoseKey Foot(double at, float back, float up, double pitch) =>
            new(at)
            {
                Hips = new Vector3(0, 0, -0.12f),
                Feet =
                [
                    new("Left", new PoseFoot(new Vector3(0, back, up), pitch)),
                    new("Right", new PoseFoot(new Vector3(0, 0, 0.3f), 0)),
                ],
            };
    }

    [Fact]
    public void FeetThatHoverAndDrift_InAClipThatStaysInItsPlace_StandOnTheGround()
    {
        // The left foot dips once by 3 % of a leg, and there alone the clip as a whole is put down.
        PolygonMesh mesh = new AnimateStep(
            "guard",
            2,
            [Key(0, 0.03f, 0), Key(0.4, 0.03f, 0.02f), Key(0.5, 0, 0.03f), Key(0.6, 0.03f, 0.02f), Key(1, 0.03f, 0)]
        ).Run(TwoLegs.Body(new TwoLegs().Skin()));
        double before = Shares(new GroundStep(["guard"], [], 0).Run(mesh)).Max();

        PolygonMesh put = new GroundStep(["guard"], Both, 0).Run(mesh);

        Assert.InRange(before, 0, 0.3);
        Assert.All(Shares(put), share => Assert.Equal(1, share));
        ClipCheck check = ClipCheck.Of(put, "guard");
        Assert.All(check.Standing.Feet, foot => Assert.InRange(foot.Strays, 0, 0.002));
        Assert.InRange(check.Feet.Depth, 0, 0.002);
        Assert.Equal(0, check.Standing.LongestInTheAir);

        static IEnumerable<double> Shares(PolygonMesh mesh) =>
            ClipCheck.Of(mesh, "guard").Standing.Feet.Select(foot => foot.Share);

        static PoseKey Key(double at, float up, float drift) => Feet(at, new(drift, 0, up), new(-drift, 0, 0.03f));
    }

    [Fact]
    public void AFootThatTurnsOnItsToesAndBackOnItsHeel_ComesBackWithAStep_WhileTheOtherStands()
    {
        // Held by the point that carries it, it would end 10 cm beside where it began; the clip is a loop.
        PolygonMesh mesh = new AnimateStep(
            "pivot",
            2,
            [Key(0, 0, 0), Key(0.2, 0, 30), Key(0.4, 40, 30), Key(0.6, 40, -20), Key(0.8, 0, -20)]
        )
        {
            Loop = true,
        }.Run(TwoLegs.Body(new TwoLegs().Skin()));

        PolygonMesh put = new GroundStep(["pivot"], Both, 0).Run(mesh);

        ClipCheck check = ClipCheck.Of(put, "pivot");
        Assert.True(check.Loop.IsClosed);
        Assert.Equal(0, check.Standing.LongestInTheAir);
        Assert.All(check.Standing.Feet, foot => Assert.InRange(foot.Strays, 0, 0.004));
        Assert.Equal(1, check.Standing.Feet.Single(foot => foot.Name == "RightFoot").Share);
        Assert.InRange(check.Standing.Feet.Single(foot => foot.Name == "LeftFoot").Share, 0.75, 0.95);

        static PoseKey Key(double at, float turned, double pitch) =>
            new(at)
            {
                Hips = new Vector3(0, 0, -0.12f),
                Turn = [new("LeftFoot", new Vector3(0, 0, turned))],
                Feet = [new("Left", new PoseFoot(default, pitch)), new("Right", new PoseFoot(default, 0))],
            };
    }

    [Fact]
    public void AFootThatIsDraggedWhileTheOtherSwings_WaitsForItAndThenSteps()
    {
        PolygonMesh mesh = new AnimateStep(
            "back",
            1,
            [
                Feet(0, default, default),
                Feet(0.2, default, default),
                Feet(0.3, new(0, -0.22f, 0.12f), new(0, 0.15f, 0)),
                Feet(0.4, new(0, -0.44f, 0), new(0, 0.3f, 0)),
                Feet(1, new(0, -0.44f, 0), new(0, 0.3f, 0)),
            ]
        ).Run(TwoLegs.Body(new TwoLegs().Skin()));
        Assert.InRange(ClipCheck.Of(mesh, "back").Standing.Feet.Single(foot => foot.Name == "RightFoot").Strays, 0.1, 0.3);

        PolygonMesh put = new GroundStep(["back"], Both, 0).Run(mesh);

        StandingMoments standing = ClipCheck.Of(put, "back").Standing;
        Assert.Equal(0, standing.LongestInTheAir);
        Assert.All(standing.Feet, foot => Assert.InRange(foot.Strays, 0, 0.004));
        Assert.All(standing.Feet, foot => Assert.True(foot.Stands[^1] && foot.Stands[0]));
        // It gets where it was dragged to.
        Assert.InRange((Way(put, put.Clips[0], "RightFoot")[^1] - Way(mesh, mesh.Clips[0], "RightFoot")[^1]).Length(), 0, 0.02);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-56)]
    public void FeetThatShootApartAlongTheGround_StepOneAfterTheOther(float turned)
    {
        // A lunge as a sword attack has it: in a tenth of a second one foot goes forwards, the other back, and neither leaves the
        // ground. The one that goes back may turn outwards on its toes meanwhile; as long as it waits it stands as it stood.
        (Vector3 left, Vector3 right) = (new(0, -0.4f, 0), new(0, 0.3f, 0));
        PolygonMesh mesh = new AnimateStep(
            "lunge",
            1,
            [
                Lunge(0, default, default, 0, 0),
                Lunge(0.3, default, default, 0, 0),
                Lunge(1 / 3.0, left / 2, right / 3, turned / 2, turned == 0 ? 0 : 10),
                Lunge(1.1 / 3, left, right * (2 / 3f), turned, 0),
                Lunge(0.4, left, right, turned, 0),
                Lunge(1, left, right, turned, 0),
            ]
        ).Run(TwoLegs.Body(new TwoLegs().Skin()));

        PolygonMesh put = new GroundStep(["lunge"], Both, 0).Run(mesh);

        StandingMoments standing = ClipCheck.Of(put, "lunge").Standing;
        Assert.Equal(0, standing.LongestInTheAir);
        Assert.All(standing.Feet, foot => Assert.InRange(foot.Strays, 0, 0.004));
        // The one that is down first goes when it did, and the other gets where it was to be.
        Assert.InRange(Way(put, put.Clips[0], "LeftFoot")[13].Y - Way(mesh, mesh.Clips[0], "LeftFoot")[13].Y, -0.02, 0.02);
        foreach (string bone in (string[])["RightFoot", "RightToeBase"])
            Assert.InRange((Way(put, put.Clips[0], bone)[^1] - Way(mesh, mesh.Clips[0], bone)[^1]).Length(), 0, 0.02);

        static PoseKey Lunge(double at, Vector3 left, Vector3 right, float turned, double pitch) =>
            new(at)
            {
                Hips = new Vector3(0, 0, -0.12f),
                Turn = [new("RightFoot", new Vector3(0, 0, turned))],
                Feet = [new("Left", new PoseFoot(left, 0)), new("Right", new PoseFoot(right, pitch))],
            };
    }

    [Theory]
    [InlineData(2, 4, true)]
    [InlineData(4, 2, false)]
    [InlineData(3, 3, false)]
    public void OfTwoFeet_TheOneThatIsDownFirstGoesFirst_AndAtATieTheOneWithTheLongerWay(int left, int right, bool isLeftFirst)
    {
        // The left foot goes less far.
        PoseKey At(int frame) =>
            Feet(
                frame / 30.0,
                new(0, -0.25f * Math.Clamp((frame - 9) / (float)left, 0, 1), 0),
                new(0, 0.4f * Math.Clamp((frame - 9) / (float)right, 0, 1), 0)
            );
        PolygonMesh mesh = new AnimateStep(
            "lunge",
            1,
            [.. Enumerable.Range(0, 31).Where(i => i is 0 or 30 or > 7 and < 15).Select(At)]
        ).Run(TwoLegs.Body(new TwoLegs().Skin()));

        PolygonMesh put = new GroundStep(["lunge"], Both, 0).Run(mesh);

        Assert.Equal(0, ClipCheck.Of(put, "lunge").Standing.LongestInTheAir);
        foreach (string side in Both)
        {
            double late = Way(put, put.Clips[0], side + "Foot")[13].Y - Way(mesh, mesh.Clips[0], side + "Foot")[13].Y;
            if (side == "Left" == isLeftFirst)
                Assert.InRange(late, -0.02, 0.02);
            else
                Assert.True(Math.Abs(late) > 0.15, $"{side}: {late}");
        }
    }

    [Theory]
    [InlineData(0.05f, false)]
    [InlineData(0.08f, false)]
    [InlineData(0.05f, true)]
    public void AHopToAnotherPlace_StaysOne(float up, bool isLoop)
    {
        (Vector3 there, Vector3 between) = (new(0, -0.25f, 0), new(0, -0.125f, up));
        PoseKey[] keys = isLoop
            ?
            [
                Hop(0, default),
                Hop(0.2, default),
                Hop(0.3, between),
                Hop(0.4, there),
                Hop(0.7, there),
                Hop(0.8, between),
                Hop(0.9, default),
            ]
            : [Hop(0, default), Hop(0.35, default), Hop(0.5, between), Hop(0.65, there), Hop(1, there)];
        PolygonMesh mesh = new AnimateStep("hop", isLoop ? 2 : 1, keys) { Loop = isLoop }.Run(TwoLegs.Body(new TwoLegs().Skin()));
        double before = ClipCheck.Of(mesh, "hop").Standing.LongestInTheAir;
        Assert.InRange(before, 0.1, 0.4);

        PolygonMesh put = new GroundStep(["hop"], Both, 0).Run(mesh);

        Assert.InRange(ClipCheck.Of(put, "hop").Standing.LongestInTheAir, before, before + 0.15);
        // Both feet go together, as they did.
        foreach ((Double3 left, Double3 right) in Way(put, put.Clips[0], "LeftFoot").Zip(Way(put, put.Clips[0], "RightFoot")))
            Assert.InRange(Math.Abs(left.Y - right.Y), 0, 0.02);

        static PoseKey Hop(double at, Vector3 to) => Feet(at, to, to);
    }

    [Theory]
    [InlineData(0.05f, 0)]
    [InlineData(0.07f, 0)]
    [InlineData(0.05f, 0.1)]
    public void AHopThatIsTypedUpAcrossAndDown_StaysOneToo(float up, double hangs)
    {
        // Both soles are up already when the feet begin to go sideways.
        Vector3 there = new(0, -0.4f, 0);
        PolygonMesh mesh = new AnimateStep(
            "hop",
            1,
            [
                Hop(0, default),
                Hop(0.2, default),
                Hop(0.28, new(0, 0, up)),
                Hop(0.281 + hangs, new(0, 0, up)),
                Hop(0.55, there + new Vector3(0, 0, up)),
                Hop(0.63, there),
                Hop(1, there),
            ]
        ).Run(TwoLegs.Body(new TwoLegs().Skin()));
        double before = ClipCheck.Of(mesh, "hop").Standing.LongestInTheAir;
        Assert.InRange(before, 0.2, 0.5);

        PolygonMesh put = new GroundStep(["hop"], Both, 0).Run(mesh);

        Assert.InRange(ClipCheck.Of(put, "hop").Standing.LongestInTheAir, before - 0.05, before + 0.15);
        Assert.InRange(Lowest(put, put.Clips[0]).Max(), Lowest(mesh, mesh.Clips[0]).Max() - 0.005, 0.1);

        static PoseKey Hop(double at, Vector3 to) => Feet(at, to, to);
    }

    [Fact]
    public void AKick_KeepsItsHeight_ThoughTheOtherFootSlidesUnderIt()
    {
        (Vector3 slid, Vector3 down) = (new(0, -0.3f, 0), new(0, -0.3f, 0));
        PolygonMesh mesh = new AnimateStep(
            "kick",
            1,
            [
                Feet(0, default, default),
                Feet(0.2, default, default),
                Feet(0.3, default, new(0, -0.4f, 0.5f)),
                Feet(0.4, slid, new(0, -0.9f, 0.9f)),
                Feet(0.5, slid, new(0, -0.9f, 0.9f)),
                Feet(0.7, slid, down),
                Feet(1, slid, down),
            ]
        ).Run(TwoLegs.Body(new TwoLegs().Skin()));

        PolygonMesh put = new GroundStep(["kick"], Both, 0).Run(mesh);

        // A foot that has left the ground is clear of it by 3.5 % of the height, 6 cm, from its first frame on.
        foreach ((Double3 at, Double3 before) in Way(put, put.Clips[0], "RightFoot").Zip(Way(mesh, mesh.Clips[0], "RightFoot")))
            Assert.InRange((at - before).Length(), 0, 0.061);
    }

    [Fact]
    public void AFootThatGoesTwice_WhileTheOtherIsUnderWay_IsPutAsWell()
    {
        // The left foot goes on along the ground from the second frame on; the right one goes back and forth meanwhile.
        PoseKey At(double at, float back) =>
            Feet(at, new(0, -2 * (Math.Clamp((float)at, 0.1f, 0.6f) - 0.1f), 0), new(0, back, 0));
        PolygonMesh mesh = new AnimateStep(
            "twice",
            2,
            [At(0, 0), At(0.1, 0), At(0.15, 0), At(0.2, 0.2f), At(0.35, 0.2f), At(0.4, 0), At(0.6, 0), At(1, 0)]
        ).Run(TwoLegs.Body(new TwoLegs().Skin()));

        PolygonMesh put = new GroundStep(["twice"], Both, 0).Run(mesh);

        put.Check();
        Assert.All(ClipCheck.Of(put, "twice").Standing.Feet, foot => Assert.InRange(foot.Share, 0.1, 1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WhateverTheFeetDo_TheyArePut_AndNoneThatIsHighIsPulledDown(int seed)
    {
        const int Clips = 80;
        var random = new Random(seed);
        PolygonMesh body = TwoLegs.Body(new TwoLegs().Skin());
        for (int clip = 0; clip < Clips; clip++)
        {
            int keys = random.Next(3, 10);
            PoseKey[] poses = [.. Enumerable.Range(0, keys).Select(key => Feet(key / (keys - 1.0), Somewhere(), Somewhere()))];
            PolygonMesh mesh = new AnimateStep("odd", 0.4 + (2 * random.NextDouble()), poses) { Loop = false }.Run(body);
            if (random.Next(2) == 0)
                mesh = new AnimateStep("odd", 0.4 + (2 * random.NextDouble()), [.. poses[..^1]]) { Loop = true }.Run(body);

            PolygonMesh put = new GroundStep(["odd"], Both, 0).Run(mesh);

            put.Check();
            // A clip that never touches the ground is set down as a whole.
            double lowest = Lowest(mesh, mesh.Clips[0]).Min();
            foreach (string side in Both)
            {
                double before = Way(mesh, mesh.Clips[0], side + "Foot").Max(at => at.Z) - lowest;
                double after = Way(put, put.Clips[0], side + "Foot").Max(at => at.Z);
                if (before > 0.3)
                    Assert.True(
                        after > before - 0.1,
                        $"seed {seed}, clip {clip}: {side} was up {before:0.00} m and is {after:0.00}"
                    );
            }
        }

        // On the ground as often as in the air.
        Vector3 Somewhere() =>
            new(0, ((float)random.NextDouble() - 0.5f) * 0.8f, random.Next(3) == 0 ? (float)random.NextDouble() * 0.5f : 0);
    }

    [Fact]
    public void WhereTheFileSaysWhenTheOtherFootStands_ThatCounts_AndNotHowItMoves()
    {
        (Vector3 left, Vector3 right) = (new(0, -0.44f, 0), new(0, 0.3f, 0));
        PolygonMesh mesh = new AnimateStep(
            "back",
            1,
            [
                Feet(0, default, default),
                Feet(0.2, default, default),
                Feet(0.3, new(0, -0.22f, 0.12f), new(0, 0.15f, 0)),
                Feet(0.4, left, right),
                Feet(1, left, right),
            ]
        ).Run(TwoLegs.Body(new TwoLegs().Skin()));
        Double3[] was = Way(mesh, mesh.Clips[0], "RightFoot");

        // The left foot stands all the time: nothing has to wait for it.
        PolygonMesh put = Given((0, 1));
        foreach ((Double3 at, Double3 before) in Way(put, put.Clips[0], "RightFoot").Zip(was))
            Assert.InRange(Math.Abs(at.Y - before.Y), 0, 0.03);

        // It is away for longer than it moves: the right one goes when it is down by the file.
        put = Given((0, 0.2), (0.7, 1));
        Double3[] waits = Way(put, put.Clips[0], "RightFoot");
        Assert.All(waits[..21], at => Assert.InRange(Math.Abs(at.Y - was[0].Y), 0, 0.01));
        Assert.InRange((waits[^1] - was[^1]).Length(), 0, 0.02);
        Assert.Equal(0, ClipCheck.Of(put, "back").Standing.LongestInTheAir);

        PolygonMesh Given(params (double From, double To)[] spans) =>
            new GroundStep(["back"], Both, 0)
            {
                Stands = [KeyValuePair.Create("Left", (IReadOnlyList<(double From, double To)>)spans)],
            }.Run(mesh);
    }

    [Fact]
    public void ASoleThatGoesWithTheShinToo_IsHeldAsWell()
    {
        // A big boot: nearly half of what moves its sole is the shin, which turns with each place the foot is put to.
        PolygonMesh body = TwoLegs.Body(new TwoLegs().Skin(), 0.4f);
        PolygonSkin skin = body.Skin!;
        JointInfluences[] weights =
        [
            .. skin
                .Weights.ToArray()
                .Select(at =>
                    skin.Bones[at.Joint0].Name is "LeftFoot" or "RightFoot" or "LeftToeBase" or "RightToeBase"
                        ? new JointInfluences(
                            at.Joint0,
                            (ushort)
                                skin.Number(
                                    skin.Bones[at.Joint0].Name.StartsWith("Left", StringComparison.Ordinal)
                                        ? "LeftLeg"
                                        : "RightLeg"
                                ),
                            0,
                            0,
                            new(0.55f, 0.45f, 0, 0)
                        )
                        : at
                ),
        ];
        PolygonMesh boots = body.With(skin: new PolygonSkin { Bones = skin.Bones, Weights = weights });
        // The hips go back over a foot that stays: its leg ends up stretched, with the shin turned by far more than at rest.
        PoseKey last = Feet(1, new(0, -0.1f, 0), new(0, 0.09f, 0)) with
        {
            Hips = new Vector3(0, 0.45f, -0.12f),
        };
        PolygonMesh mesh = new AnimateStep("lean", 1, [Feet(0, default, default), last]).Run(boots);

        StandingMoments standing = ClipCheck.Of(new GroundStep(["lean"], Both, 0).Run(mesh), "lean").Standing;

        Assert.All(standing.Feet, foot => Assert.Equal(1, foot.Share));
        Assert.All(standing.Feet, foot => Assert.InRange(foot.Strays, 0, 0.0005));
    }

    [Fact]
    public void ASmallHop_StaysOne()
    {
        // Both feet are up by 7 % of a leg at the most, for a third of a second, which is slower than anything falls.
        PolygonMesh mesh = new AnimateStep("hop", 1, [Key(0, 0), Key(0.33, 0), Key(0.5, 0.07f), Key(0.67, 0), Key(1, 0)]).Run(
            TwoLegs.Body(new TwoLegs().Skin())
        );

        PolygonMesh put = new GroundStep(["hop"], Both, 0).Run(mesh);

        double[] lowest = Lowest(put, put.Clips[0]);
        Assert.InRange(lowest.Max(), 0.05, 0.07);
        Assert.InRange(ClipCheck.Of(put, "hop").Standing.LongestInTheAir, 0.2, 0.4);

        static PoseKey Key(double at, float up) => Feet(at, new(0, 0, up), new(0, 0, up));
    }

    [Fact]
    public void AFootThatIsHeldUp_IsNotPutDown()
    {
        PolygonMesh mesh = new AnimateStep(
            "stork",
            1,
            [Feet(0, new(0, 0, 0.15f), default), Feet(1, new(0, 0, 0.15f), default)]
        ).Run(TwoLegs.Body(new TwoLegs().Skin()));

        PolygonMesh put = new GroundStep(["stork"], Both, 0).Run(mesh);

        foreach ((Double3 a, Double3 b) in Way(mesh, mesh.Clips[0], "LeftFoot").Zip(Way(put, put.Clips[0], "LeftFoot")))
            Assert.InRange((a - b).Length(), 0, 0.001);
    }

    [Fact]
    public void AFootThatCannotBeHeld_IsTold()
    {
        PolygonMesh far = Made(new TwoLegs(), 31, (_, _) => null, frame => new(0.02 * frame, 0, 0));
        var always = new GroundStep(["made"], ["Left"], 0) { Stands = [KeyValuePair.Create("Left", Always())] };

        string note = Assert.Single(Told(far, always));
        Assert.Contains("the clip 'made'", note);
        Assert.Contains("left leg does not reach the ground", note);
        // One that is held up all the time.
        PolygonMesh stork = new AnimateStep(
            "stork",
            1,
            [Feet(0, new(0, 0, 0.15f), default), Feet(1, new(0, 0, 0.15f), default)]
        ).Run(TwoLegs.Body(new TwoLegs().Skin()));
        Assert.Contains("'stork' the left foot stands at no moment", Assert.Single(Told(stork, new GroundStep(["*"], Both, 0))));
        PolygonMesh still = new AnimateStep("still", 1, [Feet(0, default, default), Feet(1, default, default)]).Run(
            TwoLegs.Body(new TwoLegs().Skin())
        );
        Assert.Empty(Told(still, new GroundStep(["*"], Both, 0)));

        static IReadOnlyList<(double, double)> Always() => [(0, 1)];

        static string[] Told(PolygonMesh mesh, GroundStep step)
        {
            var work = new PolygonWork(mesh);
            work.Do(step);
            return [.. work.Notes];
        }
    }

    private static PoseKey Feet(double at, Vector3 left, Vector3 right) =>
        new(at)
        {
            Hips = new Vector3(0, 0, -0.12f),
            Feet = [new("Left", new PoseFoot(left, 0)), new("Right", new PoseFoot(right, 0))],
        };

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
