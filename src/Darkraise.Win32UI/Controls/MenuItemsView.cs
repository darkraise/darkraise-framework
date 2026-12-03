namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// In-tree leaf that renders a vertical list of <see cref="MenuItem"/>s through the
/// shared <see cref="MenuRendering"/> drawing, so a <see cref="DropdownMenu"/> looks
/// and behaves like the native context menu. Hover highlights the row under the
/// cursor; clicking an enabled leaf item runs its command and raises
/// <see cref="Dismiss"/> so the owning popover closes.
/// </summary>
/// <remarks>
/// When the list is longer than <see cref="MaxVisibleItems"/> rows it caps its measured
/// height and scrolls internally: the mouse wheel (routed by the owning <see cref="Popover"/>
/// through <see cref="IScrollable"/>), a drag on the themed scrollbar, and a smooth offset
/// drive it, and only the visible rows are painted — so a 5,000-item menu stays responsive.
/// </remarks>
internal sealed class MenuItemsView
    : Control,
        IScrollable,
        IFrameTickable,
        IMenuKeyboardTarget,
        Automation.Providers.IAutomationFragmentSource
{
    /// <summary>Top/bottom breathing room around the rows, clear of the popup's rounded corners.</summary>
    public const int VerticalPad = 4;

    private readonly IReadOnlyList<MenuItem> _items;
    private int _highlighted = -1;

    // Task 4.5c made _highlighted serve BOTH mouse hover AND keyboard navigation (the shared
    // highlight). This records who last set it so a mouse-leave / gap-hover drops a MOUSE-driven
    // highlight — a stale row glued under a stationary cursor — without wiping a keyboard selection
    // the user arrowed to. Mirrors MenuPopup's Task 4.6 guard for surface parity.
    private enum HighlightSource
    {
        None,
        Mouse,
        Keyboard,
    }

    private HighlightSource _highlightSource = HighlightSource.None;
    private int _pressed = -1;
    private readonly MenuTypeAhead _typeAhead = new();

    private readonly SmoothScroller _scroller = new();
    private readonly ScrollbarPainter _scrollbar = new();
    private Rectangle _scrollbarTrack;
    private bool _suppressClick;

    /// <summary>Maximum rows shown before the menu caps its height and scrolls. Default 10.</summary>
    public int MaxVisibleItems { get; set; } = 10;

    /// <summary>Invoked after an item activates so the owning popover can close.</summary>
    public Action? Dismiss { get; set; }

    public MenuItemsView(IReadOnlyList<MenuItem> items) => _items = items;

    internal int ScrollOffsetForTest => _scroller.Offset;
    internal bool IsScrollAnimatingForTest => _scroller.IsAnimating;
    internal int HighlightedIndexForTest => _highlighted;

    private static int ItemHeight => System.Math.Max(1, Tokens.ControlHeight);

    /// <summary>Full pixel height of every row plus the top/bottom breathing room.</summary>
    private int ContentHeight => VerticalPad * 2 + MenuRendering.ItemsHeight(_items);

    /// <summary>Pixel height of the viewport (capped to <see cref="MaxVisibleItems"/> rows).</summary>
    private int CapHeight => VerticalPad * 2 + MaxVisibleItems * ItemHeight;

    /// <summary>Scrollable distance — 0 when the whole menu fits.</summary>
    private int MaxScroll => System.Math.Max(0, ContentHeight - Height);

    public override Size MeasureOverride(Size available)
    {
        int contentH = ContentHeight;
        int viewportH = System.Math.Min(contentH, CapHeight);
        int reserve = contentH > viewportH ? ScrollbarPainter.StripWidth : 0;
        return new Size(MenuRendering.ContentWidth(_items, null) + reserve, viewportH);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        _scroller.ClampTo(MaxScroll);
        int reserve = MaxScroll > 0 ? ScrollbarPainter.StripWidth : 0;

        var state = ctx.SaveState();
        ctx.SetClip(0, 0, Width, Height);
        // Window the rows to the viewport so a huge menu only draws what's visible.
        MenuRendering.Paint(
            ctx,
            _items,
            Width - reserve,
            VerticalPad - _scroller.Offset,
            _highlighted,
            HostSurface,
            clipTop: 0,
            clipBottom: Height
        );

        if (MaxScroll > 0)
        {
            _scrollbarTrack = new Rectangle(Width - ScrollbarPainter.StripWidth, 0, ScrollbarPainter.StripWidth, Height);
            _scrollbar.Paint(ctx, _scrollbarTrack, _scroller.Offset, ContentHeight, Height, Tokens);
            if (_scrollbar.IsAnimating || _scroller.IsAnimating)
                Invalidate();
        }
        ctx.RestoreState(state);
    }

    /// <summary>Row index at local <paramref name="y"/>, honoring the current scroll offset.</summary>
    private int IndexAt(int y) => MenuRendering.IndexFromY(_items, y + _scroller.Offset, VerticalPad);

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (horizontal || MaxScroll <= 0 || _scrollbar.IsDragging)
            return false;
        // Scaled in floating point, not integer-divided: a sub-detent delta (every precision
        // touchpad sends them) would floor to a zero-pixel step, and a zero step makes HandleScroll
        // report the wheel unconsumed, so the Window routes past this control instead of scrolling it.
        int amount = (int)((double)delta / NativeConstants.WHEEL_DELTA * ItemHeight * 3); // three rows per detent
        if (!_scroller.ScrollByPixels(amount, MaxScroll))
            return false;
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        Invalidate();
        return true;
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool animating = _scroller.Tick(deltaMs, MaxScroll);
        Invalidate();
        if (!animating)
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        if (_scrollbar.IsDragging)
        {
            _scroller.SnapTo(System.Math.Clamp(_scrollbar.DragTo(_scrollbarTrack, x, y, ContentHeight, Height), 0, MaxScroll));
            Invalidate();
            return;
        }

        bool hoverChanged = MaxScroll > 0 ? _scrollbar.UpdateHover(_scrollbarTrack, x, y) : _scrollbar.ClearHover();
        if (hoverChanged)
            Invalidate();
        if (_scrollbar.IsHovered)
        {
            Cursor = CursorType.Arrow;
            return;
        }

        int idx = IndexAt(y);
        Cursor = idx >= 0 && _items[idx].IsEnabled ? CursorType.Hand : CursorType.Arrow;
        if (idx >= 0)
        {
            _highlightSource = HighlightSource.Mouse;
            if (idx != _highlighted)
            {
                _highlighted = idx;
                Invalidate();
            }
        }
        else if (_highlightSource == HighlightSource.Mouse && _highlighted != -1)
        {
            // Cursor drifted into a gap between rows: drop only a mouse-set highlight, leave a
            // keyboard selection intact so arrow-then-jiggle doesn't lose it.
            _highlighted = -1;
            _highlightSource = HighlightSource.None;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        if (_scrollbar.ClearHover())
            Invalidate();
        if (_highlightSource == HighlightSource.Mouse && _highlighted != -1)
        {
            // Only a mouse-set highlight follows the pointer off the list; a keyboard selection
            // (Task 4.5c) survives so a subsequent Enter still has a row to activate.
            _highlighted = -1;
            _highlightSource = HighlightSource.None;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        _suppressClick = false;
        if (button != MouseButton.Left)
            return;

        if (_scrollbar.BeginDrag(_scrollbarTrack, x, y, _scroller.Offset, ContentHeight, Height) is int offset)
        {
            _scroller.SnapTo(System.Math.Clamp(offset, 0, MaxScroll));
            _suppressClick = true;
            if (_scrollbar.IsDragging) // stepper clicks don't drag — capturing would leak
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            Invalidate();
            return;
        }

        _pressed = IndexAt(y);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;

        if (_scrollbar.IsDragging)
        {
            _scrollbar.EndDrag();
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            Invalidate();
            return;
        }

        if (_suppressClick)
        {
            _suppressClick = false;
            _pressed = -1;
            return;
        }

        // Act only when the release lands on the same row the press started on
        // (standard click semantics) and the item is an enabled leaf.
        int idx = IndexAt(y);
        if (idx >= 0 && idx == _pressed)
        {
            var item = _items[idx];
            if (item.IsEnabled && !item.HasChildren)
            {
                ActivateLeaf(item);
            }
        }
        _pressed = -1;
    }

    internal override Automation.Providers.ControlElementProvider CreateAutomationProvider() =>
        new Automation.Providers.TypedElementProvider(this, Automation.Providers.UiaProviderIds.MenuControlType);

    IReadOnlyList<Automation.Providers.AutomationFragment> Automation.Providers.IAutomationFragmentSource.GetAutomationFragments() =>
        MenuRendering.AutomationFragments(
            _items,
            i => new Rectangle(0, MenuRendering.ItemTop(_items, i, VerticalPad) - _scroller.Offset, Width, ItemHeight),
            i => ActivateLeaf(_items[i])
        );

    // Dismiss first, then execute — see MenuPopup.ActivateLeaf.
    private void ActivateLeaf(MenuItem item)
    {
        var command = item.Command;
        var parameter = item.CommandParameter;
        Dismiss?.Invoke();
        if (command is not null && command.CanExecute(parameter))
            command.Execute(parameter);
    }

    // ── Keyboard navigation (forwarded from the owning Popover via IMenuKeyboardTarget; Task 4.5c) ──

    private bool IsNavigable(int i) => !_items[i].IsSeparator && _items[i].IsEnabled;

    bool IMenuKeyboardTarget.HandleNavigationKey(int keyCode)
    {
        switch (keyCode)
        {
            case VirtualKeys.Down:
                return MoveHighlight(1);
            case VirtualKeys.Up:
                return MoveHighlight(-1);
            case VirtualKeys.Home:
                return CommitHighlight(RovingIndex.First(_items.Count, IsNavigable));
            case VirtualKeys.End:
                return CommitHighlight(RovingIndex.Last(_items.Count, IsNavigable));
            case VirtualKeys.Left:
            case VirtualKeys.Right:
                return true; // DropdownMenu has no submenus — Right/Left are consumed no-ops
            case VirtualKeys.Return:
            case VirtualKeys.Space:
                ActivateHighlighted();
                return true;
            case VirtualKeys.Tab:
                Dismiss?.Invoke();
                return false; // closed; let the router's Tab traversal advance focus onward
        }
        return false;
    }

    bool IMenuKeyboardTarget.HandleNavigationChar(char c)
    {
        int idx = _typeAhead.Append(c, _items.Count, _highlighted, i => _items[i].Text, IsNavigable);
        if (idx >= 0)
            CommitHighlight(idx);
        return true; // an open menu swallows typed characters
    }

    private bool MoveHighlight(int delta) =>
        CommitHighlight(
            _highlighted < 0
                ? (delta > 0 ? RovingIndex.First(_items.Count, IsNavigable) : RovingIndex.Last(_items.Count, IsNavigable))
                : RovingIndex.Move(_items.Count, _highlighted, delta, wrap: true, IsNavigable)
        );

    private bool CommitHighlight(int idx)
    {
        if (idx >= 0) // -1 (nothing enabled) leaves the highlight where it is
        {
            _highlighted = idx;
            _highlightSource = HighlightSource.Keyboard;
            ScrollHighlightIntoView();
            Invalidate();
        }
        return true;
    }

    private void ActivateHighlighted()
    {
        if (_highlighted < 0 || _highlighted >= _items.Count)
            return;
        var item = _items[_highlighted];
        if (item.IsEnabled && !item.HasChildren)
        {
            ActivateLeaf(item);
        }
    }

    /// <summary>Snap a keyboard-moved highlight into the viewport when the list is capped/scrolling.
    /// Keyboard jumps land instantly (overlays.md:394), so this uses <see cref="SmoothScroller.SnapTo"/>,
    /// not an animated scroll.</summary>
    private void ScrollHighlightIntoView()
    {
        if (_highlighted < 0 || MaxScroll <= 0)
            return;
        int rowTop = MenuRendering.ItemTop(_items, _highlighted, VerticalPad);
        int rowBottom = rowTop + ItemHeight;
        int offset = _scroller.Offset;
        if (rowTop < offset)
            _scroller.SnapTo(System.Math.Clamp(rowTop - VerticalPad, 0, MaxScroll));
        else if (rowBottom > offset + Height)
            _scroller.SnapTo(System.Math.Clamp(rowBottom - Height, 0, MaxScroll));
    }
}
