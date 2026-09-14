namespace Darkraise.Win32UI.Controls.Tabs.Input;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;

internal enum TabDragPhase
{
    Idle,
    Pressed,
    Dragging,
}

internal readonly struct TabDragResult
{
    public int FromIndex { get; init; }
    public int ToIndex { get; init; }
}

internal sealed class TabDragController
{
    private readonly bool _enabled;
    private bool _isVertical;
    private int _pressedIndex = -1;
    private int _pressedX;
    private int _pressedY;
    private int _currentX;
    private int _currentY;
    private Rectangle[]? _originalBounds;

    public TabDragPhase Phase { get; private set; } = TabDragPhase.Idle;

    public TabDragController(bool enabled)
    {
        _enabled = enabled;
    }

    public TabDragState? BuildDragState(IReadOnlyList<Rectangle> bounds)
    {
        if (Phase != TabDragPhase.Dragging)
            return null;
        return new TabDragState
        {
            DraggedIndex = _pressedIndex,
            DropTargetIndex = FinalSlot(bounds),
            DragGhostOffsetX = _currentX - _pressedX,
            DragGhostOffsetY = _currentY - _pressedY,
        };
    }

    public void HandleMouseDown(int tabIndex, int mouseX, int mouseY, IReadOnlyList<Rectangle> bounds, bool isVertical = false)
    {
        if (!_enabled || tabIndex < 0 || tabIndex >= bounds.Count)
            return;
        _isVertical = isVertical;
        _pressedIndex = tabIndex;
        _pressedX = mouseX;
        _pressedY = mouseY;
        _currentX = mouseX;
        _currentY = mouseY;
        _originalBounds = bounds.ToArray();
        Phase = TabDragPhase.Pressed;
    }

    public void HandleMouseMove(int mouseX, int mouseY, IReadOnlyList<Rectangle> bounds)
    {
        if (Phase == TabDragPhase.Idle)
            return;
        _currentX = mouseX;
        _currentY = mouseY;

        if (Phase == TabDragPhase.Pressed && SystemDragThreshold.Exceeds(mouseX - _pressedX, mouseY - _pressedY))
        {
            _originalBounds ??= bounds.ToArray();
            Phase = TabDragPhase.Dragging;
        }
    }

    public TabDragResult? HandleMouseUp(IReadOnlyList<Rectangle> bounds)
    {
        if (Phase != TabDragPhase.Dragging)
        {
            Phase = TabDragPhase.Idle;
            _pressedIndex = -1;
            _originalBounds = null;
            return null;
        }
        var result = new TabDragResult { FromIndex = _pressedIndex, ToIndex = FinalSlot(bounds) };
        Phase = TabDragPhase.Idle;
        _pressedIndex = -1;
        _originalBounds = null;
        return result.FromIndex == result.ToIndex ? null : result;
    }

    public void HandleEscape()
    {
        Phase = TabDragPhase.Idle;
        _pressedIndex = -1;
        _originalBounds = null;
    }

    public void HandleMouseExit()
    {
        Phase = TabDragPhase.Idle;
        _pressedIndex = -1;
        _originalBounds = null;
    }

    // The index the dragged tab ends up at once the collection Move runs. The preview and the release
    // both read this, so what is drawn during the drag is where the tab lands.
    private int FinalSlot(IReadOnlyList<Rectangle> bounds)
    {
        var baseBounds = _originalBounds ?? bounds;
        int mouseAlong = _isVertical ? _currentY : _currentX;
        int drop = FindDropTarget(baseBounds, mouseAlong, _isVertical);
        // FindDropTarget indexes the pre-removal bounds (the dragged tab is still present). Collection
        // Move is remove-then-insert at an absolute index, so a rightward drag (from < to) must shift
        // the insert index left by one to land in the intended slot.
        if (drop > _pressedIndex)
            drop--;
        return drop;
    }

    private static int FindDropTarget(IReadOnlyList<Rectangle> bounds, int mouseAlong, bool isVertical)
    {
        for (int i = 0; i < bounds.Count; i++)
        {
            var b = bounds[i];
            int pos = isVertical ? b.Y : b.X;
            int size = isVertical ? b.Height : b.Width;
            if (mouseAlong < pos + size / 2)
                return i;
        }
        return bounds.Count; // past every tab centre → insert after the last tab
    }
}
