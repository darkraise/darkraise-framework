namespace Darkraise.Win32UI.Controls;

// Mouse and keyboard: a choice button resolves its conflict and makes it current; a click on any row of a conflict
// makes that conflict current; the wheel and the arrow, page, Home and End keys scroll; N and P move to the next and
// previous conflict.
public sealed partial class MergeView
{
    private const int VkPrior = 0x21;
    private const int VkNext = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkUp = 0x26;
    private const int VkDown = 0x28;
    private const int VkN = 0x4E;
    private const int VkP = 0x50;

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || _resolution is null)
            return;
        var content = Content;
        // A header scrolled partly under the caption row keeps buttons there that the caption hides.
        if (y >= content.Y + _rowHeight)
        {
            foreach (var (region, conflict, choice, left, top, width) in _buttons)
            {
                if (x >= left && x < left + width && y >= top && y < top + MergeLayout.ButtonHeight)
                {
                    CurrentConflict = conflict;
                    Choose(region, choice);
                    return;
                }
            }
        }
        if (_scrollbar.BeginDrag(Track, x, y, _offset, ContentHeight - _rowHeight, RowsHeight) is int offset)
        {
            ScrollTo(offset);
            if (_scrollbar.IsDragging)
                CaptureMouse();
            return;
        }
        if (x < content.X || x >= content.X + content.Width || y >= content.Y + content.Height)
            return;
        var row = MergeLayout.RowAt(y - content.Y - _rowHeight, _offset, _rowHeight, _rows.Count);
        if (row >= 0 && _rows[row].Conflict >= 0)
            CurrentConflict = _rows[row].Conflict;
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_scrollbar.IsDragging)
        {
            ScrollTo(_scrollbar.DragTo(Track, x, y, ContentHeight - _rowHeight, RowsHeight));
            return;
        }
        if (Overflowing ? _scrollbar.UpdateHover(Track, x, y) : _scrollbar.ClearHover())
            Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;
        if (!_scrollbar.IsDragging)
            return;
        _scrollbar.EndDrag();
        ReleaseMouseCapture();
        Invalidate();
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        if (!_scrollbar.IsDragging)
            return;
        _scrollbar.EndDrag();
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_scrollbar.ClearHover())
            Invalidate();
    }

    // Three rows a notch.
    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        if (!Overflowing || e.Horizontal)
            return false;
        return ScrollTo(_offset - (int)MathF.Round(e.Delta / 120f * 3f * _rowHeight));
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (keyCode is VkN or VkP)
        {
            if (ConflictCount == 0)
                return false;
            CurrentConflict = keyCode == VkN ? _current + 1 : Math.Max(0, _current - 1);
            return true;
        }
        var page = Math.Max(_rowHeight, RowsHeight - _rowHeight);
        int? target = keyCode switch
        {
            VkUp => _offset - _rowHeight,
            VkDown => _offset + _rowHeight,
            VkPrior => _offset - page,
            VkNext => _offset + page,
            VkHome => 0,
            VkEnd => int.MaxValue / 2,
            _ => null,
        };
        if (target is not { } offset)
            return base.OnKeyDown(keyCode);
        ScrollTo(offset);
        return true;
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        Invalidate();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        Invalidate();
    }

    internal void MouseDownForTest(MouseButton button, int x, int y) => OnMouseDown(button, x, y);

    internal void MouseMoveForTest(int x, int y) => OnMouseMove(x, y);

    internal void MouseUpForTest(MouseButton button, int x, int y) => OnMouseUp(button, x, y);

    internal bool MouseWheelForTest(int delta, bool horizontal = false) =>
        OnMouseWheel(new MouseWheelInput(delta, horizontal, KeyModifiers.None, 0, 0));

    internal bool KeyDownForTest(int keyCode) => OnKeyDown(keyCode);

    private bool ScrollTo(int offset)
    {
        var clamped = MergeLayout.ClampOffset(offset, ContentHeight, Content.Height);
        if (clamped == _offset)
            return false;
        _offset = clamped;
        Invalidate();
        return true;
    }
}
