using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Inspection;

namespace Darkraise.Tests.Models.Inspection;

public sealed class FootFactsTests
{
    private static FootFacts Walk(Model model, double speed = 1, FootContact[]? contacts = null) =>
        FootFacts.Of(model, model.Animations[0], contacts, speed);

    [Fact]
    public void AWalkAtItsSpeed_DoesNotSlide()
    {
        FootFacts facts = Walk(Figures.Walker(), contacts: Figures.Contacts);

        Assert.Equal(["foot.L", "foot.R"], facts.Feet.Select(foot => foot.Name));
        Assert.InRange(facts.MeanSlide, 0, 0.001);
        Assert.InRange(facts.WorstSlide, 0, 0.001);
        Assert.InRange(facts.Depth, 0, 1e-5);
        Assert.InRange(facts.Lift, 0, 1e-5);
        Assert.False(facts.WasGuessed);
        Assert.All(facts.Feet, foot => Assert.Equal(0.5, foot.ContactSeconds, 0.02));
        Assert.All(facts.Feet, foot => Assert.Equal(1, foot.ClaimedShare));
        Assert.Empty(facts.UnknownBones);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FeetTooSlowForTheSpeed_SlideByTheDifference(bool areContactsGiven)
    {
        // The feet go back at 0.9 where the ground goes at 1.
        FootFacts facts = Walk(Figures.Walker(0.9f), contacts: areContactsGiven ? Figures.Contacts : null);

        Assert.Equal(0.1, facts.MeanSlide, 0.002);
        Assert.Equal(0.1, facts.WorstSlide, 0.002);
        Assert.Equal(!areContactsGiven, facts.WasGuessed);
        Assert.All(facts.Feet, foot => Assert.Equal(0.9, foot.Speed, 0.002));
        Assert.All(facts.Feet, foot => Assert.Equal(areContactsGiven ? 1 : 0, foot.ClaimedShare));
    }

    [Fact]
    public void AContactOfOneMoment_ShowsAsAMissingClaim_AndDoesNotHideTheOtherFoot()
    {
        FootFacts facts = Walk(Figures.Walker(0.5f), contacts: [new("foot.L", 0.2, 0.21), new("tail", 0, 1)]);

        Assert.InRange(facts.Feet[0].ClaimedShare, 0.01, 0.05);
        Assert.Equal(0, facts.Feet[1].ClaimedShare);
        Assert.True(facts.Feet[1].WasGuessed);
        Assert.Equal(0.5, facts.MeanSlide, 0.01);
        Assert.Equal(["tail"], facts.UnknownBones);
    }

    [Fact]
    public void FeetUnderAndOverTheGround_AreMeasuredAgainstTheHeight()
    {
        // 5 cm of 1.6 m. The hung feet still have their contact.
        FootFacts sunk = Walk(Figures.Walker(hung: -0.05f));
        FootFacts hung = Walk(Figures.Walker(hung: 0.05f));

        Assert.Equal(0.03125, sunk.Depth, 1e-4);
        Assert.Equal(0.03125, hung.Lift, 1e-4);
        Assert.Equal(0, hung.Depth);
        Assert.All(hung.Feet, foot => Assert.Equal(0.5, foot.ContactSeconds, 0.02));
    }

    [Fact]
    public void AClipThatCarriesTheFigureAlong_IsMeasuredByItsOwnWay()
    {
        FootFacts facts = Walk(Figures.Walker(carried: 1), speed: 3);

        Assert.Equal(1, facts.Speed, 1e-4);
        Assert.InRange(facts.MeanSlide, 0, 0.002);
    }

    [Fact]
    public void AStillChannelOverTheTravel_DoesNotHideIt()
    {
        FootFacts facts = Walk(Figures.UnderAStillTop(Figures.Walker(carried: 1)));

        Assert.Equal(1, facts.Speed, 1e-4);
        Assert.InRange(facts.MeanSlide, 0, 0.002);
        Assert.InRange(Walk(Figures.UnderAStillTop(Figures.Walker(0.9f, carried: 1))).MeanSlide, 0.099, 0.101);
    }

    [Fact]
    public void TheWork_CanBeStopped() =>
        Assert.Throws<OperationCanceledException>(() =>
            FootFacts.Of(
                Figures.Walker(),
                Figures.Walker().Animations[0],
                null,
                1,
                cancellationToken: new CancellationToken(canceled: true)
            )
        );

    [Fact]
    public void ANameThatNoBoneHas_IsTold_AndAModelWithoutBonesHasNoFeet()
    {
        Model model = Figures.Walker();

        FootFacts asked = FootFacts.Of(model, model.Animations[0], null, 1, ["foot.L", "paw"]);

        Assert.Equal("foot.L", Assert.Single(asked.Feet).Name);
        Assert.Equal(["paw"], asked.UnknownBones);
        Model bare = Figures.Swing();
        Assert.Empty(FootFacts.Of(bare, bare.Animations[0], null, 1).Feet);
    }

    [Fact]
    public void AFlatFigure_IsMeasuredByThePointsOfItsSoles()
    {
        // 100 high, 30 frames a second, walking to the right at 120 a second: a standing foot goes back 4 in each frame.
        static FootTrack Foot(float back) =>
            new(
                "foot",
                [
                    .. Enumerable
                        .Range(0, 31)
                        .Select(f =>
                        {
                            float x = f <= 15 ? -back * f : -back * (30 - f);
                            float y = f is > 15 and < 30 ? 8 : 0;
                            return new Vector3[] { new(x, y, 0), new(x + 10, y + 0.5f, 0) };
                        }),
                ]
            );

        var walk = new Vector3(120, 0, 0);
        FootFacts clean = FootFacts.Of([Foot(4)], [new("foot", 0, 0.5)], walk, 30, 100);
        FootFacts slid = FootFacts.Of([Foot(4.4f)], null, walk, 30, 100);

        Assert.InRange(clean.MeanSlide, 0, 1e-4);
        Assert.Equal(1, Assert.Single(clean.Feet).ClaimedShare);
        Assert.Equal(0.1, slid.MeanSlide, 1e-3);
    }

    [Fact]
    public void AStandingFootThatCreeps_IsMeasuredByHowFarItGets()
    {
        // 100 frames of 0.01 each: 1 of a height of 100.
        FootTrack foot = new("foot", [.. Enumerable.Range(0, 101).Select(f => new Vector3[] { new(f * 0.01f, 0, 0) })]);
        FootTrack still = new("foot", [.. Enumerable.Range(0, 101).Select(_ => new Vector3[] { Vector3.Zero })]);

        Assert.Equal(0.01, FootFacts.Of([foot], null, Vector3.Zero, 60, 100).MeanSlide, 1e-5);
        Assert.Equal(0, FootFacts.Of([still], null, Vector3.Zero, 60, 100).MeanSlide);
    }

    [Fact]
    public void APointThatIsNoNumber_IsLeftOutAndTold()
    {
        FootTrack foot = new(
            "foot",
            [.. Enumerable.Range(0, 5).Select(f => new Vector3[] { new(f == 2 ? float.NaN : 0, 0, 0) })]
        );

        FootFacts facts = FootFacts.Of([foot], null, Vector3.UnitX, 30, 100);

        Assert.Equal(1, facts.NotFinite);
        Assert.True(double.IsFinite(facts.MeanSlide + facts.WorstSlide + facts.Depth + facts.Lift));
    }
}
