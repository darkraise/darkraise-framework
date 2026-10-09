namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ResponsiveSuppressionTests
{
    public ResponsiveSuppressionTests() => ThemeManager.Initialize();

    private sealed class CountingPanel : Panel
    {
        public int LayoutCount;

        public override void PerformLayout()
        {
            LayoutCount++;
            base.PerformLayout();
        }
    }

    /// <summary>
    /// The host must NOT be a visual node: <c>RequestHostLayout</c> walks up to the nearest
    /// non-visual-node ancestor, so a visual-node host with no owner window would find no render
    /// host and skip the relayout regardless of suppression — making the assertion vacuous.
    /// </summary>
    private static CountingPanel ArrangedHost(out Panel child)
    {
        var host = new CountingPanel { IsVisualNode = false, Layout = new StackLayout(Orientation.Vertical) };
        child = new Panel { IsVisualNode = true };
        host.Add(child);
        return host;
    }

    [Fact]
    public void SuppressionIsOffByDefault() => Assert.False(Control.IsResolvingResponsive);

    [Fact]
    public void ScopeNestsAndUnwinds()
    {
        Control.BeginResponsiveResolve();
        Assert.True(Control.IsResolvingResponsive);

        Control.BeginResponsiveResolve();
        Control.EndResponsiveResolve();
        Assert.True(Control.IsResolvingResponsive);

        Control.EndResponsiveResolve();
        Assert.False(Control.IsResolvingResponsive);
    }

    [Fact]
    public void VisibilityFlipInsideScopeDoesNotRelayoutHost()
    {
        var host = ArrangedHost(out var child);

        int before = host.LayoutCount;
        Control.BeginResponsiveResolve();
        try
        {
            child.Visible = false;
        }
        finally
        {
            Control.EndResponsiveResolve();
        }

        Assert.Equal(before, host.LayoutCount);
        Assert.False(child.Visible); // the value still lands; only the relayout is suppressed
    }

    [Fact]
    public void VisibilityFlipOutsideScopeStillRelayoutsHost()
    {
        var host = ArrangedHost(out var child);

        int before = host.LayoutCount;
        child.Visible = false;

        Assert.True(host.LayoutCount > before);
    }

    [Fact]
    public void WidthWriteInsideScopeStillLands()
    {
        var host = ArrangedHost(out var child);

        Control.BeginResponsiveResolve();
        try
        {
            child.Width = 123;
        }
        finally
        {
            Control.EndResponsiveResolve();
        }

        Assert.Equal(123, child.Width);
        Assert.True(child.HasExplicitWidth);
    }
}
