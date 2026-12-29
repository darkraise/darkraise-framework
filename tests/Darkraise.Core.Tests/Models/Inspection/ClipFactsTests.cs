using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Inspection;

namespace Darkraise.Tests.Models.Inspection;

public sealed class ClipFactsTests
{
    private static KeyFacts Keys(Model model) => KeyFacts.Of(model, model.Animations[0]);

    private static LoopFacts Loop(Model model) => LoopInspection.Of(model, model.Animations[0]);

    private static void Negate(float[] values, int key)
    {
        for (int i = key * 4; i < (key * 4) + 4; i++)
            values[i] = -values[i];
    }

    [Fact]
    public void SoundKeys_HaveNoFault()
    {
        KeyFacts facts = Keys(Figures.Swing());

        Assert.Equal((0, 0, 0, 0), (facts.NotFinite, facts.TimesNotGrowing, facts.BadLength, facts.Flipped));
        Assert.InRange(facts.LargestHalfway, 0, 1);
        Assert.Equal("arm", facts.Node);
    }

    [Fact]
    public void AKeyWithTheWrongSign_IsFound_AlthoughThePoseHidesIt()
    {
        Model clean = Figures.Swing();
        Model flipped = Figures.WithValues(clean, values => Negate(values, 5));

        // The key stands against the one before and the one after.
        KeyFacts facts = Keys(flipped);
        Assert.Equal(2, facts.Flipped);
        Assert.Equal(5 / 32.0, facts.At, 1e-6);
        Assert.InRange(facts.LargestHalfway, 0, 1);

        var expected = new Matrix4x4[1];
        var actual = new Matrix4x4[1];
        ModelPose.Sample(clean, clean.Animations[0], 4.5f / 32, expected);
        ModelPose.Sample(flipped, flipped.Animations[0], 4.5f / 32, actual);
        Vector3 there = Vector3.Transform(Vector3.UnitY, expected[0]);
        Assert.True(Vector3.Distance(there, Vector3.Transform(Vector3.UnitY, actual[0])) < 1e-5f);
    }

    [Fact]
    public void AKeyThatStandsFortyDegreesOff_IsAJump()
    {
        Model model = Figures.WithValues(
            Figures.Swing(),
            values =>
            {
                Quaternion turn = Figures.Turn(40);
                (values[64], values[65], values[66], values[67]) = (turn.X, turn.Y, turn.Z, turn.W);
            }
        );

        // 40 degrees in a 32nd of a second are 10.7 in a 120th, on both sides of the key.
        KeyFacts facts = Keys(model);
        Assert.InRange(facts.LargestHalfway, 8, 12);
        Assert.Equal(0.5, facts.At, 1e-6);
    }

    [Fact]
    public void KeysThatAreNoNumbers_NoTurns_OrOutOfOrder_AreCounted()
    {
        Assert.Equal(1, Keys(Figures.WithValues(Figures.Swing(), values => values[9] = float.NaN)).NotFinite);
        Assert.Equal(1, Keys(Figures.WithValues(Figures.Swing(), values => values[3] = 1.1f)).BadLength);
        var clip = new ModelAnimation
        {
            Channels =
            [
                new AnimationChannel
                {
                    Path = AnimationPath.Translation,
                    Times = new float[] { 0, 2, 1 },
                    Values = new float[] { 0, 0, 0, 1, 1, 1, 2 },
                },
            ],
        };
        KeyFacts facts = KeyFacts.Of(Figures.Swing(), clip);
        // Two of the nine values are not there.
        Assert.Equal((1, 2), (facts.TimesNotGrowing, facts.NotFinite));
    }

    [Fact]
    public void AClosedLoop_ThatIsWhole_HasNoJerk()
    {
        LoopFacts facts = Loop(Figures.Swing(startsAt: 0.5f));

        Assert.True(facts.IsClosed);
        Assert.InRange(facts.Ratio, 0, 0.3);
        Assert.False(facts.IsStill);
        Assert.Equal(0.5, facts.StartsAt);
    }

    [Fact]
    public void AnOpenLoop_ThatIsWhole_GoesOnWithOneMoreStep()
    {
        // 32 of 32 frames: the seam is a step like the others, whatever rate it is sampled at.
        LoopFacts facts = Loop(Figures.Swing(32));

        Assert.False(facts.IsClosed);
        Assert.InRange(facts.Ratio, 0.9, 1.05);
    }

    [Fact]
    public void ALoopThatLacksAnEighth_IsFound_OpenOrClosedWithACopyOfItsFirstKey()
    {
        LoopFacts open = Loop(Figures.Swing(28));
        LoopFacts closed = Loop(Figures.Swing(28, isClosedByCopy: true));

        // 24.9 degrees to go against 5.9 in the largest step.
        Assert.False(open.IsClosed);
        Assert.InRange(open.Ratio, 3.5, 5);
        Assert.Equal("arm", open.Node);
        Assert.True(closed.IsClosed);
        Assert.InRange(closed.Ratio, 1.6, 6);
    }

    [Theory]
    [InlineData(AnimationPath.Scale)]
    [InlineData(AnimationPath.Weights)]
    public void AThingThatOnlyGrows_OrChangesItsShape_IsMeasuredToo(AnimationPath path)
    {
        LoopFacts whole = Loop(Figures.Swelling(path));
        LoopFacts cut = Loop(Figures.Swelling(path, keys: 25));

        Assert.Equal((true, false), (whole.IsClosed, whole.IsStill));
        Assert.InRange(whole.Ratio, 0, 0.3);
        // The last quarter is gone: 0.2 to go against 0.039 in the largest step.
        Assert.False(cut.IsClosed);
        Assert.InRange(cut.Ratio, 4.8, 5.4);
        Assert.Equal(("drop", path), (cut.Node, cut.Path));
    }

    [Fact]
    public void AClipThatDoesNotMove_IsStill()
    {
        LoopFacts facts = Loop(Figures.Swing(isStill: true));

        Assert.Equal((true, 0.0), (facts.IsStill, facts.Ratio));
    }

    [Fact]
    public void ABoneWithoutNumbers_IsLeftOutAndTold()
    {
        LoopFacts facts = Loop(Figures.WithValues(Figures.Swing(), values => values[9] = float.NaN));

        Assert.Equal(1, facts.NotFinite);
        Assert.True(double.IsFinite(facts.Ratio));
    }

    [Fact]
    public void TurnsPerFrame_AreMeasuredTheSame_AndWholeRoundsDoNotCount()
    {
        // 16 frames of a swing, and a wheel that turns once: from 337.5 degrees on to 0.
        List<double[]> whole = [.. Enumerable.Range(0, 16).Select(f => new[] { 30 * Math.Sin(f * Math.PI / 8), f * 22.5 })];

        LoopFacts open = LoopInspection.Of(whole, ["arm", "wheel"]);
        LoopFacts cut = LoopInspection.Of(whole[..12], ["arm", "wheel"]);
        LoopFacts closed = LoopInspection.Of([.. whole, whole[0]], ["arm", "wheel"]);

        Assert.InRange(open.Ratio, 0.9, 1.05);
        Assert.True(cut.Ratio > 1.5, $"{cut.Ratio}");
        Assert.True(closed.IsClosed);
        Assert.InRange(closed.Ratio, 0, 0.3);
        Assert.Throws<ArgumentException>(() => LoopInspection.Of(whole, ["arm"]));
    }
}
