namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Input;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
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

    [Theory]
    [InlineData(false, 32)]
    [InlineData(true, 28)]
    public void CompactHeader_lets_the_strip_follow_TabHeight_below_the_floor(bool compact, int expected)
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral, density: Density.Compact);
        try
        {
            var tc = new TabControl
            {
                Width = 400,
                Height = 200,
                TabHeight = ThemeManager.Current.Cell,
                CompactHeader = compact,
            };
            tc.IsVisualNode = true;
            tc.AddTab(new TabItem("Alpha", new ArrangeRecorder()));

            tc.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));

            Assert.Equal(expected, tc.GetStripHeightForTests());
        }
        finally
        {
            ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        }
    }

    [Fact]
    public void CompactHeader_still_keeps_the_label_whole()
    {
        var tc = new TabControl
        {
            Width = 400,
            Height = 200,
            TabHeight = 8,
            CompactHeader = true,
        };
        tc.IsVisualNode = true;
        tc.AddTab(new TabItem("Alpha", new ArrangeRecorder()));

        tc.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));

        // RecordingDrawingContext measures a line as tall as its font size; the compact floor adds 2 px each side.
        Assert.Equal((int)MathF.Ceiling(ThemeManager.Current.FontSizeMd) + 4, tc.GetStripHeightForTests());
    }

    private static TabStripLayoutResult Fill(
        int count,
        TabOverflowMode overflow,
        int activeIndex = -1,
        bool stopsAtMinimum = true
    ) =>
        TabStripLayout.ComputeBounds(
            Enumerable.Range(0, count).Select(i => new TabItem($"Tab {i}")).ToList(),
            TabSizing.Fill,
            overflow,
            new Rectangle(0, 0, 400, 28),
            scrollOffset: 0,
            TabPosition.Top,
            _ => 100,
            TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null,
            activeIndex: activeIndex,
            fillStopsAtMinimum: stopsAtMinimum
        );

    [Fact]
    public void Fill_with_menu_overflow_keeps_shrinking_without_the_minimum_opt_in()
    {
        var layout = Fill(10, TabOverflowMode.Menu, stopsAtMinimum: false);

        Assert.All(layout.TabBounds, bounds => Assert.Equal(40, bounds.Width));
        Assert.Equal(0, layout.OverflowAmount);
        Assert.False(new TabControl().FillStopsAtMinimum);
    }

    [Fact]
    public void Fill_with_menu_overflow_stops_at_the_minimum_width_and_overflows()
    {
        var layout = Fill(10, TabOverflowMode.Menu);

        // The menu chevron paints over the strip's last 24 px: four tabs share the 376 px left of it, the
        // other six start past the strip at the minimum width.
        Assert.Equal([0, 94, 188, 282], layout.TabBounds.Take(4).Select(bounds => bounds.X));
        Assert.All(layout.TabBounds.Take(4), bounds => Assert.Equal(94, bounds.Width));
        Assert.Equal(400 - TabOverflowController.ChevronSize, layout.TabBounds[3].X + layout.TabBounds[3].Width);
        Assert.Equal([400, 480, 560, 640, 720, 800], layout.TabBounds.Skip(4).Select(bounds => bounds.X));
        Assert.All(layout.TabBounds.Skip(4), bounds => Assert.Equal(80, bounds.Width));
        Assert.Equal([4, 5, 6, 7, 8, 9], TabOverflowController.GetHiddenTabIndices(layout.TabBounds, 0, 400));
        Assert.Equal(6 * 80, layout.OverflowAmount);
    }

    [Theory]
    [InlineData(TabVariant.Flat)]
    [InlineData(TabVariant.Underline)]
    [InlineData(TabVariant.Elevated)]
    public void A_strip_whose_active_tab_overflowed_still_paints(TabVariant variant)
    {
        var tc = new TabControl
        {
            Width = 400,
            Height = 200,
            Variant = variant,
            Sizing = TabSizing.Fill,
            OverflowMode = TabOverflowMode.Menu,
            FillStopsAtMinimum = true,
            MinTabWidth = 80,
        };
        tc.IsVisualNode = true;
        for (var i = 0; i < 10; i++)
            tc.AddTab(new TabItem($"Tab {i}", new ArrangeRecorder()));
        tc.ActiveTabIndex = 7;
        var ctx = new RecordingDrawingContext();

        tc.PaintContentForTest(ctx, new Rectangle(0, 0, 400, 200));

        Assert.Contains(ctx.Texts, text => text.Text == "Tab 7");
    }

    [Fact]
    public void Fill_with_menu_overflow_shows_an_overflowed_active_tab_in_the_last_slot()
    {
        var layout = Fill(10, TabOverflowMode.Menu, activeIndex: 7);

        // Tabs 0-2 keep their slots, the active tab takes the fourth, and tab 3 joins the overflow.
        Assert.Equal([0, 94, 188], layout.TabBounds.Take(3).Select(bounds => bounds.X));
        Assert.Equal(282, layout.TabBounds[7].X);
        Assert.Equal(94, layout.TabBounds[7].Width);
        Assert.Equal([3, 4, 5, 6, 8, 9], TabOverflowController.GetHiddenTabIndices(layout.TabBounds, 0, 400));
        Assert.Equal(Fill(10, TabOverflowMode.Menu).TabBounds, Fill(10, TabOverflowMode.Menu, activeIndex: 2).TabBounds);
    }

    [Theory]
    [InlineData(4, TabOverflowMode.Menu, 100)]
    [InlineData(10, TabOverflowMode.Scroll, 40)]
    public void Fill_shares_the_row_above_the_minimum_and_keeps_shrinking_under_scroll(
        int count,
        TabOverflowMode overflow,
        int width
    )
    {
        var layout = Fill(count, overflow);

        Assert.All(layout.TabBounds, bounds => Assert.Equal(width, bounds.Width));
        Assert.Equal(0, layout.OverflowAmount);
    }

    [Fact]
    public void Fill_with_menu_overflow_shows_no_tab_narrower_than_the_minimum()
    {
        var tc = new TabControl
        {
            Width = 400,
            Height = 200,
            Sizing = TabSizing.Fill,
            OverflowMode = TabOverflowMode.Menu,
            FillStopsAtMinimum = true,
            MinTabWidth = 80,
        };
        tc.IsVisualNode = true;
        for (var i = 0; i < 10; i++)
            tc.AddTab(new TabItem($"Tab {i}", new ArrangeRecorder()));

        tc.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));

        Assert.All(tc.TabBoundsForTest.Where(b => b.Width > 0), b => Assert.True(b.Width >= 80, $"{b.Width} px"));
    }
}
