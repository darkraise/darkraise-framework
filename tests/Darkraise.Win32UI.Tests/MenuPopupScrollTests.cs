namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// XP-151: a MenuPopup taller than the work area caps at it and scrolls. HWND-free: each popup is sized through
/// <c>LayOutForTest</c>, the same step <c>Show</c> runs with the monitor's work-area height, and is driven through its
/// seams; none is ever shown.
/// </summary>
[Collection("ThemeManager")]
public class MenuPopupScrollTests
{
    public MenuPopupScrollTests() => ThemeManager.Initialize();

    private static int RowH => ThemeManager.Current.ControlHeight;

    private static MenuItem Leaf(string text) => new() { Text = text };

    /// <summary>Leaves named "Item 0", "Item 1", ...</summary>
    private static List<MenuItem> Items(int count) => Enumerable.Range(0, count).Select(i => Leaf($"Item {i}")).ToList();

    /// <summary>A popup over <paramref name="count"/> leaves, laid out for a work area 400 logical pixels tall.</summary>
    private static MenuPopup Tall(int count)
    {
        var popup = new MenuPopup(Items(count), onDismiss: null);
        popup.LayOutForTest(400);
        return popup;
    }

    // ── Height cap and scroll offset ──

    [Fact]
    public void AMenuThatFits_KeepsItsNaturalSize_AndDoesNotScroll()
    {
        var items = Items(5);
        var popup = new MenuPopup(items, onDismiss: null);

        var (width, height) = popup.LayOutForTest(1000);

        Assert.Equal(2 + 5 * RowH, height);
        Assert.Equal(MenuRendering.ContentWidth(items, null), width);
        Assert.Equal(0, popup.MaxScrollForTest);
    }

    [Fact]
    public void AMenuTallerThanTheWorkArea_CapsAtIt_AndWidensByTheScrollbarStrip()
    {
        var items = Items(100);
        var popup = new MenuPopup(items, onDismiss: null);

        var (width, height) = popup.LayOutForTest(400);

        Assert.Equal(400, height);
        Assert.Equal(MenuRendering.ContentWidth(items, null) + ScrollbarPainter.StripWidth, width);
        Assert.Equal(100 * RowH - (400 - 2), popup.MaxScrollForTest);
    }

    [Fact]
    public void TheScrollOffsetClampsToTheRows()
    {
        var popup = Tall(100);

        popup.ScrollToForTest(-50);
        Assert.Equal(0, popup.ScrollOffsetForTest);

        popup.ScrollToForTest(int.MaxValue);
        Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void HitTestingReadsThroughTheScrollOffset()
    {
        var popup = Tall(100);
        popup.ScrollToForTest(10 * RowH + 5);

        // Local y 1 is the first pixel inside the top border: the viewport's top edge, 5 px into row 10.
        Assert.Equal(10, popup.IndexFromYForTest(1));
        Assert.Equal(11, popup.IndexFromYForTest(1 + RowH - 5));
        Assert.Equal(-1, popup.IndexFromYForTest(0)); // the top border
        Assert.Equal(-1, popup.IndexFromYForTest(399)); // the bottom border
    }

    [Fact]
    public void ARowsTopAndTheSubmenuAnchor_FollowTheScrollOffset()
    {
        var popup = Tall(100);
        popup.ScrollToForTest(10 * RowH);

        Assert.Equal(1 + 2 * RowH, popup.ItemYFromIndexForTest(12));

        // Never shown, so the scale is 1 and local pixels are physical ones.
        var anchor = popup.SubmenuAnchorForTest(
            new RECT
            {
                Left = 100,
                Top = 50,
                Right = 300,
                Bottom = 450,
            },
            12
        );
        Assert.Equal(50 + 1 + 2 * RowH, anchor.Top);
        Assert.Equal(anchor.Top, anchor.Bottom);
        Assert.Equal((100, 300), (anchor.Left, anchor.Right));
    }

    [Fact]
    public void PaintDrawsOnlyTheRowsTheViewportShows_AndTheScrollbarThumb()
    {
        var popup = new MenuPopup(Items(2000), onDismiss: null);
        var (width, height) = popup.LayOutForTest(400);
        popup.ScrollToForTest(1000 * RowH);
        var ctx = new RecordingDrawingContext();

        popup.OnPaintContent(ctx, new Darkraise.Win32UI.Layout.Rectangle(0, 0, width, height));

        var painted = ctx.Texts.Select(t => t.Text).ToList();
        Assert.Equal("Item 1000", painted[0]);
        Assert.True(painted.Count <= (height - 2) / RowH + 2, $"painted {painted.Count} rows");
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.X >= width - 1 - ScrollbarPainter.StripWidth);
    }

