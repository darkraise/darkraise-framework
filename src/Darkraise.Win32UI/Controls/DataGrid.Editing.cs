namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Editing;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class DataGrid
{
    // ── Focus state (display row + column index; -1 = no focused cell) ──
    private int _focusRow = -1;
    private int _focusCol = -1;
    private bool _editing; // real session lands in a later task; declared here so this partial compiles

    private int RowCount => _itemsSource?.Count ?? 0;

    private bool HasAnyEditableColumn()
    {
        foreach (var c in Columns)
            if (c.Editable)
                return true;
        return false;
    }

    private void SetFocusedCell(int row, int col)
    {
        int rows = RowCount;
        if (rows == 0 || Columns.Count == 0)
        {
            _focusRow = _focusCol = -1;
            return;
        }

        _focusRow = Math.Clamp(row, 0, rows - 1);
        _focusCol = Math.Clamp(col, 0, Columns.Count - 1);
        SelectedIndex = SourceIndex(_focusRow);
        EnsureVisible(_focusRow);
        Invalidate();
    }

    private void MoveFocus(int dRow, int dCol)
    {
        if (_focusRow < 0)
            SetFocusedCell(0, 0);
        else
            SetFocusedCell(_focusRow + dRow, _focusCol + dCol);
    }

    /// <summary>
    /// The grid-local rectangle of a display cell, or null if out of range. <paramref name="content"/>
    /// is the painter's content area (origin already inset past the border).
    /// </summary>
    private Rectangle? CellRect(int displayRow, int col, Rectangle content)
    {
        if (_itemsSource is null || displayRow < 0 || displayRow >= RowCount || col < 0 || col >= Columns.Count)
            return null;

        int reserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
        int[] widths = CalculateColumnWidths(ContentWidth - reserve);
        int x = content.X;
        for (int c = 0; c < col; c++)
            x += widths[c];

        int y = content.Y + HeaderHeight + displayRow * RowHeight - _scroller.Offset;
        return new Rectangle(x, y, widths[col], RowHeight);
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);

        if (!_editing && _focusRow < 0)
            return;

        // Clip the focus outline / inline editor to the data area so it never bleeds under
        // the header band or past the bottom edge when a focused cell is partly scrolled.
        var state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y + HeaderHeight, contentArea.Width, contentArea.Height - HeaderHeight);

        if (_editing)
        {
            PaintEditor(ctx, contentArea); // the editor box subsumes the focus outline for the active cell
        }
        else if (CellRect(_focusRow, _focusCol, contentArea) is { } rect)
        {
            ctx.DrawRoundedRect(rect.X + 1, rect.Y + 1, rect.Width - 2, rect.Height - 2, 4f, Tokens.Primary.Base, 1.5f);
        }

        ctx.RestoreState(state);
    }

    // PaintEditor is implemented in a later task; this stub keeps the partial compiling.
    private void PaintEditor(IDrawingContext ctx, Rectangle contentArea) { }

    // ── Test seams ──
    internal (int Row, int Col)? FocusedCellForTest => _focusRow >= 0 ? (_focusRow, _focusCol) : null;

    internal void SetFocusedCellForTest(int row, int col) => SetFocusedCell(row, col);

    internal void MoveFocusForTest(int dRow, int dCol) => MoveFocus(dRow, dCol);

    internal void PaintForegroundForTest(IDrawingContext ctx, Rectangle area) => OnPaintForeground(ctx, area);
}
