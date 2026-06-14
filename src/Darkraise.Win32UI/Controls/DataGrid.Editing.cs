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
    private bool _editing;

    // ── Double-click detection ──
    private long _lastClickTick;
    private int _lastClickRow = -1;
    private int _lastClickCol = -1;
    private const long DoubleClickMs = 400;

    // ── Active editing cell ──
    private int _editRow = -1;
    private int _editCol = -1;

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

    private void PaintEditor(IDrawingContext ctx, Rectangle contentArea) { }

    // ── Begin-edit entry points ──

    /// <summary>
    /// Requests editing of a display cell. Read-only cells are ignored. The actual editor
    /// surface is created per <see cref="DataGridColumn.Editor"/>.
    /// </summary>
    private void BeginEdit(int displayRow, int col)
    {
        if (displayRow < 0 || displayRow >= RowCount || col < 0 || col >= Columns.Count)
            return;
        var column = Columns[col];
        if (!column.Editable)
            return;

        SetFocusedCell(displayRow, col);
        if (_editing)
            return;

        _editRow = displayRow;
        _editCol = col;
        BeginEditForKind(column);
    }

    private void BeginEditForKind(DataGridColumn column)
    {
        switch (column.Editor)
        {
            case EditorKind.Text:
                BeginTextEdit(column);
                break;
            default:
                // No inline editor wired yet for this kind; leave the cell focused.
                break;
        }
    }

    /// <summary>Managed double-click detection (WM_LBUTTONDBLCLK is not routed to this control).</summary>
    private void HandleCellMouseDown(int displayRow, int col)
    {
        long now = Environment.TickCount64;
        bool isDouble = displayRow == _lastClickRow && col == _lastClickCol && now - _lastClickTick <= DoubleClickMs;

        _lastClickTick = now;
        _lastClickRow = displayRow;
        _lastClickCol = col;

        if (isDouble)
            BeginEdit(displayRow, col);
        else
            SetFocusedCell(displayRow, col);
    }

    private void BeginTextEdit(DataGridColumn column)
    {
        _editing = true;
    }

    protected internal override bool WantsTabKey => _editing || _focusRow >= 0;

    private void HandleEditingKey(int keyCode) { }

    private void TabToNextEditable(bool forward) { }

    // ── Test seams ──
    internal (int Row, int Col)? FocusedCellForTest => _focusRow >= 0 ? (_focusRow, _focusCol) : null;

    internal void SetFocusedCellForTest(int row, int col) => SetFocusedCell(row, col);

    internal void MoveFocusForTest(int dRow, int dCol) => MoveFocus(dRow, dCol);

    internal void PaintForegroundForTest(IDrawingContext ctx, Rectangle area) => OnPaintForeground(ctx, area);

    internal bool IsEditingForTest => _editing;

    internal (int Row, int Col)? EditingCellForTest => _editing ? (_editRow, _editCol) : null;

    internal void PressKeyForTest(int vk) => OnKeyDown(vk);

    internal bool WantsTabKeyForTest => WantsTabKey;

    internal void DoubleClickForTest(int displayRow, int col)
    {
        // Two clicks on the same cell within the threshold.
        HandleCellMouseDown(displayRow, col);
        HandleCellMouseDown(displayRow, col);
    }
}
