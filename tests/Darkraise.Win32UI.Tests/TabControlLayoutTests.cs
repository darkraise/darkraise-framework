namespace Darkraise.Win32UI.Tests;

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

    [Fact]
    public void Measure_TopStrip_AddsStripHeightAndContentPadding()
    {
        var tc = new TabControl { ContentPadding = new Padding(3, 5, 7, 11) };
        tc.AddTab(new TabItem("A", new ArrangeRecorder { Width = 200, Height = 100 }));

        var size = tc.Measure(new Size(1000, 1000));

        Assert.Equal(200 + 3 + 7, size.Width);
        Assert.Equal(100 + ThemeManager.Current.Cell + 5 + 11, size.Height);
    }

    [Fact]
    public void Measure_LeftStrip_AddsStripWidthAndContentPadding()
    {
        var tc = new TabControl { Position = TabPosition.Left, ContentPadding = new Padding(3, 5, 7, 11) };
        tc.AddTab(new TabItem("A", new ArrangeRecorder { Width = 200, Height = 100 }));

        var size = tc.Measure(new Size(1000, 1000));

        Assert.Equal(200 + 160 + 3 + 7, size.Width);
        Assert.Equal(100 + 5 + 11, size.Height);
    }

    [Fact]
    public void Measure_ExplicitHeight_IsKept()
    {
        var tc = new TabControl { Height = 80 };
        tc.AddTab(new TabItem("A", new ArrangeRecorder { Width = 200, Height = 100 }));

        Assert.Equal(80, tc.Measure(new Size(1000, 1000)).Height);
    }

    private static readonly Rectangle ThreeTabArea = new(0, 0, 600, 300);

    private static TabControl ThreeFixedTabs()
    {
        var tc = new TabControl
        {
            Width = 600,
            Height = 300,
            Sizing = TabSizing.Fixed,
            FixedTabWidth = 120,
        };
        tc.IsVisualNode = true;
        foreach (var header in new[] { "Alpha", "Beta", "Gamma" })
            tc.AddTab(new TabItem(header));
        return tc;
    }

    private static RecordingDrawingContext.RecordedText PaintedHeader(TabControl tc, string header)
    {
        var ctx = new RecordingDrawingContext();
        tc.OnPaintContent(ctx, ThreeTabArea);
        return ctx.Texts.Single(t => t.Text == header);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReorderDrag_EndedInItsOwnSlot_SnapsTheTabBack(bool cancelWithEscape)
    {
        var tc = ThreeFixedTabs();
        var before = PaintedHeader(tc, "Alpha");

        tc.OnMouseDown(MouseButton.Left, 60, 10);
        tc.OnMouseMove(100, 10); // past the drag threshold, still short of Beta's centre
        PaintedHeader(tc, "Alpha"); // the drag frame the user sees before releasing
        if (cancelWithEscape)
            tc.OnKeyDown(0x1B);
        else
            tc.OnMouseUp(MouseButton.Left, 100, 10);

        Assert.Equal(["Alpha", "Beta", "Gamma"], tc.Tabs.Select(t => t.Header));
        Assert.Equal(before, PaintedHeader(tc, "Alpha"));
    }

    [Fact]
    public void ReorderDrag_BelowAndPastTheStrip_KeepsTheTabInTheStripAndLandsItLast()
    {
        var tc = ThreeFixedTabs();
        var contentArea = ThreeTabArea;

        var atRest = new RecordingDrawingContext();
        tc.OnPaintContent(atRest, contentArea);
        var before = atRest.Texts.Single(t => t.Text == "Alpha");

        tc.OnMouseDown(MouseButton.Left, 60, 10);
        tc.OnMouseMove(900, 250);
        var dragging = new RecordingDrawingContext();
        tc.OnPaintContent(dragging, contentArea);
        var during = dragging.Texts.Single(t => t.Text == "Alpha");

        Assert.Equal(before.Y, during.Y);
        Assert.Equal(before.X + 480, during.X); // pinned to the strip's right end: 600 - 120

        tc.OnMouseUp(MouseButton.Left, 900, 250);
        Assert.Equal(["Beta", "Gamma", "Alpha"], tc.Tabs.Select(t => t.Header));
    }
}
