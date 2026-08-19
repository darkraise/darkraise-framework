namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabControlLayoutTests
{
    public TabControlLayoutTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    private sealed class ArrangeRecorder : Control
    {
        public readonly List<Rectangle> Arranges = [];

        public override void ArrangeOverride(Rectangle bounds)
        {
            Arranges.Add(bounds);
            base.ArrangeOverride(bounds);
        }
    }

    // PerformLayout used to run ContainerControl's no-layout fallback first, which fill-arranged
    // every child — the active content included — to the FULL control bounds, before
    // LayoutActiveContent re-arranged it at the real content rect. Two arranges per pass at two
    // different sizes: content whose subtree cost depends on its arranged width (a virtualized
    // gallery grid rebuilds all materialized tiles on any width change) paid a full rebuild TWICE
    // per window layout, which measured as the amplifier behind multi-second room-switch stalls.
    // The contract: one layout pass arranges the active content exactly once, below the tab strip,
    // never at the full control bounds.
    [Fact]
    public void PerformLayout_ArrangesActiveContentOnceAtContentBounds()
    {
        var tc = new TabControl { Width = 400, Height = 300 };
        tc.IsVisualNode = true; // so ComputeContentBounds uses Width/Height (no HWND in tests)
        var content = new ArrangeRecorder();
        tc.AddTab(new TabItem("A", content));
        content.Arranges.Clear(); // activation arranges once; this test is about PerformLayout itself

        tc.PerformLayout();

        var arrange = Assert.Single(content.Arranges);
        Assert.True(arrange.Height < 300, $"content must sit below the tab strip, got height {arrange.Height}");
    }
}
