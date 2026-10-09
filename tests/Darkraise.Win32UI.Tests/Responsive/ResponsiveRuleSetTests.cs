namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Layout.Responsive;
using Xunit;

public class ResponsiveRuleSetTests
{
    [Fact]
    public void BreakpointValuesAreWebStandardThresholds()
    {
        Assert.Equal(0, (int)Breakpoint.Base);
        Assert.Equal(480, (int)Breakpoint.Xs);
        Assert.Equal(640, (int)Breakpoint.Sm);
        Assert.Equal(768, (int)Breakpoint.Md);
        Assert.Equal(1024, (int)Breakpoint.Lg);
        Assert.Equal(1280, (int)Breakpoint.Xl);
        Assert.Equal(1536, (int)Breakpoint.Xxl);
    }

    [Fact]
    public void NewSetIsEmpty()
    {
        var set = new ResponsiveRuleSet();

        Assert.True(set.IsEmpty);
        Assert.Empty(set.Rules);
        Assert.Equal(int.MinValue, set.LastBucket);
    }

    [Fact]
    public void AddRecordsRuleInDeclarationOrder()
    {
        var set = new ResponsiveRuleSet();
        set.Add(ResponsiveProperty.Width, 768, 200);
        set.Add(ResponsiveProperty.Width, 1024, 320);

        Assert.False(set.IsEmpty);
        Assert.Equal(2, set.Rules.Count);
        Assert.Equal(768, set.Rules[0].MinWidth);
        Assert.Equal(320, set.Rules[1].Value);
    }

    [Fact]
    public void BaselineIsCapturedOnceAndNotOverwritten()
    {
        var set = new ResponsiveRuleSet();
        set.CaptureBaseline(ResponsiveProperty.Width, 100);
        set.CaptureBaseline(ResponsiveProperty.Width, 999);

        Assert.True(set.TryGetBaseline(ResponsiveProperty.Width, out var baseline));
        Assert.Equal(100, baseline);
    }

    [Fact]
    public void BaselineCanBeNull()
    {
        var set = new ResponsiveRuleSet();
        set.CaptureBaseline(ResponsiveProperty.LayoutManager, null);
        set.CaptureBaseline(ResponsiveProperty.LayoutManager, "not this");

        Assert.True(set.TryGetBaseline(ResponsiveProperty.LayoutManager, out var baseline));
        Assert.Null(baseline);
    }

    [Fact]
    public void AppliedRoundTrips()
    {
        var set = new ResponsiveRuleSet();
        Assert.False(set.TryGetApplied(ResponsiveProperty.Visible, out _));

        set.SetApplied(ResponsiveProperty.Visible, false);

        Assert.True(set.TryGetApplied(ResponsiveProperty.Visible, out var applied));
        Assert.Equal(false, applied);
    }
}
