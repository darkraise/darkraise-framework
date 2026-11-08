namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim.Scml;

public sealed class ScmlLossesTests
{
    private static readonly ScmlLosses None = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, 0);

    [Fact]
    public void ZeroCountsAreOmittedEverywhere()
    {
        Assert.Empty(None.Lines());
        Assert.Empty(None.NeverRestored());
        Assert.Null(None.RestoreOnlyClause());
    }

    [Fact]
    public void CountsUseThousandsSeparatorsAndSingularForms()
    {
        var big = None with { Sheared = 1204, Uncovered = 2, ZeroSizeFrames = 1 };
        Assert.Equal(
            new[]
            {
                "1,204 sheared elements lose their shear.",
                "2 elements showing a frame the build does not have are left out.",
                "1 frame has no width or height.",
            },
            big.NeverRestored().ToArray()
        );
        Assert.Equal("1,204 elements carry shear, which Spriter cannot hold; they export without it.", big.Lines()[0]);
    }

    [Fact]
    public void RestoreOnlyClauseJoinsTheNonZeroItemsInOrder()
    {
        Assert.Equal(
            "Klei's autocompiler drops 3 events and 2 frame durations when it next rebuilds; Compile to anim zip with Restore keeps them.",
            (None with { Events = 3, Durations = 2 }).RestoreOnlyClause()
        );
        Assert.Equal(
            "Klei's autocompiler drops the 30 fps rate when it next rebuilds; Compile to anim zip with Restore keeps them.",
            (None with { NonKleiRate = 30f }).RestoreOnlyClause()
        );
        Assert.Contains("the 29.97 fps rate", (None with { NonKleiRate = 29.97f }).RestoreOnlyClause());
        Assert.Equal(
            new[] { "2 events are not part of SCML.", "Compile to anim zip with Restore keeps them." },
            (None with { Events = 2 }).Lines().ToArray()
        );
        Assert.Equal(
            new[]
            {
                "This animation runs at 30 fps; Klei's compiler writes 40 fps.",
                "Compile to anim zip with Restore keeps them.",
            },
            (None with { NonKleiRate = 30f }).Lines().ToArray()
        );
        Assert.Equal(
            "These animations run at 30 fps; Klei's compiler writes 40 fps.",
            (None with { NonKleiRate = 30f, RateAnimations = 5, Animations = 5 }).Lines()[0]
        );
        Assert.Equal(
            "2 of 5 animations run at 30 fps; Klei's compiler writes 40 fps.",
            (None with { NonKleiRate = 30f, RateAnimations = 2, Animations = 5 }).Lines()[0]
        );
    }
}
