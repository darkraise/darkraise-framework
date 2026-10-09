namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ResponsiveBuilderTests
{
    public ResponsiveBuilderTests() => ThemeManager.Initialize();

    [Fact]
    public void HideBelowHidesUnderThresholdAndShowsAtOrAbove()
    {
        var panel = View.Panel().HideBelow(Breakpoint.Md).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(500);
        Assert.False(panel.Visible);

        panel.ApplyResponsive(768);
        Assert.True(panel.Visible);

        panel.ApplyResponsive(700);
        Assert.False(panel.Visible);
    }

    [Fact]
    public void VisibleAtDeclaresAnExplicitCascade()
    {
        var panel = View.Panel().VisibleAt(Breakpoint.Lg, false).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(800);
        Assert.True(panel.Visible);

        panel.ApplyResponsive(1100);
        Assert.False(panel.Visible);
    }

    [Fact]
    public void WidthAtAppliesFromThresholdUp()
    {
        var panel = View.Panel().Width(100).WidthAt(Breakpoint.Lg, 320).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(800);
        Assert.Equal(100, panel.Width);

        panel.ApplyResponsive(1100);
        Assert.Equal(320, panel.Width);
    }

    [Fact]
    public void HeightAtAppliesFromThresholdUp()
    {
        var panel = View.Panel().Height(40).HeightAt(Breakpoint.Md, 90).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(500);
        Assert.Equal(40, panel.Height);

        panel.ApplyResponsive(900);
        Assert.Equal(90, panel.Height);
    }

    [Fact]
    public void PaddingAtAppliesFromThresholdUp()
    {
        var panel = View.Panel().Padding(4).PaddingAt(Breakpoint.Sm, new Padding(16)).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(500);
        Assert.Equal(4, panel.Padding.Left);

        panel.ApplyResponsive(700);
        Assert.Equal(16, panel.Padding.Left);
    }

    [Fact]
    public void MarginAtAppliesFromThresholdUp()
    {
        var panel = View.Panel().Margin(2).MarginAt(Breakpoint.Sm, new Margin(12)).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(500);
        Assert.Equal(2, panel.Margin.Left);

        panel.ApplyResponsive(700);
        Assert.Equal(12, panel.Margin.Left);
    }

    [Fact]
    public void ArbitraryPixelThresholdWorks()
    {
        var panel = View.Panel().WidthAt(900, 250).Build();
        panel.IsVisualNode = true;

        panel.ApplyResponsive(899);
        Assert.False(panel.HasExplicitWidth);

        panel.ApplyResponsive(900);
        Assert.Equal(250, panel.Width);
    }

    [Fact]
    public void RulesChainFluently()
    {
        var panel = View.Panel().WidthAt(Breakpoint.Md, 200).WidthAt(Breakpoint.Xl, 400).HideBelow(Breakpoint.Sm).Build();

        Assert.True(panel.HasResponsiveRules);

        panel.IsVisualNode = true;
        panel.ApplyResponsive(1300);
        Assert.Equal(400, panel.Width);
        Assert.True(panel.Visible);
    }
}
