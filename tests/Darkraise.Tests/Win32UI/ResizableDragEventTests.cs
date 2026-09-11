namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ResizableDragEventTests
{
    public ResizableDragEventTests() => ThemeManager.Initialize();

    private static Resizable TwoPane()
    {
        var r = new Resizable { Left = new Panel(), Right = new Panel() };
        r.IsVisualNode = true;
        r.ArrangeOverride(new Rectangle(0, 0, 520, 120));
        return r;
    }

    [Fact]
    public void Committed_event_reports_the_new_fraction()
    {
        var split = new Resizable { Left = new Panel(), Right = new Panel() };
        float? seen = null;
        split.LeftFractionCommitted += f => seen = f;

        split.SimulateHandleDragForTest(0.31f);

        Assert.NotNull(seen);
        Assert.Equal(0.31f, seen!.Value, 3);
    }

    [Fact]
    public void Setting_the_fraction_directly_does_not_raise_it()
    {
        var split = new Resizable { Left = new Panel(), Right = new Panel() };
        bool raised = false;
        split.LeftFractionCommitted += _ => raised = true;

        split.LeftFraction = 0.4f;

        Assert.False(raised);
    }

    // The tests below drive the real ResizableHandle mouse handlers directly (OnMouseDown /
    // OnMouseMove / OnMouseUp) instead of the SimulateHandleDragForTest seam, because that seam never
    // exercises the code that decides WHEN a drag ends — which is exactly where the bug lived.

    [Fact]
    public void Real_drag_fires_once_with_the_post_drag_fraction()
    {
        var split = TwoPane();
        var h = split.HandleForTest(0);
        var seen = new List<float>();
        split.LeftFractionCommitted += f => seen.Add(f);

        // The real message pump sets IsPressed before OnMouseDown and clears it before OnMouseUp
        // (Control.HandleMouseDown/HandleMouseUp); OnMouseMove only acts while IsPressed, so a test
        // driving the handlers directly has to reproduce that ordering itself.
        h.IsPressed = true;
        h.OnMouseDown(MouseButton.Left, 4, 60); // grab the band centre
        h.OnMouseMove(4 - 130, 60); // drag 130px left
        h.IsPressed = false;
        h.OnMouseUp(MouseButton.Left, 4 - 130, 60);

        Assert.Single(seen);
        Assert.Equal(split.LeftFraction, seen[0], 3);
        Assert.NotEqual(0.5f, seen[0], 2); // sanity: the drag actually moved it
    }

    [Fact]
    public void Click_without_movement_fires_nothing()
    {
        var split = TwoPane();
        var h = split.HandleForTest(0);
        bool raised = false;
        split.LeftFractionCommitted += _ => raised = true;

        h.OnMouseDown(MouseButton.Left, 4, 60);
        h.OnMouseUp(MouseButton.Left, 4, 60); // released without ever moving

        Assert.False(raised);
    }

    [Fact]
    public void DoubleClick_reset_reports_the_post_reset_fraction_not_the_stale_one()
    {
        var split = TwoPane(); // declared 50/50
        var h = split.HandleForTest(0);

        // Establish Initial and move off it WITHOUT touching OnMouseDown's click-timing state, so the
        // double-click below is judged only against its own two presses.
        split.ResizeFromHandleForTest(0, 130f);
        float dragged = split.LeftFraction;
        Assert.NotEqual(0.5f, dragged, 2);

        var seen = new List<float>();
        split.LeftFractionCommitted += f => seen.Add(f);

        h.OnMouseDown(MouseButton.Left, 4, 60); // first press of the pair — not yet a double-click
        h.OnMouseUp(MouseButton.Left, 4, 60);
        h.OnMouseDown(MouseButton.Left, 4, 60); // within the system double-click window → resets
        h.OnMouseUp(MouseButton.Left, 4, 60);

        Assert.Single(seen); // the stale first-press value must not have been reported separately
        Assert.Equal(0.5f, seen[0], 2); // reports where the reset actually settled...
        Assert.Equal(0.5f, split.LeftFraction, 2); // ...which matches the control's real state
    }

    [Fact]
    public void SubThreshold_move_fires_nothing_and_does_not_resize()
    {
        var split = TwoPane();
        var h = split.HandleForTest(0);
        bool raised = false;
        split.LeftFractionCommitted += _ => raised = true;

        // 1px is inside any tolerance SystemDragThreshold can produce — it guarantees at least 1 and
        // Exceeds compares with a strict '>' — so this is jitter on every host, not just this one.
        // Same reasoning as TabDragControllerTests.SmallMouseMove_DoesNotStartDrag.
        h.IsPressed = true;
        h.OnMouseDown(MouseButton.Left, 4, 60);
        h.OnMouseMove(5, 60); // 1px
        h.IsPressed = false;
        h.OnMouseUp(MouseButton.Left, 5, 60);

        Assert.False(raised);
        Assert.Equal(0.5f, split.LeftFraction, 2); // never resized either — not just uncommitted
    }

    [Fact]
    public void Once_dragging_a_move_back_near_the_press_point_still_resizes()
    {
        // The threshold only decides whether the GESTURE counts as a drag, once — mirroring
        // TabDragController's Pressed->Dragging latch. Comparing every move against the ORIGINAL
        // press-time local coordinates would not just be overly strict — those coordinates stop
        // being meaningful once the handle first re-arranges mid-drag (ResizeFromHandle moves it to
        // stay pinned under the cursor, shifting its local origin too), so a later move landing back
        // in that original numeric range must still be applied, not silently dropped as fresh jitter.
        var split = TwoPane();
        var h = split.HandleForTest(0);

        h.IsPressed = true;
        h.OnMouseDown(MouseButton.Left, 4, 60); // grab the band centre
        h.OnMouseMove(4 - 130, 60); // confirm the drag, well past threshold
        float afterFirstMove = split.LeftFraction;
        Assert.NotEqual(0.5f, afterFirstMove, 2);

        h.OnMouseMove(5, 60); // local x back within 1px of the original press-time coordinate (4)
        h.IsPressed = false;
        h.OnMouseUp(MouseButton.Left, 5, 60);

        // Once dragging, this move must still be applied, not silently ignored just because its raw
        // local coordinates happen to fall back within the original press-time tolerance.
        Assert.NotEqual(afterFirstMove, split.LeftFraction, 3);
    }

    [Fact]
    public void Collapse_and_restore_raise_nothing()
    {
        var split = TwoPane();
        split.ResizeFromHandleForTest(0, 130f);
        bool raised = false;
        split.LeftFractionCommitted += _ => raised = true;

        split.SetPanelCollapsed(1, true);
        split.SetPanelCollapsed(1, false);
        split.SetPanelCollapsed(0, true);
        split.SetPanelCollapsed(0, false);

        Assert.False(raised);
    }

    [Fact]
    public void A_drag_whose_pane_collapses_mid_gesture_commits_nothing()
    {
        var split = TwoPane();
        var h = split.HandleForTest(0);
        var seen = new List<float>();
        split.LeftFractionCommitted += f => seen.Add(f);

        h.IsPressed = true;
        h.OnMouseDown(MouseButton.Left, 4, 60);
        h.OnMouseMove(4 - 130, 60); // a confirmed drag
        split.SetPanelCollapsed(1, true); // the split now reads 1
        h.IsPressed = false;
        h.OnMouseUp(MouseButton.Left, 4 - 130, 60);

        Assert.Empty(seen);
    }

    [Fact]
    public void Enter_reset_reports_the_post_reset_fraction()
    {
        var split = TwoPane(); // declared 50/50
        var h = split.HandleForTest(0);
        split.ResizeFromHandleForTest(0, 130f); // establish Initial and move off it
        Assert.NotEqual(0.5f, split.LeftFraction, 2);

        var seen = new List<float>();
        split.LeftFractionCommitted += f => seen.Add(f);

        h.OnKeyDown(0x0D, shift: false); // VK_RETURN

        Assert.Single(seen);
        Assert.Equal(0.5f, seen[0], 2);
        Assert.Equal(0.5f, split.LeftFraction, 2);
    }
}
