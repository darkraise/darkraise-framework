using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Adjustments;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class AdjustmentDefaultsTests
{
    public static TheoryData<AdjustmentKind> Tier1 => [.. AdjustmentDefaults.Tier1];

    [Fact]
    public void Tier1ListsExactlyTheNineFrDoc06Kinds()
    {
        Assert.Equal(
            new[]
            {
                AdjustmentKind.Curves,
                AdjustmentKind.Levels,
                AdjustmentKind.HueSaturation,
                AdjustmentKind.BrightnessContrast,
                AdjustmentKind.Exposure,
                AdjustmentKind.Vibrance,
                AdjustmentKind.ColorBalance,
                AdjustmentKind.BlackAndWhite,
                AdjustmentKind.Invert,
            },
            AdjustmentDefaults.Tier1
        );
    }

    [Theory]
    [MemberData(nameof(Tier1))]
    public void EveryDefaultReportsItsOwnKind(AdjustmentKind kind)
    {
        Assert.Equal(kind, AdjustmentDefaults.For(kind).Kind);
    }

    /// <summary>
    /// The engine validates on commit. A default that cannot pass its own Validate() would turn "create an
    /// adjustment layer" into a throw on the command queue rather than a new row in the panel.
    /// </summary>
    [Theory]
    [MemberData(nameof(Tier1))]
    public void EveryDefaultValidates(AdjustmentKind kind)
    {
        AdjustmentDefaults.For(kind).Validate();
    }

    /// <summary>
    /// Every kind except Black &amp; White creates as a no-op, so creating one and doing nothing leaves the
    /// picture untouched. Black &amp; White is deliberately not identity — the standard channel weights are
    /// what the adjustment IS, and a Black &amp; White layer that changed nothing would be the surprise.
    /// </summary>
    [Fact]
    public void CurvesDefaultsToIdentity()
    {
        var curves = Assert.IsType<CurvesParameters>(AdjustmentDefaults.For(AdjustmentKind.Curves));

        Assert.Null(curves.Composite);
        Assert.Null(curves.Red);
        Assert.Null(curves.Green);
        Assert.Null(curves.Blue);
    }

    [Fact]
    public void LevelsDefaultsToTheFullRange()
    {
        var levels = Assert.IsType<LevelsParameters>(AdjustmentDefaults.For(AdjustmentKind.Levels));

        Assert.Equal(0, levels.Composite.InputBlack);
        Assert.Equal(1, levels.Composite.InputWhite);
        Assert.Equal(1, levels.Composite.Gamma);
        Assert.Equal(0, levels.Composite.OutputBlack);
        Assert.Equal(1, levels.Composite.OutputWhite);
        Assert.Null(levels.Red);
    }

    [Fact]
    public void BlackAndWhiteDefaultsToTheStandardChannelWeights()
    {
        var bw = Assert.IsType<BlackAndWhiteParameters>(
            AdjustmentDefaults.For(AdjustmentKind.BlackAndWhite)
        );

        Assert.Equal(40, bw.Reds);
        Assert.Equal(60, bw.Yellows);
        Assert.Equal(40, bw.Greens);
        Assert.Equal(60, bw.Cyans);
        Assert.Equal(20, bw.Blues);
        Assert.Equal(80, bw.Magentas);
        Assert.False(bw.Tint);
    }

    [Fact]
    public void ATierTwoKindIsRefusedRatherThanGuessedAt()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AdjustmentDefaults.For(AdjustmentKind.Posterize)
        );
    }
}
