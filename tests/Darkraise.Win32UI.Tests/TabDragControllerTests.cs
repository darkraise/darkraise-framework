namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Tabs.Input;
using Darkraise.Win32UI.Layout;

public class TabDragControllerTests
{
    private static IReadOnlyList<Rectangle> ThreeEqualTabs() =>
        new[] { new Rectangle(0, 0, 100, 40), new Rectangle(100, 0, 100, 40), new Rectangle(200, 0, 100, 40) };

    [Fact]
    public void MouseDown_OnTab_EntersPressed()
    {
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(tabIndex: 1, mouseX: 150, mouseY: 20, ThreeEqualTabs());
        Assert.Equal(TabDragPhase.Pressed, d.Phase);
    }

    /// <summary>
    /// One pixel, not three: the tolerance is the system's <c>SM_CXDRAG</c> halved, which a user
    /// can configure, and <c>SystemDragThreshold</c> only guarantees it is at least 1. A move of 1
    /// is inside any threshold the helper can produce, so this does not depend on the host machine.
    /// </summary>
    [Fact]
    public void SmallMouseMove_DoesNotStartDrag()
    {
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(1, 150, 20, ThreeEqualTabs());
        d.HandleMouseMove(151, 20, ThreeEqualTabs());
        Assert.Equal(TabDragPhase.Pressed, d.Phase);
    }

    [Fact]
    public void MouseMove_BeyondThreshold_StartsDragging()
    {
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(1, 150, 20, ThreeEqualTabs());
        d.HandleMouseMove(160, 20, ThreeEqualTabs());
        Assert.Equal(TabDragPhase.Dragging, d.Phase);
    }

    [Fact]
    public void MouseUp_InDragging_ReturnsResultMoveInfo()
    {
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(0, 50, 20, ThreeEqualTabs());
        d.HandleMouseMove(250, 20, ThreeEqualTabs());
        var result = d.HandleMouseUp(ThreeEqualTabs());
        Assert.NotNull(result);
        Assert.Equal(0, result.Value.FromIndex);
        Assert.True(result.Value.ToIndex > 0);
        Assert.Equal(TabDragPhase.Idle, d.Phase);
    }

    [Fact]
    public void Escape_CancelsDrag_NoMutation()
    {
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(0, 50, 20, ThreeEqualTabs());
        d.HandleMouseMove(200, 20, ThreeEqualTabs());
        d.HandleEscape();
        Assert.Equal(TabDragPhase.Idle, d.Phase);
    }

    [Fact]
    public void Disabled_DoesNothing()
    {
        var d = new TabDragController(enabled: false);
        d.HandleMouseDown(1, 150, 20, ThreeEqualTabs());
        Assert.Equal(TabDragPhase.Idle, d.Phase);
    }

    [Fact]
    public void RightwardDrag_LandsInTheIntendedSlot_NotOnePastIt()
    {
        // Drag tab 0 (A) and release over B's right half (x=160). It should land between B and C,
        // i.e. Move(0, 1) -> [B, A, C]; the off-by-one bug returned ToIndex 2 -> [B, C, A].
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(0, 50, 20, ThreeEqualTabs());
        d.HandleMouseMove(160, 20, ThreeEqualTabs());
        var result = d.HandleMouseUp(ThreeEqualTabs());
        Assert.NotNull(result);
        Assert.Equal(0, result.Value.FromIndex);
        Assert.Equal(1, result.Value.ToIndex);
    }

    [Fact]
    public void DragFirstTabFullyRight_LandsLast()
    {
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(0, 50, 20, ThreeEqualTabs());
        d.HandleMouseMove(300, 20, ThreeEqualTabs()); // past every tab
        var result = d.HandleMouseUp(ThreeEqualTabs());
        Assert.NotNull(result);
        Assert.Equal(2, result.Value.ToIndex); // Move(0,2) -> [B, C, A]
    }

    [Theory]
    [InlineData(60, 0)] // still over A's own right half: no move, so the preview must not shift B
    [InlineData(160, 1)]
    [InlineData(280, 2)]
    [InlineData(900, 2)] // past the strip end: the last slot, never one past it
    public void DragState_DropTarget_IsTheSlotTheReleaseWouldUse(int mouseX, int expectedSlot)
    {
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(0, 50, 20, ThreeEqualTabs());
        d.HandleMouseMove(mouseX, 20, ThreeEqualTabs());

        Assert.Equal(expectedSlot, d.BuildDragState(ThreeEqualTabs())!.Value.DropTargetIndex);
    }

    [Fact]
    public void DragLastTabFullyLeft_LandsFirst()
    {
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(2, 250, 20, ThreeEqualTabs());
        d.HandleMouseMove(0, 20, ThreeEqualTabs());
        var result = d.HandleMouseUp(ThreeEqualTabs());
        Assert.NotNull(result);
        Assert.Equal(0, result.Value.ToIndex); // Move(2,0) -> [C, A, B]
    }
}
