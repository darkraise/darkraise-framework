namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// In-tree leaf that renders a vertical list of <see cref="MenuItem"/>s through the
/// shared <see cref="MenuRendering"/> drawing, so a <see cref="DropdownMenu"/> looks
/// and behaves like the native context menu. Hover highlights the row under the
/// cursor; clicking an enabled leaf item runs its command and raises
/// <see cref="Dismiss"/> so the owning popover closes.
/// </summary>
internal sealed class MenuItemsView : Control
{
    /// <summary>Top/bottom breathing room around the rows, clear of the popup's rounded corners.</summary>
    public const int VerticalPad = 4;

    private readonly IReadOnlyList<MenuItem> _items;
    private int _highlighted = -1;
    private int _pressed = -1;

    /// <summary>Invoked after an item activates so the owning popover can close.</summary>
    public Action? Dismiss { get; set; }

    public MenuItemsView(IReadOnlyList<MenuItem> items) => _items = items;

    public override Size MeasureOverride(Size available) =>
        new(MenuRendering.ContentWidth(_items, null), VerticalPad * 2 + MenuRendering.ItemsHeight(_items));

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
        MenuRendering.Paint(ctx, _items, Width, VerticalPad, _highlighted);

    protected internal override void OnMouseMove(int x, int y)
    {
        int idx = MenuRendering.IndexFromY(_items, y, VerticalPad);
        Cursor = idx >= 0 && _items[idx].IsEnabled ? CursorType.Hand : CursorType.Arrow;
        if (idx != _highlighted)
        {
            _highlighted = idx;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        if (_highlighted != -1)
        {
            _highlighted = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        if (button == MouseButton.Left)
            _pressed = MenuRendering.IndexFromY(_items, y, VerticalPad);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        if (button != MouseButton.Left)
            return;

        // Act only when the release lands on the same row the press started on
        // (standard click semantics) and the item is an enabled leaf.
        int idx = MenuRendering.IndexFromY(_items, y, VerticalPad);
        if (idx >= 0 && idx == _pressed)
        {
            var item = _items[idx];
            if (item.IsEnabled && !item.HasChildren)
            {
                if (item.Command is { } cmd && cmd.CanExecute(item.CommandParameter))
                    cmd.Execute(item.CommandParameter);
                Dismiss?.Invoke();
            }
        }
        _pressed = -1;
    }
}
