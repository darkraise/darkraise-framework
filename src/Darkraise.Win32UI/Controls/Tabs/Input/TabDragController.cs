namespace Darkraise.Win32UI.Controls.Tabs.Input;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Layout;

public enum TabDragPhase
{
    Idle,
    Pressed,
    Dragging,
}

public readonly struct TabDragResult
{
    public int FromIndex { get; init; }
    public int ToIndex { get; init; }
}

internal sealed class TabDragController
{
    private const int DragThreshold = 4;

    private readonly bool _enabled;
    private int _pressedIndex = -1;
    private int _pressedX;
    private int _pressedY;
    private int _currentX;
    private int _currentY;

    public TabDragPhase Phase { get; private set; } = TabDragPhase.Idle;

    public TabDragController(bool enabled)
    {
        _enabled = enabled;
    }

    public TabDragState? BuildDragState(IReadOnlyList<Rectangle> bounds)
    {
        if (Phase != TabDragPhase.Dragging)
            return null;
        int drop = FindDropTarget(bounds, _currentX);
        return new TabDragState
        {
            DraggedIndex = _pressedIndex,
            DropTargetIndex = drop,
            DragGhostOffsetX = _currentX - _pressedX,
            DragGhostOffsetY = _currentY - _pressedY,
        };
    }

    public void HandleMouseDown(int tabIndex, int mouseX, int mouseY, IReadOnlyList<Rectangle> bounds)
    {
        if (!_enabled || tabIndex < 0 || tabIndex >= bounds.Count)
            return;
        _pressedIndex = tabIndex;
        _pressedX = mouseX;
        _pressedY = mouseY;
        _currentX = mouseX;
        _currentY = mouseY;
        Phase = TabDragPhase.Pressed;
    }

    public void HandleMouseMove(int mouseX, int mouseY, IReadOnlyList<Rectangle> bounds)
    {
        if (Phase == TabDragPhase.Idle)
            return;
        _currentX = mouseX;
        _currentY = mouseY;

        if (Phase == TabDragPhase.Pressed)
        {
            int dx = Math.Abs(mouseX - _pressedX);
            int dy = Math.Abs(mouseY - _pressedY);
            if (dx >= DragThreshold || dy >= DragThreshold)
                Phase = TabDragPhase.Dragging;
        }
    }

    public TabDragResult? HandleMouseUp(IReadOnlyList<Rectangle> bounds)
    {
        if (Phase != TabDragPhase.Dragging)
        {
            Phase = TabDragPhase.Idle;
            _pressedIndex = -1;
            return null;
        }
        int drop = FindDropTarget(bounds, _currentX);
        var result = new TabDragResult { FromIndex = _pressedIndex, ToIndex = drop };
        Phase = TabDragPhase.Idle;
        _pressedIndex = -1;
        return result.FromIndex == result.ToIndex ? null : result;
    }

    public void HandleEscape()
    {
        Phase = TabDragPhase.Idle;
        _pressedIndex = -1;
    }

    public void HandleMouseExit()
    {
        Phase = TabDragPhase.Idle;
        _pressedIndex = -1;
    }

    private static int FindDropTarget(IReadOnlyList<Rectangle> bounds, int mouseX)
    {
        for (int i = 0; i < bounds.Count; i++)
        {
            var b = bounds[i];
            int mid = b.X + b.Width / 2;
            if (mouseX < mid)
                return i;
        }
        return bounds.Count - 1;
    }
}
