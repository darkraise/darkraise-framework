namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Lookups and feedback for a grid that takes drops from a <see cref="Input.DragSession"/>. The grid does not
/// implement <see cref="Input.IDropTarget"/> itself: a consumer subclasses it (or wraps it in a container) and
/// implements the interface there, using <see cref="RowIndexAt"/> to find the item under the pointer and
/// <see cref="DropHighlightIndex"/> to outline its row.
/// </summary>
public partial class DataGrid
{
    private int _dropHighlightIndex = -1;

    /// <summary>
    /// The <see cref="ItemsSource"/> index of the item whose row holds (<paramref name="x"/>, <paramref name="y"/>)
    /// in the grid's own coordinates, after sorting; -1 over the header, the scrollbar, outside the grid or below the
    /// last row.
    /// </summary>
    public int RowIndexAt(int x, int y)
    {
        int border = BorderWidth;
        if (
            _itemsSource is null
            || x < 0
            || x >= Width - border
            || InScrollbarStrip(x)
            || y < border + HeaderHeight
            || y >= Height - border
        )
            return -1;
        int row = RowFromY(y, border);
        return row >= 0 && row < _itemsSource.Count ? SourceIndex(row) : -1;
    }

    /// <summary>
    /// The <see cref="ItemsSource"/> index of a row outlined as the target of a drop, or -1 for none. Set it from
    /// <see cref="Input.IDropTarget.OnDragOver"/> and clear it on leave and drop.
    /// </summary>
    public int DropHighlightIndex
    {
        get => _dropHighlightIndex;
        set
        {
            value = Math.Max(-1, value);
            if (_dropHighlightIndex == value)
                return;
            _dropHighlightIndex = value;
            Invalidate();
        }
    }

    private void DrawDropHighlight(
        IDrawingContext ctx,
        int originX,
        int dataAreaTop,
        int totalWidth,
        int firstVisible,
        int lastVisible
    )
    {
        for (int i = firstVisible; i <= lastVisible && i < (_itemsSource?.Count ?? 0); i++)
        {
            if (SourceIndex(i) != _dropHighlightIndex)
                continue;
            int rowY = dataAreaTop + i * RowHeight - _scroller.Offset;
            ctx.DrawRoundedRect(
                originX + 1f,
                rowY + 1f,
                totalWidth - 2f,
                RowHeight - 2f,
                Tokens.RadiusSm,
                Tokens.Primary.Base,
                2f
            );
            return;
        }
    }
}
