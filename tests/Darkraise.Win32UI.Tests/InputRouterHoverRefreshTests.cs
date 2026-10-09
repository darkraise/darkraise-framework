namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 4.6 (§M #7/#29/#39): after a wheel scroll shifts the content under a stationary pointer, the
/// hover must re-evaluate at the cursor instead of staying glued to the row/control the pointer WAS over.
/// The single fix is <see cref="InputRouter.RefreshHoverAtCursor"/>, wired into the retained-mode wheel
/// handler; it delegates to the same core a real WM_MOUSEMOVE runs. These tests drive that core with
/// explicit window coords (the cursor-reading wrapper can't be exercised HWND-free) plus a headless
/// no-op guard for the wrapper itself.
/// </summary>
[Collection("ThemeManager")]
public class InputRouterHoverRefreshTests
{
    public InputRouterHoverRefreshTests() => ThemeManager.Initialize();

    // A scrollable probe whose content offset moves IMMEDIATELY on a scroll (decoupled from the real
    // controls' smooth easing) and whose "hovered row" is recomputed from y + offset on every move —
    // exactly what re-delivering OnMouseMove after a scroll must update.
    private sealed class HoverScrollProbe : Control, IScrollable
    {
        public int Offset;
        public int Enters;
        public int Leaves;
        public int Moves;
        public int HoveredRow = -1;
        public bool Scrolls = true;

        private const int RowHeight = 20;
        private const int DetentPixels = 60;

        bool IScrollable.HandleScroll(int delta, bool horizontal)
        {
            if (horizontal || !Scrolls)
                return false;
            Offset += DetentPixels;
            return true;
        }

        protected internal override void OnMouseEnter()
        {
            base.OnMouseEnter();
            Enters++;
        }

        protected internal override void OnMouseLeave()
        {
            base.OnMouseLeave();
            Leaves++;
        }

        protected internal override void OnMouseMove(int x, int y)
        {
            Moves++;
            HoveredRow = (y + Offset) / RowHeight;
        }
    }

    private static (HoverScrollProbe Probe, InputRouter Router, Window Window) Arrange(bool enabled = true)
    {
        var window = new Window { Width = 400, Height = 400 };
        var probe = new HoverScrollProbe
        {
            Width = 200,
            Height = 200,
            Enabled = enabled,
        };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        return (probe, new InputRouter(window), window);
    }

    [Fact]
    public void RefreshCore_AfterScroll_ReHitTestsRowUnderStationaryCursor()
    {
        var (probe, router, _) = Arrange();

        router.HandleMouseMove(50, 10); // enter; row = (10 + 0)/20 = 0
        Assert.Same(probe, router.HoveredControl);
        Assert.True(probe.IsHovered);
        Assert.Equal(0, probe.HoveredRow);

        Assert.True(((IScrollable)probe).HandleScroll(-NativeConstants.WHEEL_DELTA, false)); // offset -> 60

        // Re-run the hover core at the SAME cursor coords — what RefreshHoverAtCursor does after
        // reading the live cursor. The row under the stationary pointer is now a later one.
        router.HandleMouseMove(50, 10);
        Assert.Equal(3, probe.HoveredRow); // (10 + 60)/20
        Assert.NotEqual(0, probe.HoveredRow);
    }

    [Fact]
    public void RefreshCore_NoScroll_DoesNotChurnHover()
    {
        var (probe, router, _) = Arrange();

        router.HandleMouseMove(50, 10);
        int enters = probe.Enters;
        int row = probe.HoveredRow;

        // A refresh with no content movement is idempotent: same hovered control, no enter/leave churn.
        router.HandleMouseMove(50, 10);
        Assert.Same(probe, router.HoveredControl);
        Assert.Equal(enters, probe.Enters);
        Assert.Equal(0, probe.Leaves);
        Assert.Equal(row, probe.HoveredRow);
    }

    [Fact]
    public void RefreshCore_DisabledControl_TrackedButNotHovered_G3Preserved()
    {
        var (probe, router, _) = Arrange(enabled: false);

        router.HandleMouseMove(50, 50);

        Assert.Same(probe, router.HoveredControl); // tracked as current
        Assert.False(probe.IsHovered); // G3: disabled never takes the hover variant
        Assert.Equal(0, probe.Enters); // and never fires OnMouseEnter
    }

    [Fact]
    public void RefreshCore_CapturedControl_KeepsHover_WheelMidDragDoesNotSteal()
    {
        var (probe, router, _) = Arrange();

        router.HandleMouseMove(50, 10);
        Assert.Same(probe, router.HoveredControl);
        router.Capture(probe); // a drag owns the pointer

        // Content moved a different control under the cursor: the captured control still owns hover.
        router.HandleMouseMove(300, 300);
        Assert.Same(probe, router.HoveredControl);
        Assert.True(probe.IsHovered);

        router.ReleaseCapture();
    }

    [Fact]
    public void RefreshHoverAtCursor_NoWindowHandle_IsSafeNoOp()
    {
        var window = new Window { Width = 400, Height = 400 };
        var router = new InputRouter(window);

        // No real HWND in the test host: the wrapper must guard on Handle == 0 and change nothing.
        var ex = Record.Exception(() => router.RefreshHoverAtCursor());
        Assert.Null(ex);
        Assert.Null(router.HoveredControl);
    }

    [Fact]
    public void RefreshCore_AfterListBoxWheelSettles_UpdatesListBoxHoveredIndex()
    {
        using var clock = new SmoothScrollerClock();

        var window = new Window { Width = 400, Height = 400 };
        var list = new ListBox
        {
            Width = 200,
            Height = 200,
            ItemHeight = 28,
        };
        for (int i = 0; i < 40; i++)
            list.Items.Add($"Item {i}");
        window.Add(list);
        list.IsVisualNode = true;
        list.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        var router = new InputRouter(window);

        router.HandleMouseMove(100, 20); // hover the row at offset 0
        Assert.Same(list, router.HoveredControl);
        int before = list.HoveredIndexForTest;

        // Scroll and let the smooth ease settle so the content has actually moved.
        Assert.True(((IScrollable)list).HandleScroll(-NativeConstants.WHEEL_DELTA, false));
        for (int f = 0; f < 240 && list.IsScrollAnimatingForTest; f++)
        {
            clock.Advance(16);
            ((IFrameTickable)list).OnFrameTick(16);
        }
        Assert.True(list.ScrollOffsetForTest > 0);

        // Re-running the hover core at the same cursor updates the ListBox's own hovered index.
        router.HandleMouseMove(100, 20);
        Assert.NotEqual(before, list.HoveredIndexForTest);
        Assert.Equal((20 - 2 + list.ScrollOffsetForTest) / 30, list.HoveredIndexForTest);
    }

    // ── Resting hover: the settle-hook must refresh once the eased scroll finishes, with NO manual
    //    post-scroll move and no pre-moved offset — the canonical "wheel once, hold cursor still" case. ──

    // Records the child-local Y of the last OnMouseMove so a scrolled-content re-delivery is observable.
    private sealed class MoveProbe : Control
    {
        public int LastLocalY = int.MinValue;
        public int Moves;

        protected internal override void OnMouseMove(int x, int y)
        {
            Moves++;
            LastLocalY = y;
        }
    }

    [Fact]
    public void ListBoxWheel_WhenSmoothScrollSettles_RefreshesRestingHover()
    {
        using var clock = new SmoothScrollerClock();

        var window = new Window { Width = 400, Height = 400 };
        var list = new ListBox
        {
            Width = 200,
            Height = 200,
            ItemHeight = 28,
        };
        for (int i = 0; i < 40; i++)
            list.Items.Add($"Item {i}");
        window.Add(list);
        list.IsVisualNode = true;
        list.ArrangeOverride(new Rectangle(0, 0, 200, 200));

        var router = new InputRouter(window) { CursorWindowPositionForTests = (100, 20) };
        window.SetInputRouterForTest(router);

        router.HandleMouseMove(100, 20); // cursor held here; hovers the row at offset 0
        Assert.Same(list, router.HoveredControl);
        int before = list.HoveredIndexForTest;

        // Wheel once and drive the frame-tick to settle. Nothing re-moves the offset by hand and there
        // is NO post-scroll HandleMouseMove — only the animating→settled hook may refresh the hover.
        Assert.True(((IScrollable)list).HandleScroll(-NativeConstants.WHEEL_DELTA, false));
        for (int f = 0; f < 400 && list.IsScrollAnimatingForTest; f++)
        {
            clock.Advance(16);
            ((IFrameTickable)list).OnFrameTick(16);
        }
        Assert.False(list.IsScrollAnimatingForTest); // settled

        Assert.True(list.ScrollOffsetForTest > 0);
        Assert.NotEqual(before, list.HoveredIndexForTest); // resting hover reflects the row NOW under the cursor
        Assert.Equal((20 - 2 + list.ScrollOffsetForTest) / 30, list.HoveredIndexForTest);
    }

    [Fact]
    public void ScrollViewerWheel_WhenSmoothScrollSettles_RefreshesRestingHover()
    {
        using var clock = new SmoothScrollerClock();

        var window = new Window { Width = 400, Height = 400 };
        var probe = new MoveProbe { Width = 200, Height = 400 }; // taller than the viewport → overflows
        var viewer = new ScrollViewer { Width = 200, Height = 100 };
        viewer.Add(probe);
        window.Add(viewer);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, 200, 100));

        var router = new InputRouter(window) { CursorWindowPositionForTests = (50, 50) };
        window.SetInputRouterForTest(router);

        router.HandleMouseMove(50, 50); // cursor held; child-local y = 50 at offset 0
        Assert.Same(probe, router.HoveredControl);
        Assert.Equal(50, probe.LastLocalY);

        Assert.True(((IScrollable)viewer).HandleScroll(-NativeConstants.WHEEL_DELTA, false));
        for (int f = 0; f < 400 && viewer.IsScrollAnimatingForTest; f++)
        {
            clock.Advance(16);
            ((IFrameTickable)viewer).OnFrameTick(16);
        }
        Assert.False(viewer.IsScrollAnimatingForTest); // settled

        Assert.True(viewer.ScrollY > 0);
        // The content moved up by ScrollY under the stationary cursor, so the same window point now maps
        // to a deeper child-local row — the settle-hook re-delivered hover there with no real mouse move.
        Assert.NotEqual(50, probe.LastLocalY);
        Assert.Equal(50 + viewer.ScrollY, probe.LastLocalY);
    }
}
