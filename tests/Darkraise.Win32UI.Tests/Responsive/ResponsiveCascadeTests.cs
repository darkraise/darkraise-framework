namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Layout.Responsive;
using Xunit;

public class ResponsiveCascadeTests
{
    private static ResponsiveRuleSet Cols(params (int Min, int Value)[] rules)
    {
        var set = new ResponsiveRuleSet();
        foreach (var (min, value) in rules)
            set.Add(ResponsiveProperty.GridCols, min, value);
        return set;
    }

    [Fact]
    public void BelowEveryThreshold_ReturnsBaseline()
    {
        var set = Cols((768, 2), (1280, 4));

        Assert.Equal(1, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 500, 1));
    }

    [Theory]
    [InlineData(767, 1)]
    [InlineData(768, 2)] // inclusive: >= not >
    [InlineData(1279, 2)]
    [InlineData(1280, 4)]
    [InlineData(4000, 4)]
    public void HighestActiveRuleWins(int width, int expected)
    {
        var set = Cols((768, 2), (1280, 4));

        Assert.Equal(expected, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, width, 1));
    }

    [Fact]
    public void DeclarationOrderBreaksTiesAtEqualThresholds()
    {
        var set = Cols((768, 2), (768, 3));

        Assert.Equal(3, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 800, 1));
    }

    [Fact]
    public void RulesDeclaredOutOfOrderStillResolveByThreshold()
    {
        var set = Cols((1280, 4), (768, 2));

        Assert.Equal(2, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 800, 1));
        Assert.Equal(4, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 1300, 1));
    }

    [Fact]
    public void RulesForOtherPropertiesAreIgnored()
    {
        var set = Cols((768, 2));
        set.Add(ResponsiveProperty.Visible, 768, false);

        Assert.Equal(2, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 800, 1));
        Assert.Equal(false, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.Visible, 800, true));
    }

    [Fact]
    public void NarrowingRevertsToBaseline()
    {
        var set = Cols((768, 2));

        Assert.Equal(2, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 900, 1));
        Assert.Equal(1, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 600, 1));
    }

    [Fact]
    public void BaseRuleAtZeroAlwaysApplies()
    {
        var set = Cols((0, 9));

        Assert.Equal(9, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 0, 1));
        Assert.Equal(9, ResponsiveCascade.Resolve(set.Rules, ResponsiveProperty.GridCols, 5000, 1));
    }

    [Theory]
    [InlineData(100, -1)]
    [InlineData(700, 640)]
    [InlineData(760, 640)]
    [InlineData(768, 768)]
    [InlineData(5000, 768)]
    public void BucketIsHighestActiveThreshold(int width, int expected)
    {
        var set = new ResponsiveRuleSet();
        set.Add(ResponsiveProperty.Visible, 640, true);
        set.Add(ResponsiveProperty.GridCols, 768, 2);

        Assert.Equal(expected, ResponsiveCascade.Bucket(set.Rules, width));
    }

    [Fact]
    public void EmptyRuleSetHasNoBucket()
    {
        Assert.Equal(-1, ResponsiveCascade.Bucket(new ResponsiveRuleSet().Rules, 900));
    }
}
