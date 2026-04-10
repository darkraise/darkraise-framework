namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Theming;

public class TabRendererTests
{
    public TabRendererTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    [Fact]
    public void Elevated_SupportsTopAndLeft()
    {
        var r = new ElevatedTabStripRenderer();
        Assert.True(r.SupportsPosition(TabPosition.Top));
        Assert.True(r.SupportsPosition(TabPosition.Left));
    }

    [Fact]
    public void Elevated_HeaderPadding_IsReasonable()
    {
        var r = new ElevatedTabStripRenderer();
        var pad = r.GetHeaderPadding(TabPosition.Top);
        Assert.True(pad.Horizontal >= 16);
        Assert.True(pad.Vertical >= 4);
    }

    [Fact]
    public void Underline_SupportsTopAndLeft()
    {
        var r = new UnderlineTabStripRenderer();
        Assert.True(r.SupportsPosition(TabPosition.Top));
        Assert.True(r.SupportsPosition(TabPosition.Left));
    }

    [Fact]
    public void Segmented_DoesNotSupportLeft()
    {
        var r = new SegmentedTabStripRenderer();
        Assert.True(r.SupportsPosition(TabPosition.Top));
        Assert.False(r.SupportsPosition(TabPosition.Left));
    }

    [Fact]
    public void Pills_SupportsTopAndLeft()
    {
        var r = new PillsTabStripRenderer();
        Assert.True(r.SupportsPosition(TabPosition.Top));
        Assert.True(r.SupportsPosition(TabPosition.Left));
    }
}