    [Fact]
    public void AMenuThatFits_PaintsNoScrollbar()
    {
        var popup = new MenuPopup(Items(5), onDismiss: null);
        var (width, height) = popup.LayOutForTest(1000);
        var ctx = new RecordingDrawingContext();

        popup.OnPaintContent(ctx, new Darkraise.Win32UI.Layout.Rectangle(0, 0, width, height));

        Assert.Equal(5, ctx.Texts.Count);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect");
    }

    [Fact]
    public void AnOffscreenRenderOfATallMenu_StopsAtThePrimaryWorkArea()
    {
        var menu = new ContextMenu();
        menu.Items.AddRange(Items(2000));

        // Null only on a host without Direct2D, which is the documented contract.
        if (menu.RenderToBitmap(out _, out int height) is null)
            return;

        var monitor = NativeMethods.MonitorFromPoint(new POINT { X = 0, Y = 0 }, NativeConstants.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        NativeMethods.GetMonitorInfo(monitor, ref info);
        Assert.True(height <= info.rcWork.Height, $"rendered {height} px tall, work area {info.rcWork.Height}");
    }

    // ── Keys and type-ahead scroll the highlight into view ──

    private static void AssertRowShows(MenuPopup popup, int index, int height = 400)
    {
        int top = popup.ItemYFromIndexForTest(index);
        Assert.True(top >= 1 && top + RowH <= height - 1, $"row {index} is at local y {top}");
    }

    [Fact]
    public void DownPastTheBottomEdge_ScrollsTheNewRowFlushWithIt()
    {
        var popup = Tall(100);
        int whole = (400 - 2) / RowH; // rows the viewport shows whole
        popup.SetHighlightForTest(whole - 1);

        popup.HandleNavigationKeyForTest(VirtualKeys.Down);

        Assert.Equal(whole, popup.HighlightedIndexForTest);
        Assert.Equal((whole + 1) * RowH - (400 - 2), popup.ScrollOffsetForTest);
    }

    [Fact]
    public void UpAboveTheTopEdge_ScrollsTheNewRowFlushWithIt()
    {
        var popup = Tall(100);
        popup.ScrollToForTest(50 * RowH);
        popup.SetHighlightForTest(50);

        popup.HandleNavigationKeyForTest(VirtualKeys.Up);

        Assert.Equal(49 * RowH, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void EndScrollsToTheLastRow_AndHomeBackToTheFirst()
    {
        var popup = Tall(100);

        popup.HandleNavigationKeyForTest(VirtualKeys.End);
        Assert.Equal(99, popup.HighlightedIndexForTest);
        Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);

        popup.HandleNavigationKeyForTest(VirtualKeys.Home);
        Assert.Equal(0, popup.HighlightedIndexForTest);
        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void UpFromNothing_LandsOnTheLastRow_AndShowsIt()
    {
        var popup = Tall(100);

        popup.HandleNavigationKeyForTest(VirtualKeys.Up);

        Assert.Equal(99, popup.HighlightedIndexForTest);
        AssertRowShows(popup, 99);
    }

    [Fact]
    public void HomeOnTheHighlightedFirstRow_StillBringsItBack()
    {
        var popup = Tall(100);
        popup.HandleNavigationKeyForTest(VirtualKeys.Home);
        popup.ScrollToForTest(30 * RowH); // the wheel moved the rows away

        popup.HandleNavigationKeyForTest(VirtualKeys.Home);

        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void TypeAheadScrollsTheMatchIntoView()
    {
        var items = Items(100);
        items[70] = Leaf("Zebra");
        var popup = new MenuPopup(items, onDismiss: null);
        popup.LayOutForTest(400);

        popup.HandleNavigationCharForTest('z');

        Assert.Equal(70, popup.HighlightedIndexForTest);
        AssertRowShows(popup, 70);
    }

    [Fact]
    public void AMouseSetHighlightNeverScrolls()
    {
        var popup = Tall(100);

        popup.SetMouseHighlightForTest(60);

        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    // ── Wheel ──

    /// <summary>A WM_MOUSEWHEEL wParam: the delta in the high word, the key state in the low word.</summary>
    private static nint WheelParam(int delta, int keys = 0) => unchecked((nint)((delta << 16) | (keys & 0xFFFF)));

    [Fact]
    public void TheWheelScrollsThreeRowsADetent_AndStopsAtTheEnds()
    {
        var popup = Tall(100);

        popup.RouteWheel(-120, horizontal: false, 0, 0);
        Assert.Equal(3 * RowH, popup.ScrollOffsetForTest);

        popup.RouteWheel(240, horizontal: false, 0, 0);
        Assert.Equal(0, popup.ScrollOffsetForTest);

        for (int i = 0; i < 100; i++)
            popup.RouteWheel(-120, horizontal: false, 0, 0);
        Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void ASubDetentWheelStillScrolls()
    {
        var popup = Tall(100);

        popup.RouteWheel(-30, horizontal: false, 0, 0);

        Assert.Equal((int)(30 / 120.0 * RowH * 3), popup.ScrollOffsetForTest);
    }

    [Fact]
    public void AHorizontalWheelIsIgnored()
    {
        var popup = Tall(100);

        popup.RouteWheel(-120, horizontal: true, 0, 0);

        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void TheWheelBesideTheChain_ScrollsTheDeepestOpenPopup()
    {
        var root = Tall(100);
        var sub = Tall(100);
        root.AttachSubmenuForTest(sub);

        root.RouteWheel(-120, horizontal: false, 0, 0);

        Assert.Equal(0, root.ScrollOffsetForTest);
        Assert.Equal(3 * RowH, sub.ScrollOffsetForTest);
    }

    [Fact]
    public void TheMenusOwnWheelMessage_ScrollsIt_AndASubmenusGoesThroughTheRoot()
    {
        var root = Tall(100);
        root.HandleMessage(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120), IntPtr.Zero);
        Assert.Equal(3 * RowH, root.ScrollOffsetForTest);

        var sub = Tall(100);
        root.AttachSubmenuForTest(sub);
        sub.HandleMessage(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120), IntPtr.Zero);
        Assert.Equal(3 * RowH, sub.ScrollOffsetForTest);
        Assert.Equal(3 * RowH, root.ScrollOffsetForTest); // unchanged: the deepest popup took it
    }

    [Fact]
    public void ShiftWheelOnTheMenu_IsHorizontal_AndIgnored()
    {
        var popup = Tall(100);

        popup.HandleMessage(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120, NativeConstants.MK_SHIFT), IntPtr.Zero);

        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void TheOwnerWindowHandsTheWheelToAnOpenMenu_AndRoutesNothingItself()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        int routed = 0;
        window.WheelRouted += (_, _, _) => routed++;
        var popup = new MenuPopup(Items(100), onDismiss: null) { OwnerWindow = window };
        popup.LayOutForTest(400);
        popup.RunShowSequenceForTest(); // registers the chain on the window's overlay stack
        Assert.True(router.TopmostOverlayIsMenu); // precondition

        window.HandleMessage(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120), IntPtr.Zero);

        Assert.Equal(3 * RowH, popup.ScrollOffsetForTest);
        Assert.Equal(0, routed);
        popup.CloseAll();
    }

    [Fact]
    public void APopoverHandsTheWheelToAMenuOpenedOverIt()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        var popover = new Popover { Target = trigger };
        popover.MarkOpenForTest(); // the popover is on the window's overlay stack
        var menu = new MenuPopup(Items(100), onDismiss: null) { OwnerWindow = window };
        menu.LayOutForTest(400);
        menu.RunShowSequenceForTest(); // the menu opened over it is now the topmost overlay
        Assert.True(router.TopmostOverlayIsMenu); // precondition

        popover.RouteMouseWheelForTest(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120), IntPtr.Zero);

        Assert.Equal(3 * RowH, menu.ScrollOffsetForTest);
        menu.CloseAll();
    }

    [Fact]
    public void WithNoMenuOpen_TheOwnerWindowRoutesTheWheelAsBefore()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetInputRouterForTest(new InputRouter(window));
        int routed = 0;
        window.WheelRouted += (_, _, _) => routed++;

        window.HandleMessage(NativeConstants.WM_MOUSEWHEEL, WheelParam(-120), IntPtr.Zero);

        Assert.Equal(1, routed);
    }

