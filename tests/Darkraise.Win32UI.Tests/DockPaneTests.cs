namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DockPaneTests
{
    public DockPaneTests() => ThemeManager.Initialize();

    private sealed class Fixed(int w, int h) : Control
    {
        public override Size MeasureOverride(Size available) => new(w, h);

        public override void ArrangeOverride(Rectangle bounds) => ArrangedBounds = bounds;

        public Rectangle ArrangedBounds { get; private set; }

        protected override string GetWindowClassName() => "DockPaneFixed";
    }

    [Fact]
    public void Right_ContentSized_MeasuresContentWidth_FillsHeight()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Content = new Fixed(120, 40) };
        var size = pane.MeasureOverride(new Size(400, 300));
        Assert.Equal(120, size.Width); // docked axis = content width
        Assert.Equal(300, size.Height); // cross axis fills
    }

    [Fact]
    public void Bottom_ContentSized_MeasuresContentHeight_FillsWidth()
    {
        var pane = new DockPane { Edge = DockEdge.Bottom, Content = new Fixed(120, 40) };
        var size = pane.MeasureOverride(new Size(400, 300));
        Assert.Equal(400, size.Width);
        Assert.Equal(40, size.Height);
    }

    // ── Unbounded measure guard (CL-7) ──

    [Fact]
    public void Right_UnboundedHeight_FallsBackToContentCrossHeight()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Content = new Fixed(120, 40) };
        var size = pane.MeasureOverride(new Size(400, int.MaxValue));
        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(120, size.Width); // main axis (Extent) unaffected by the cross-axis guard
        Assert.Equal(40, size.Height); // cross axis falls back to the content's own hug height
    }

    [Fact]
    public void Bottom_UnboundedWidth_FallsBackToContentCrossWidth()
    {
        var pane = new DockPane { Edge = DockEdge.Bottom, Content = new Fixed(120, 40) };
        var size = pane.MeasureOverride(new Size(int.MaxValue, 300));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(120, size.Width); // cross axis falls back to the content's own hug width
        Assert.Equal(40, size.Height); // main axis (Extent) unaffected
    }

    // ── Cross-axis unbounded guard (CL-7, Task 6.6): DockPaneResizeGrip / DockPaneTrigger ──

    [Fact]
    public void ResizeGrip_Right_UnboundedHeight_FallsBackToThickness()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        var grip = new DockPaneResizeGrip(pane);
        var size = grip.MeasureOverride(new Size(400, int.MaxValue));
        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(DockPaneResizeGrip.Thickness, size.Width);
        Assert.Equal(DockPaneResizeGrip.Thickness, size.Height);
    }

    [Fact]
    public void ResizeGrip_Bottom_UnboundedWidth_FallsBackToThickness()
    {
        var pane = new DockPane { Edge = DockEdge.Bottom, Extent = 200 };
        var grip = new DockPaneResizeGrip(pane);
        var size = grip.MeasureOverride(new Size(int.MaxValue, 300));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(DockPaneResizeGrip.Thickness, size.Width);
        Assert.Equal(DockPaneResizeGrip.Thickness, size.Height);
    }

    [Fact]
    public void ResizeGrip_Right_Bounded_ReportsAvailableHeight()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        var grip = new DockPaneResizeGrip(pane);
        var size = grip.MeasureOverride(new Size(400, 300));
        Assert.Equal(DockPaneResizeGrip.Thickness, size.Width);
        Assert.Equal(300, size.Height);
    }

    // ── Grip accent hover (CL-33 parity, T-5.15): same D6 recipe as ResizableHandle ──

    [Fact]
    public void ResizeGrip_DotsDimTowardAccentOnHover_FullAccentOnPress()
    {
        // containers.md states (Resize grip hover / drag): hover dims the grip dots toward the
        // accent (Lerp(ForegroundMuted, Primary.Base, 0.6f)); pressed/dragging stays the visibly
        // stronger, full accent — mirrors ResizableHandle so the two grips do not diverge.
        var t = ThemeManager.Current;
        var hoverDot = Color.Lerp(t.ForegroundMuted, t.Primary.Base, 0.6f);
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        var grip = new DockPaneResizeGrip(pane);
        grip.IsHovered = true;

        var hover = new RecordingDrawingContext();
        grip.OnPaintContent(hover, new Rectangle(0, 0, 8, 100));
        Assert.Contains(hover.Rects, x => x.Op == "FillEllipse" && x.Color.Equals(hoverDot));
        Assert.DoesNotContain(hover.Rects, x => x.Color.Equals(t.Primary.Base));

        grip.IsHovered = false;
        grip.IsPressed = true;
        var press = new RecordingDrawingContext();
        grip.OnPaintContent(press, new Rectangle(0, 0, 8, 100));
        Assert.Contains(press.Rects, x => x.Op == "FillEllipse" && x.Color.Equals(t.Primary.Base));
    }

    [Fact]
    public void Trigger_Right_UnboundedHeight_FallsBackToCollapsedExtent()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 36,
        };
        var trigger = new DockPaneTrigger(pane);
        var size = trigger.MeasureOverride(new Size(400, int.MaxValue));
        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(36, size.Width);
        Assert.Equal(36, size.Height);
    }

    [Fact]
    public void Trigger_Bottom_UnboundedWidth_FallsBackToCollapsedExtent()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Bottom,
            Extent = 180,
            CollapsedExtent = 30,
        };
        var trigger = new DockPaneTrigger(pane);
        var size = trigger.MeasureOverride(new Size(int.MaxValue, 300));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(30, size.Width);
        Assert.Equal(30, size.Height);
    }

    [Fact]
    public void FixedExtent_UnboundedCrossAxis_FallsBackToZero_NoContentToMeasure()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 }; // no Content set
        var size = pane.MeasureOverride(new Size(400, int.MaxValue));
        Assert.Equal(200, size.Width);
        Assert.Equal(0, size.Height); // nothing to derive a natural cross size from
    }

    [Fact]
    public void FixedExtent_OverridesContentSize()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 260,
            Content = new Fixed(120, 40),
        };
        Assert.Equal(260, pane.MeasureOverride(new Size(400, 300)).Width);
    }

    [Fact]
    public void Extent_ClampedToMinMax()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 1000,
            MaxExtent = 300,
        };
        Assert.Equal(300, pane.MeasureOverride(new Size(400, 300)).Width);

        var pane2 = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 50,
            MinExtent = 120,
        };
        Assert.Equal(120, pane2.MeasureOverride(new Size(400, 300)).Width);
    }

    [Fact]
    public void IsOpen_False_DrivesExtentToZero_OverTicks()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        pane.BeginToggleForTests(open: false);
        Assert.Equal(1.0, pane.OpenProgressForTests, 2); // starts fully open
        pane.TickForTests();
        Assert.InRange(pane.OpenProgressForTests, 0.0, 0.99); // eased partway
        for (int i = 0; i < 60; i++)
            pane.TickForTests();
        Assert.Equal(0.0, pane.OpenProgressForTests, 2); // settled closed
        Assert.Equal(0, pane.MeasureOverride(new Size(400, 300)).Width); // extent collapsed
    }

    [Fact]
    public void FullyClosed_ExtentIsZero()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        pane.BeginToggleForTests(open: false);
        for (int i = 0; i < 60; i++)
            pane.TickForTests(); // fully closed (fraction 0)
        Assert.Equal(0, pane.MeasureOverride(new Size(400, 300)).Width);
    }

    [Fact]
    public void MidFlight_Animation_ExtentScalesWithProgress()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        pane.BeginToggleForTests(open: false); // _openFraction starts at 1.0, heading to 0

        for (int i = 0; i < 5; i++)
            pane.TickForTests(16f); // 5 × 16 ms = 80 ms into a 200 ms transition

        double progress = pane.OpenProgressForTests;
        Assert.InRange(progress, 0.05, 0.95); // strictly mid-range

        int w = pane.MeasureOverride(new Size(400, 300)).Width;
        Assert.InRange(w, 1, 199); // not zero, not full extent
    }

    [Fact]
    public void GripArrangedBeforeContent_WhenContentSetFirst()
    {
        var content = new Fixed(120, 300);
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        pane.Content = content; // content registered BEFORE grip
        pane.ShowResizeGrip = true; // grip added second

        var layout = (DockLayout)pane.Layout!;
        layout.Arrange(pane.Children, new Rectangle(0, 0, 200, 300), pane.Padding);

        // Grip (Left, 8 px) must consume first; the scroll wrapper (Fill) must begin at offset 8.
        var scroll = pane.Children.OfType<ScrollViewer>().Single();
        Assert.Equal(DockPaneResizeGrip.Thickness, scroll.Bounds.X);
    }

    [Fact]
    public void Trigger_ArrangesAtInnerEdge_WhenExpanded()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 36,
            Content = new Fixed(120, 300),
        };
        var trigger = pane.Children.OfType<DockPaneTrigger>().Single();
        var scroll = pane.Children.OfType<ScrollViewer>().Single();

        var layout = (DockLayout)pane.Layout!;
        layout.Arrange(pane.Children, new Rectangle(0, 0, 200, 300), pane.Padding);

        // Right pane: the trigger leads at the INNER (left) edge; content fills toward the screen (right) edge.
        Assert.Equal(0, trigger.Bounds.X);
        Assert.True(scroll.Bounds.X >= trigger.Bounds.X + trigger.Bounds.Width);
    }

    [Fact]
    public void SetExtentFromDrag_ClampsToBounds()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            MinExtent = 120,
            MaxExtent = 320,
        };
        pane.SetExtentFromDrag(400);
        Assert.Equal(320, pane.Extent);
        pane.SetExtentFromDrag(50);
        Assert.Equal(120, pane.Extent);
        pane.SetExtentFromDrag(260);
        Assert.Equal(260, pane.Extent);
    }

    [Fact]
    public void ShowResizeGrip_AddsGripChild_OnlyInFixedMode()
    {
        var fixedPane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            ShowResizeGrip = true,
        };
        Assert.Contains(fixedPane.Children, c => c is DockPaneResizeGrip);

        var contentPane = new DockPane { Edge = DockEdge.Right, ShowResizeGrip = true }; // Extent 0 => content-sized
        Assert.DoesNotContain(contentPane.Children, c => c is DockPaneResizeGrip);
    }

    [Fact]
    public void CrossExtent_NonZero_WhenDockedAxisCollapsed()
    {
        // A collapsed Right pane has Width 0 but Height > 0; the animation gate must use the cross axis.
        var right = new DockPane { Edge = DockEdge.Right };
        right.IsVisualNode = true;
        right.ArrangeOverride(new Rectangle(0, 0, 0, 120));
        Assert.True(right.CrossExtentForTests > 0);

        var bottom = new DockPane { Edge = DockEdge.Bottom };
        bottom.IsVisualNode = true;
        bottom.ArrangeOverride(new Rectangle(0, 0, 200, 0));
        Assert.True(bottom.CrossExtentForTests > 0);
    }

    [Fact]
    public void CollapsedExtent_ClosedRestsAtCollapsed_NotZero()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 40,
        };
        // Open (default fraction 1) measures the full extent.
        Assert.Equal(200, pane.MeasureOverride(new Size(400, 300)).Width);

        pane.BeginToggleForTests(open: false);
        for (int i = 0; i < 60; i++)
            pane.TickForTests(); // settle closed (fraction 0)
        Assert.Equal(40, pane.MeasureOverride(new Size(400, 300)).Width);
    }

    [Fact]
    public void CollapsedExtent_MidFlight_BetweenCollapsedAndOpen()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 40,
        };
        pane.BeginToggleForTests(open: false);
        pane.TickForTests(); // ~one frame in
        int w = pane.MeasureOverride(new Size(400, 300)).Width;
        Assert.InRange(w, 41, 199);
    }

    [Fact]
    public void Trigger_MeasuresToCollapsedExtent()
    {
        var right = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 36,
        };
        var rt = new DockPaneTrigger(right);
        Assert.Equal(36, rt.MeasureOverride(new Size(400, 300)).Width);

        var bottom = new DockPane
        {
            Edge = DockEdge.Bottom,
            Extent = 180,
            CollapsedExtent = 30,
        };
        var bt = new DockPaneTrigger(bottom);
        Assert.Equal(30, bt.MeasureOverride(new Size(400, 300)).Height);
    }

    [Fact]
    public void Trigger_Click_TogglesOpenBothWays()
    {
        // The toggle lives in OnClick (CL-33) — the router fires it for a mouse press+release
        // over the trigger, and the base Enter/Space synthesis fires the same path (§10).
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 36,
            Title = "Inspector",
        };
        var trigger = new DockPaneTrigger(pane);
        Assert.True(pane.IsOpen);
        trigger.OnClick();
        Assert.False(pane.IsOpen);
        trigger.OnClick();
        Assert.True(pane.IsOpen);
    }

    [Fact]
    public void Trigger_EnterAndSpace_ToggleThePane()
    {
        // CL-33: the rail was a focusable-but-keyboard-dead tab stop.
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 36,
            Title = "Inspector",
        };
        var trigger = new DockPaneTrigger(pane);
        Assert.True(pane.IsOpen);

        trigger.OnKeyDown(0x0D); // Enter fires on key-down
        Assert.False(pane.IsOpen);

        trigger.OnKeyDown(0x20); // Space arms on down...
        Assert.False(pane.IsOpen);
        trigger.OnKeyUp(0x20); // ...and fires on key-up
        Assert.True(pane.IsOpen);
    }

    private sealed class Stub : Control
    {
        public override Size MeasureOverride(Size available) => new(120, 40);

        public override void ArrangeOverride(Rectangle bounds) { }

        protected override string GetWindowClassName() => "DockPaneStub";
    }

    [Fact]
    public void Trigger_VisibleWhenOpen_AndWhenCollapsed()
    {
        var content = new Stub();
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 40,
            Content = content,
        };
        var trigger = pane.Children.OfType<DockPaneTrigger>().Single();
        var scroll = pane.Children.OfType<ScrollViewer>().Single();
        Assert.Contains(content, scroll.Children);

        // Open: trigger AND the content wrapper both visible.
        Assert.True(trigger.Visible);
        Assert.True(scroll.Visible);

        pane.BeginToggleForTests(open: false);
        for (int i = 0; i < 60; i++)
            pane.TickForTests();

        // Collapsed: trigger still visible, content wrapper hidden.
        Assert.True(trigger.Visible);
        Assert.False(scroll.Visible);

        pane.IsOpen = true; // snaps open
        Assert.True(scroll.Visible);
        Assert.True(trigger.Visible);
    }

    [Fact]
    public void Content_IsWrappedInScrollViewer()
    {
        var content = new Stub();
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            Content = content,
        };
        var scroll = pane.Children.OfType<ScrollViewer>().Single();
        Assert.Contains(content, scroll.Children);
        Assert.Same(content, pane.Content); // public API still returns the inner content
    }

    [Fact]
    public void Content_Replaced_ReusesWrapper_SwapsInnerContent()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            Content = new Stub(),
        };
        var replacement = new Stub();
        pane.Content = replacement;
        var scroll = pane.Children.OfType<ScrollViewer>().Single(); // exactly one wrapper, reused
        Assert.Contains(replacement, scroll.Children);
        Assert.Same(replacement, pane.Content);
    }

    [Fact]
    public void ContentOverflow_ForwardsToWrapper()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            Content = new Stub(),
            ContentOverflow = ScrollOverflow.Both,
        };
        var scroll = pane.Children.OfType<ScrollViewer>().Single();
        Assert.Equal(ScrollOverflow.Both, scroll.Overflow);
    }

    [Fact]
    public void CollapsedExtent_Zero_CreatesNoTrigger()
    {
        var content = new Stub();
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            Content = content,
        }; // CollapsedExtent default 0
        Assert.Empty(pane.Children.OfType<DockPaneTrigger>());
        var scroll = pane.Children.OfType<ScrollViewer>().Single();

        pane.IsOpen = false; // fully hides, no trigger
        Assert.Empty(pane.Children.OfType<DockPaneTrigger>());
        Assert.False(scroll.Visible);
    }

    [Fact]
    public void Topology_ChangeWhileCollapsed_KeepsContentHidden_TriggerVisible()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 40,
            Content = new Stub(),
        };
        var trigger = pane.Children.OfType<DockPaneTrigger>().Single();

        pane.BeginToggleForTests(open: false);
        for (int i = 0; i < 60; i++)
            pane.TickForTests();

        var replacement = new Stub();
        pane.Content = replacement; // mutate topology while collapsed
        var scroll = pane.Children.OfType<ScrollViewer>().Single();
        Assert.Contains(replacement, scroll.Children);
        Assert.False(scroll.Visible); // collapsed → wrapper hidden
        Assert.True(trigger.Visible); // rail still visible
    }

    private sealed class StubConductor : OneActiveConductor<DarkraiseScreen> { }

    [Fact]
    public void AppShell_DocksRightAndBottomPanels_AsSiblingsOfContent()
    {
        var shell = new AppShell { ShowSidebar = false };
        var right = new DockPane { Edge = DockEdge.Right, Extent = 100 };
        var bottom = new DockPane { Edge = DockEdge.Bottom, Extent = 60 };
        shell.RightPanel = right;
        shell.BottomPanel = bottom;
        shell.Bind(new StubConductor(), []);

        Assert.Contains(right, shell.Children);
        Assert.Contains(bottom, shell.Children);
    }

    [Fact]
    public void Trigger_IsPaintedOnTop()
    {
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            CollapsedExtent = 36,
            Content = new Stub(),
        };
        var trigger = pane.Children.OfType<DockPaneTrigger>().Single();
        Assert.True(trigger.PaintOnTop);
    }

    private sealed class OrderHost : ContainerControl
    {
        public override void PerformLayout() { } // keep manually-assigned child bounds
    }

    [Fact]
    public void PaintOnTop_Child_RendersAfterNormalSiblings()
    {
        var host = new OrderHost { Visible = true };
        host.IsVisualNode = true;
        var top = new Marker { Fill = new Color(10, 20, 30, 255), PaintOnTop = true };
        var normal = new Marker { Fill = new Color(40, 50, 60, 255) };
        host.Add(top); // added FIRST → without PaintOnTop it would paint under
        host.Add(normal); // added SECOND → would paint over
        top.IsVisualNode = true;
        normal.IsVisualNode = true;
        top.ArrangeOverride(new Rectangle(0, 0, 50, 50));
        normal.ArrangeOverride(new Rectangle(0, 0, 50, 50));
        host.ArrangeOverride(new Rectangle(0, 0, 50, 50));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 50, 50);

        var rects = ctx.Rects.ToList();
        int topIdx = rects.FindIndex(r => r.Color.R == 10);
        int normalIdx = rects.FindIndex(r => r.Color.R == 40);
        Assert.True(topIdx >= 0 && normalIdx >= 0, "both markers must paint");
        Assert.True(topIdx > normalIdx, "PaintOnTop child must render after (on top of) normal siblings");
    }

    private sealed class RelayoutSpyHost : Panel
    {
        public int LayoutCount { get; private set; }

        public override void PerformLayout() => LayoutCount++;
    }

    [Fact]
    public void SetExtentFromDrag_SameExtent_DoesNotRelayout()
    {
        var spy = new RelayoutSpyHost { IsVisualNode = false };
        var pane = new DockPane
        {
            Edge = DockEdge.Right,
            Extent = 200,
            ShowResizeGrip = true,
        };
        spy.Add(pane);
        pane.IsVisualNode = true;
        int before = spy.LayoutCount;

        pane.SetExtentFromDrag(200); // resolves to the same extent → guarded, no relayout
        Assert.Equal(before, spy.LayoutCount);

        pane.SetExtentFromDrag(160); // changes extent → relayouts
        Assert.True(spy.LayoutCount > before, "a real size change must relayout the host");
    }

    // ── Reduced motion (Task 5.3, M-27): TransitionDuration's read point clamps via MotionSettings ──

    [Fact]
    public void TickForTests_ClosingMidFlight_SettlesOneTickAfterAnimationsAreDisabled()
    {
        var pane = new DockPane { Edge = DockEdge.Right, Extent = 200 };
        pane.BeginToggleForTests(open: false); // _openFraction starts at 1.0, heading to 0
        pane.TickForTests(100f); // half of the default 200ms transition
        Assert.InRange(pane.OpenProgressForTests, 0.01, 0.99);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        pane.TickForTests(1f); // TransitionDuration now reads 0 live — one more tick settles fully
        Assert.Equal(0.0, pane.OpenProgressForTests, 2);
    }
}
