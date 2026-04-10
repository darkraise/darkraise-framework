namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Tabs.Input;
using Darkraise.Win32UI.Layout;

public class TabDragControllerTests
{
    private static IReadOnlyList<Rectangle> ThreeEqualTabs() => new[]
    {
        new Rectangle(0, 0, 100, 40),
        new Rectangle(100, 0, 100, 40),
        new Rectangle(200, 0, 100, 40),
    };

    [Fact]
    public void MouseDown_OnTab_EntersPressed()
    {
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(tabIndex: 1, mouseX: 150, mouseY: 20, ThreeEqualTabs());
        Assert.Equal(TabDragPhase.Pressed, d.Phase);
    }

    [Fact]
    public void SmallMouseMove_DoesNotStartDrag()
    {
        var d = new TabDragController(enabled: true);
        d.HandleMouseDown(1, 150, 20, ThreeEqualTabs());
        d.HandleMouseMove(153, 20, ThreeEqualTabs());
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
}
