namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ScrollViewerScrollbarTests
{
    public ScrollViewerScrollbarTests() => ThemeManager.Initialize();

    private const int ViewW = 200;
    private const int ViewH = 150;

    private static ScrollViewer CreateVerticalOverflowViewer(out Panel child)
    {
        child = new Panel { Height = 600 };
        var viewer = new ScrollViewer();
        viewer.Add(child);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, ViewW, ViewH));
        return viewer;
    }

    [Fact]
    public void ReservedGutter_MatchesStripWidth()
    {
        _ = CreateVerticalOverflowViewer(out var child);
        Assert.Equal(ViewW - ScrollbarPainter.StripWidth, child.Width);
    }

    [Fact]
    public void VerticalThumb_PaintsInTheGutter_WithAccentBlend()
    {
        var viewer = CreateVerticalOverflowViewer(out _);

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(viewer, ctx, ViewW, ViewH);

        // Idle thumb: 4px wide, centred in the 14px lane: X = 200 - 14 + 5 = 191.
        var expected = Color.Lerp(ThemeManager.Current.ForegroundMuted, ThemeManager.Current.Primary.Base, 0.30f);
        var thumb = Assert.Single(
            ctx.Rects,
            r =>
                r.Op == "FillRoundedRect"
                && r.X == ViewW - ScrollbarPainter.StripWidth + 5
                && r.W == 4
                && r.Color.R == expected.R
                && r.Color.G == expected.G
                && r.Color.B == expected.B
                && r.Color.A == 150
        );
        Assert.Equal(14, thumb.Y); // travel starts below the 14px top stepper button
    }

    [Fact]
    public void HorizontalBar_PaintsInVisualNodeMode()
    {
        var child = new Panel { Width = 600, Height = 100 };
        var viewer = new ScrollViewer { HorizontalScrollEnabled = true };
        viewer.Add(child);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, ViewW, ViewH));

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(viewer, ctx, ViewW, ViewH);

        var thumb = Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.H == 4 && (int)r.Y == ViewH - ScrollbarPainter.StripWidth + 5
        );
        Assert.Equal(ViewH - ScrollbarPainter.StripWidth + 5, thumb.Y); // centred in the lane
        Assert.Equal(14, thumb.X); // travel starts after the 14px left stepper button
    }

    // ── Unbounded measure guard (CL-7) ──

    [Fact]
    public void MeasureOverride_UnboundedWidth_FallsBackToContentWidth()
    {
        var child = new Panel { Width = 600, Height = 100 };
        var viewer = new ScrollViewer { HorizontalScrollEnabled = true };
        viewer.Add(child);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, ViewW, ViewH)); // populates _contentWidth via PerformLayout

        var size = viewer.MeasureOverride(new Size(int.MaxValue, 300));

        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(600, size.Width); // falls back to the content width captured during layout
    }

    [Fact]
    public void HoveredThumb_ExpandsAndBrightens()
    {
        using var clock = new ScrollbarFadeClock();
        var viewer = CreateVerticalOverflowViewer(out _);

        // Simulate mouse entering the vertical scrollbar gutter (right 14px strip).
        // X = ViewW - 5 = 195 is inside the strip; Y = 50 is anywhere mid-track.
        viewer.OnMouseMove(ViewW - 5, 50);
        clock.Advance(1_000); // settle the hover fade

        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(viewer, ctx, ViewW, ViewH);

        // Hovered thumb: width 8, centred: X = 200 - 14 + 3 = 189
        var expected = Color.Lerp(ThemeManager.Current.ForegroundMuted, ThemeManager.Current.Primary.Base, 0.45f);
        var thumb = Assert.Single(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.W == 8 && (int)r.X == ViewW - ScrollbarPainter.StripWidth + 3
        );
        Assert.Equal(expected.R, thumb.Color.R);
        Assert.Equal(expected.G, thumb.Color.G);
        Assert.Equal(expected.B, thumb.Color.B);
        Assert.Equal(220, thumb.Color.A);
    }

    [Fact]
    public void OverlayMode_StripWinsHitTestOverContent()
    {
        // Overlay viewers (ReserveScrollbarSpace = false) keep content at full
        // width, so without a claim the deepest child would swallow every strip
        // click and the bar could never be hovered or dragged (sidebar bug).
        var content = new Panel { Height = 600 };
        var viewer = new ScrollViewer { ReserveScrollbarSpace = false };
        viewer.Add(content);
        var host = new Panel();
        host.IsVisualNode = true;
        host.Add(viewer);
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, ViewW, ViewH));

        Assert.Same(viewer, Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, ViewW - 5, 50)); // strip
        Assert.Same(content, Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 50, 50)); // content area
    }

    [Fact]
    public void Sidebar_ScrollbarStrip_ReceivesHitTest()
    {
        var sidebar = new Sidebar();
        sidebar.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(sidebar);
        var section = sidebar.AddSection("Main");
        for (int i = 0; i < 20; i++)
            section.AddItem(IconKind.House, $"Item {i}");
        ContainerControl.PropagateVisualMode(sidebar);
        sidebar.ArrangeOverride(new Rectangle(0, 0, 256, 240)); // overflows

        var hit = Darkraise.Win32UI.Core.HitTestEngine.HitTest(sidebar, 250, 120); // inside the strip
        Assert.IsType<ScrollViewer>(hit);
    }

    [Fact]
    public void DragOnThumb_ScrollsContent()
    {
        using var clock = new ScrollbarFadeClock();
        var viewer = CreateVerticalOverflowViewer(out _);
        Assert.Equal(0, viewer.ScrollY);

        // Steppers reserve 14px at each track end, so the thumb's travel track is
        // 150 - 28 = 122 long: thumb length = 122*150/600 = 30 → thumb spans Y [14, 44).
        // Press at y=20 grabs the thumb (y=10 would land on the top stepper).
        viewer.OnMouseDown(MouseButton.Left, ViewW - 5, 20);
        Assert.Equal(0, viewer.ScrollY); // thumb grab keeps the offset
        viewer.OnMouseMove(ViewW - 5, 70);
        viewer.OnMouseUp(MouseButton.Left, ViewW - 5, 70);
        clock.Advance(1_000); // settle the post-drag fade back to the idle thumb

        Assert.InRange(viewer.ScrollY, 1, viewer.MaxScrollY);

        // The painted thumb tracks the new offset on the next render.
        var ctx = new RecordingDrawingContext();
        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(viewer, ctx, ViewW, ViewH);
        var thumb = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRect" && r.W == 4);
        Assert.True(thumb.Y > 0, $"thumb should move down, was at Y={thumb.Y}");
    }

    [Fact]
    public void WheelEase_RepositionsChildrenAcrossTicks()
    {
        // Regression: the smooth-scroll offset is time-based (it advances BETWEEN frame
        // ticks, not within one). OnFrameTick compared a same-tick before/after snapshot,
        // which never differed, so RepositionChildren never ran — the scrollbar moved but
        // the child content stayed frozen at the top.
        using var clock = new SmoothScrollerClock();
        var viewer = CreateVerticalOverflowViewer(out var child);
        Assert.Equal(0, child.Y);

        viewer.SimulateWheel(-1); // arm a wheel-down ease at the controlled clock

        for (int i = 0; i < 8; i++)
        {
            clock.Advance(16);
            ((IFrameTickable)viewer).OnFrameTick(16);
        }

        Assert.True(viewer.ScrollY > 0, $"offset should advance, was {viewer.ScrollY}");
        Assert.Equal(-viewer.ScrollY, child.Y); // child follows the offset, not frozen at 0
    }

    [Fact]
    public void RightButtonRelease_DoesNotEndALeftThumbDrag()
    {
        using var clock = new ScrollbarFadeClock();
        var viewer = CreateVerticalOverflowViewer(out _);

        // The thumb spans Y [14, 44) at offset 0 (see DragOnThumb_ScrollsContent).
        viewer.OnMouseDown(MouseButton.Left, ViewW - 5, 20);
        viewer.OnMouseUp(MouseButton.Right, ViewW - 5, 20);
        viewer.OnMouseMove(ViewW - 5, 70);

        Assert.InRange(viewer.ScrollY, 1, viewer.MaxScrollY);
    }

    [Fact]
    public void RightButtonRelease_DoesNotEndALeftThumbDragOnTheNativeOverlay()
    {
        using var clock = new ScrollbarFadeClock();
        var viewer = CreateVerticalOverflowViewer(out _);
        var overlay = viewer.CreateScrollbarOverlayForTest(horizontal: false);
        overlay.Width = ScrollbarPainter.StripWidth;
        overlay.Height = ViewH;

        // The overlay's track is its own 150 px height over the same 600 px content, so the thumb spans Y [14, 44)
        // as in DragOnThumb_ScrollsContent.
        overlay.OnMouseDown(MouseButton.Left, 5, 20);
        overlay.OnMouseUp(MouseButton.Right, 5, 20);
        overlay.HandleMessage(NativeConstants.WM_MOUSEMOVE, IntPtr.Zero, (IntPtr)((70 << 16) | 5));

        Assert.InRange(viewer.ScrollY, 1, viewer.MaxScrollY);
    }
}