    // ── Scrollbar ──

    [Fact]
    public void TheIncrementStepper_ScrollsOneStep_WithoutStartingADrag()
    {
        var popup = Tall(100);
        var track = popup.ScrollbarTrackForTest;

        Assert.True(popup.PressScrollbarForTest(track.X + track.Width / 2, track.Bottom - 2));

        Assert.Equal(48, popup.ScrollOffsetForTest); // ScrollbarPainter's stepper step
        Assert.False(popup.IsScrollbarDraggingForTest);
    }

    [Fact]
    public void DraggingTheThumbPastTheTrackBottom_ScrollsToTheLastRow()
    {
        var popup = Tall(100);
        var track = popup.ScrollbarTrackForTest;
        var thumb = popup.ThumbRectForTest;
        int x = thumb.X + thumb.Width / 2;

        Assert.True(popup.PressScrollbarForTest(x, thumb.Y + thumb.Height / 2));
        Assert.True(popup.IsScrollbarDraggingForTest);
        popup.DragScrollbarForTest(x, track.Bottom + 200);

        Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void APressOnTheRows_IsNoScrollbarPress()
    {
        var popup = Tall(100);

        Assert.False(popup.PressScrollbarForTest(20, 50));
        Assert.Equal(0, popup.ScrollOffsetForTest);
    }

    [Fact]
    public void AMenuThatFits_HasNoScrollbarToPress()
    {
        var popup = new MenuPopup(Items(3), onDismiss: null);
        var (width, _) = popup.LayOutForTest(1000);

        Assert.False(popup.PressScrollbarForTest(width - 5, 10));
    }

    [Fact]
    public void TheReleaseOfAScrollbarPress_EndsTheDrag_AndActivatesNoRow()
    {
        var popup = Tall(100);
        var thumb = popup.ThumbRectForTest;

        popup.RootLeftDownForTest(popup, thumb.X + 1, thumb.Y + 1);
        Assert.True(popup.IsScrollbarDraggingForTest);

        Assert.True(popup.RootLeftUpForTest()); // consumed: RouteClick never runs for it
        Assert.False(popup.IsScrollbarDraggingForTest);
        Assert.False(popup.RootLeftUpForTest()); // the next release is a row click again
    }

    [Fact]
    public void ALeftPressOutsideTheChain_StillDismisses()
    {
        int dismissals = 0;
        var popup = new MenuPopup(Items(100), () => dismissals++);
        popup.LayOutForTest(400);

        popup.RootLeftDownForTest(null, 0, 0);

        Assert.Equal(1, dismissals);
    }

    [Fact]
    public void HoveringTheTrack_LightsTheScrollbar_AndMovingOffItClearsIt()
    {
        var popup = Tall(100);
        var track = popup.ScrollbarTrackForTest;

        popup.HoverScrollbarForTest(track.X + 2, track.Y + 40);
        Assert.True(popup.IsScrollbarHoveredForTest);

        popup.HoverScrollbarForTest(20, 40);
        Assert.False(popup.IsScrollbarHoveredForTest);
    }

    // ── Acceptance: a 2,000-item menu (spec 10.1) ──

    /// <summary>"Item 1" to "Item 2000" with a separator before every fiftieth-plus-one, so the row heights vary.</summary>
    internal static List<MenuItem> TwoThousand()
    {
        var items = new List<MenuItem>();
        for (int i = 1; i <= 2000; i++)
        {
            if (i > 1 && i % 50 == 1)
                items.Add(MenuItem.Separator());
            items.Add(Leaf($"Item {i}"));
        }
        return items;
    }

    [Fact]
    public void EveryRowOfATwoThousandItemMenu_IsReachableByTheKeys()
    {
        var items = TwoThousand();
        var popup = new MenuPopup(items, onDismiss: null);
        var (_, height) = popup.LayOutForTest(800);
        var reached = new HashSet<int>();

        for (int press = 0; press < 2000; press++)
        {
            popup.HandleNavigationKeyForTest(VirtualKeys.Down);
            int row = popup.HighlightedIndexForTest;
            reached.Add(row);
            AssertRowShows(popup, row, height);
        }

        Assert.Equal(items.Count(i => !i.IsSeparator), reached.Count);
    }

    [Fact]
    public void TheWheelReachesTheLastRowOfATwoThousandItemMenu()
    {
        var items = TwoThousand();
        var popup = new MenuPopup(items, onDismiss: null);
        var (_, height) = popup.LayOutForTest(800);

        int previous = -1;
        while (popup.ScrollOffsetForTest != previous)
        {
            previous = popup.ScrollOffsetForTest;
            popup.RouteWheel(-120, horizontal: false, 0, 0);
        }

        Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);
        Assert.Equal(items.Count - 1, popup.IndexFromYForTest(height - 2)); // the last row sits on the bottom border
    }

    [Fact]
    public void ADensityChange_ClampsTheScrollOffsetToTheShorterRows()
    {
        var popup = Tall(100);
        popup.ScrollToForTest(int.MaxValue);
        int before = popup.ScrollOffsetForTest;
        try
        {
            ThemeManager.SetDensity(Density.Compact);

            popup.OnThemeChanged();

            Assert.True(popup.MaxScrollForTest < before, "the shorter rows must shrink the scrollable range");
            Assert.Equal(popup.MaxScrollForTest, popup.ScrollOffsetForTest);
        }
        finally
        {
            ThemeManager.SetDensity(Density.Comfortable);
        }
    }
}
