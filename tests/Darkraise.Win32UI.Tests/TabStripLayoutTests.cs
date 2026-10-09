namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Layout;

public class TabStripLayoutTests
{
    private static Func<TabItem, int> IntrinsicWidth(int width) => _ => width;

    [Fact]
    public void Auto_ThreeTabs_UsesIntrinsicWidths()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };
        var widths = new[] { 60, 80, 100 };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Auto,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 400, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: i => widths[i],
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.Equal(3, result.TabBounds.Count);
        Assert.Equal(60, result.TabBounds[0].Width);
        Assert.Equal(80, result.TabBounds[1].Width);
        Assert.Equal(100, result.TabBounds[2].Width);
        Assert.Equal(0, result.TabBounds[0].X);
        Assert.Equal(60, result.TabBounds[1].X);
        Assert.Equal(140, result.TabBounds[2].X);
    }

    [Fact]
    public void Fixed_AllTabsSameWidth()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fixed,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 600, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 999,
            variant: TabVariant.Elevated,
            fixedWidth: 150,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.Equal(150, result.TabBounds[0].Width);
        Assert.Equal(150, result.TabBounds[1].Width);
        Assert.Equal(150, result.TabBounds[2].Width);
        Assert.Equal(0, result.TabBounds[0].X);
        Assert.Equal(150, result.TabBounds[1].X);
        Assert.Equal(300, result.TabBounds[2].X);
    }

    [Fact]
    public void Fill_EvenDivision_AllTabsSameWidth()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C"), new TabItem("D") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fill,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 400, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 80,
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.All(result.TabBounds, r => Assert.Equal(100, r.Width));
    }

    [Fact]
    public void Fill_UnevenDivision_RemainderDistributedLeftToRight()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fill,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 101, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 80,
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.Equal(34, result.TabBounds[0].Width);
        Assert.Equal(34, result.TabBounds[1].Width);
        Assert.Equal(33, result.TabBounds[2].Width);
        Assert.Equal(0, result.TabBounds[0].X);
        Assert.Equal(34, result.TabBounds[1].X);
        Assert.Equal(68, result.TabBounds[2].X);
    }

    [Fact]
    public void AutoWithMinMax_FitsWithinBounds_UsesIntrinsic()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };
        var widths = new[] { 100, 120, 90 };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.AutoWithMinMax,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 500, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: i => widths[i],
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.Equal(100, result.TabBounds[0].Width);
        Assert.Equal(120, result.TabBounds[1].Width);
        Assert.Equal(90, result.TabBounds[2].Width);
        Assert.Equal(0, result.OverflowAmount);
    }

    [Fact]
    public void AutoWithMinMax_OverflowShrinksProportionally()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };
        var widths = new[] { 200, 200, 200 };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.AutoWithMinMax,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 450, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: i => widths[i],
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.Equal(150, result.TabBounds[0].Width);
        Assert.Equal(150, result.TabBounds[1].Width);
        Assert.Equal(150, result.TabBounds[2].Width);
        Assert.Equal(0, result.OverflowAmount);
    }

    [Fact]
    public void AutoWithMinMax_HitsMinimum_ReportsOverflow()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C"), new TabItem("D") };
        var widths = new[] { 200, 200, 200, 200 };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.AutoWithMinMax,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 240, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: i => widths[i],
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.All(result.TabBounds, r => Assert.Equal(80, r.Width));
        Assert.Equal(80, result.OverflowAmount);
    }

    [Fact]
    public void AutoWithMinMax_ClampsToMax()
    {
        var tabs = new[] { new TabItem("A") };
        var widths = new[] { 500 };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.AutoWithMinMax,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 600, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: i => widths[i],
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.Equal(240, result.TabBounds[0].Width);
    }

    [Fact]
    public void Segmented_WrapsToTwoRows_WhenTabsDoNotFit()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C"), new TabItem("D"), new TabItem("E") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fill,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 300, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 100,
            variant: TabVariant.Segmented,
            fixedWidth: 160,
            minTabWidth: 100,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.Equal(2, result.RowCount);
        Assert.Equal(0, result.TabBounds[0].Y);
        Assert.Equal(0, result.TabBounds[1].Y);
        Assert.Equal(0, result.TabBounds[2].Y);
        Assert.Equal(100, result.TabBounds[0].Width);
        Assert.Equal(40, result.TabBounds[3].Y);
        Assert.Equal(40, result.TabBounds[4].Y);
        Assert.Equal(150, result.TabBounds[3].Width);
        Assert.Equal(150, result.TabBounds[4].Width);
    }

    [Fact]
    public void Segmented_ForcesFill_WhenSizingIsAutoWithMinMax()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.AutoWithMinMax,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 300, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 80,
            variant: TabVariant.Segmented,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.All(result.TabBounds, r => Assert.Equal(100, r.Width));
    }

    [Fact]
    public void Segmented_MultiRow_ReportsGrownStripHeight()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C"), new TabItem("D"), new TabItem("E") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fill,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 300, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 100,
            variant: TabVariant.Segmented,
            fixedWidth: 160,
            minTabWidth: 100,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.Equal(2, result.RowCount);
        Assert.Equal(80, result.StripHeight);
    }

    [Fact]
    public void Segmented_SingleRow_WhenAllFit()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fill,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 400, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 100,
            variant: TabVariant.Segmented,
            fixedWidth: 160,
            minTabWidth: 100,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.Equal(1, result.RowCount);
        Assert.Equal(200, result.TabBounds[0].Width);
        Assert.Equal(200, result.TabBounds[1].Width);
    }

    [Fact]
    public void Auto_Left_StacksTabsVertically()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };
        var heights = new[] { 30, 40, 50 };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Auto,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 160, 400),
            scrollOffset: 0,
            position: TabPosition.Left,
            measureWidth: i => heights[i],
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 30,
            maxTabWidth: 80,
            dragState: null
        );

        Assert.All(result.TabBounds, r => Assert.Equal(160, r.Width));
        Assert.Equal(0, result.TabBounds[0].X);
        Assert.Equal(0, result.TabBounds[0].Y);
        Assert.Equal(30, result.TabBounds[1].Y);
        Assert.Equal(70, result.TabBounds[2].Y);
        Assert.Equal(30, result.TabBounds[0].Height);
        Assert.Equal(40, result.TabBounds[1].Height);
        Assert.Equal(50, result.TabBounds[2].Height);
    }

    [Fact]
    public void Fixed_Left_AllTabsSameHeight()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fixed,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 160, 600),
            scrollOffset: 0,
            position: TabPosition.Left,
            measureWidth: _ => 999,
            variant: TabVariant.Elevated,
            fixedWidth: 40,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.All(result.TabBounds, r => Assert.Equal(40, r.Height));
        Assert.All(result.TabBounds, r => Assert.Equal(160, r.Width));
        Assert.Equal(0, result.TabBounds[0].Y);
        Assert.Equal(40, result.TabBounds[1].Y);
        Assert.Equal(80, result.TabBounds[2].Y);
    }

    [Fact]
    public void Fill_Left_SplitsStripHeightEvenly()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C"), new TabItem("D") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fill,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 160, 400),
            scrollOffset: 0,
            position: TabPosition.Left,
            measureWidth: _ => 40,
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 40,
            maxTabWidth: 200,
            dragState: null
        );

        Assert.All(result.TabBounds, r => Assert.Equal(100, r.Height));
        Assert.All(result.TabBounds, r => Assert.Equal(160, r.Width));
    }

    [Fact]
    public void AutoWithMinMax_Left_UsesNaturalHeight_NotTheWidthRange()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };
        var heights = new[] { 36, 36, 36 };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.AutoWithMinMax,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 160, 300),
            scrollOffset: 0,
            position: TabPosition.Left,
            measureWidth: i => heights[i],
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80, // a WIDTH constraint — it must NOT inflate the vertical tab height to 80
            maxTabWidth: 240,
            dragState: null
        );

        // Each tab keeps its natural measured height; the min/max width range is ignored for a vertical strip.
        Assert.Equal(36, result.TabBounds[0].Height);
        Assert.Equal(36, result.TabBounds[1].Height);
        Assert.Equal(36, result.TabBounds[2].Height);
    }

    private static TabStripLayoutResult ThreeTabsDragged(
        int from,
        int to,
        int dx,
        int dy,
        TabPosition position = TabPosition.Top
    ) =>
        TabStripLayout.ComputeBounds(
            tabs: new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") },
            sizing: TabSizing.Auto,
            overflow: TabOverflowMode.Scroll,
            stripBounds: position == TabPosition.Left ? new Rectangle(0, 0, 40, 400) : new Rectangle(0, 0, 400, 40),
            scrollOffset: 0,
            position: position,
            measureWidth: _ => 100,
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: new TabDragState
            {
                DraggedIndex = from,
                DropTargetIndex = to,
                DragGhostOffsetX = dx,
                DragGhostOffsetY = dy,
            }
        );

    [Fact]
    public void DragState_OneSlotRight_ShiftsOnlyTheTabItPasses()
    {
        // A dragged 150px lands in slot 1 -> [B, A, C]: B slides into A's old place, C stays put.
        var result = ThreeTabsDragged(from: 0, to: 1, dx: 150, dy: 0);

        Assert.Equal(0, result.TabBounds[1].X);
        Assert.Equal(200, result.TabBounds[2].X);
        Assert.Equal(150, result.TabBounds[0].X); // the ghost sits under the pointer, not a slot ahead of it
    }

    [Fact]
    public void DragState_OneSlotLeft_ShiftsOnlyTheTabItPasses()
    {
        var result = ThreeTabsDragged(from: 2, to: 1, dx: -80, dy: 0);

        Assert.Equal(0, result.TabBounds[0].X);
        Assert.Equal(200, result.TabBounds[1].X);
        Assert.Equal(120, result.TabBounds[2].X);
    }

    [Fact]
    public void DragState_IntoLastSlot_DoesNotThrow()
    {
        var result = ThreeTabsDragged(from: 0, to: 2, dx: 250, dy: 0);

        Assert.Equal(0, result.TabBounds[1].X);
        Assert.Equal(100, result.TabBounds[2].X);
        Assert.Equal(250, result.TabBounds[0].X);
    }

    [Fact]
    public void DragState_GhostStaysInsideTheStrip()
    {
        var pastEnd = ThreeTabsDragged(from: 0, to: 2, dx: 1000, dy: 300);
        Assert.Equal(new Rectangle(300, 0, 100, 40), pastEnd.TabBounds[0]);

        var pastStart = ThreeTabsDragged(from: 2, to: 0, dx: -900, dy: -300);
        Assert.Equal(new Rectangle(0, 0, 100, 40), pastStart.TabBounds[2]);
    }

    [Fact]
    public void DragState_LeftStrip_ShiftsAlongTheVerticalAxis()
    {
        var result = ThreeTabsDragged(from: 2, to: 0, dx: 50, dy: -180, TabPosition.Left);

        Assert.Equal(new Rectangle(0, 100, 40, 100), result.TabBounds[0]);
        Assert.Equal(new Rectangle(0, 200, 40, 100), result.TabBounds[1]);
        Assert.Equal(new Rectangle(0, 20, 40, 100), result.TabBounds[2]);
    }

    [Fact]
    public void AutoWithMinMax_MaxBelowMin_DoesNotThrow()
    {
        // MaxTabWidth < MinTabWidth would make Math.Clamp throw from the paint path (no try/catch).
        var tabs = new[] { new TabItem("A"), new TabItem("B") };
        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.AutoWithMinMax,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 400, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 100,
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 0,
            dragState: null
        );

        Assert.Equal(2, result.TabBounds.Count);
        Assert.All(result.TabBounds, b => Assert.True(b.Width >= 0));
    }

    [Fact]
    public void SegmentedFill_ZeroMinTabWidth_DoesNotDivideByZero()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };
        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fill,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 300, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 100,
            variant: TabVariant.Segmented,
            fixedWidth: 160,
            minTabWidth: 0,
            maxTabWidth: 240,
            dragState: null
        );

        Assert.Equal(3, result.TabBounds.Count);
    }
}
