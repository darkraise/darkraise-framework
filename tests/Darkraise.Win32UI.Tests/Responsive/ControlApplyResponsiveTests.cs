namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ControlApplyResponsiveTests
{
    public ControlApplyResponsiveTests() => ThemeManager.Initialize();

    [Fact]
    public void ControlWithoutRulesReportsNone() => Assert.False(new Panel().HasResponsiveRules);

    [Fact]
    public void VisibleResolvesAndReverts()
    {
        var p = new Panel { IsVisualNode = true, Visible = false };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 768, true);

        p.ApplyResponsive(500);
        Assert.False(p.Visible);

        p.ApplyResponsive(900);
        Assert.True(p.Visible);

        p.ApplyResponsive(500);
        Assert.False(p.Visible);
    }

    [Fact]
    public void WidthRevertsToAutoWhenBaselineWasAuto()
    {
        var p = new Panel { IsVisualNode = true };
        Assert.False(p.HasExplicitWidth);

        p.AddResponsiveRule(ResponsiveProperty.Width, 768, 320);

        p.ApplyResponsive(900);
        Assert.True(p.HasExplicitWidth);
        Assert.Equal(320, p.Width);

        p.ApplyResponsive(400);
        Assert.False(p.HasExplicitWidth);
    }

    [Fact]
    public void WidthRevertsToAuthoredValue()
    {
        var p = new Panel { IsVisualNode = true, Width = 100 };
        p.AddResponsiveRule(ResponsiveProperty.Width, 768, 320);

        p.ApplyResponsive(900);
        Assert.Equal(320, p.Width);

        p.ApplyResponsive(400);
        Assert.Equal(100, p.Width);
        Assert.True(p.HasExplicitWidth);
    }

    [Fact]
    public void PaddingResolves()
    {
        var p = new Panel { IsVisualNode = true, Padding = new Padding(4) };
        p.AddResponsiveRule(ResponsiveProperty.Padding, 768, new Padding(16));

        p.ApplyResponsive(900);
        Assert.Equal(16, p.Padding.Left);

        p.ApplyResponsive(400);
        Assert.Equal(4, p.Padding.Left);
    }

    [Fact]
    public void MarginResolves()
    {
        var p = new Panel { IsVisualNode = true, Margin = new Margin(2) };
        p.AddResponsiveRule(ResponsiveProperty.Margin, 640, new Margin(12));

        p.ApplyResponsive(700);
        Assert.Equal(12, p.Margin.Left);

        p.ApplyResponsive(500);
        Assert.Equal(2, p.Margin.Left);
    }

    [Fact]
    public void SameBucketShortCircuits()
    {
        var p = new Panel { IsVisualNode = true };
        p.AddResponsiveRule(ResponsiveProperty.Width, 768, 320);

        p.ApplyResponsive(900);
        p.Width = 999; // an external write inside the same bucket
        p.ApplyResponsive(950); // same bucket (768) -> must not re-assert 320

        Assert.Equal(999, p.Width);
    }

    [Fact]
    public void MultipleRulesOnOneControlAllResolve()
    {
        var p = new Panel
        {
            IsVisualNode = true,
            Visible = false,
            Padding = new Padding(2),
        };
        p.AddResponsiveRule(ResponsiveProperty.Visible, 640, true);
        p.AddResponsiveRule(ResponsiveProperty.Padding, 1024, new Padding(24));

        p.ApplyResponsive(700);
        Assert.True(p.Visible);
        Assert.Equal(2, p.Padding.Left);

        p.ApplyResponsive(1100);
        Assert.True(p.Visible);
        Assert.Equal(24, p.Padding.Left);
    }

    [Fact]
    public void ApplyIsANoOpWithoutRules()
    {
        var p = new Panel { IsVisualNode = true, Width = 50 };

        p.ApplyResponsive(900);

        Assert.Equal(50, p.Width);
    }
}
