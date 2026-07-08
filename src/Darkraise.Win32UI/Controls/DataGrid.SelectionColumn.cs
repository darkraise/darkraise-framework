namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using Darkraise.Win32UI.Graphics;

public partial class DataGrid
{
    private bool _showSelectionColumn;
    private bool _showSelectAllHeader = true;
    private int _selectionColumnWidth = 44;

    /// <summary>
    /// Adds a built-in leftmost checkbox column for row selection: per-row checkboxes plus a three-state
    /// select-all header. Enabling forces <see cref="SelectionMode"/> to Multiple and <see cref="SelectionUnit"/>
    /// to Row (the feature is row-selection only), and suppresses the full-row highlight, so the checkbox is
    /// the sole indicator. Read the result through <see cref="SelectedRows"/> / <see cref="SelectedItems"/> /
    /// <see cref="SelectionChanged"/>. Distinct from a bound-bool editor column.
    /// </summary>
    public bool ShowSelectionColumn
    {
        get => _showSelectionColumn;
        set
        {
            if (_showSelectionColumn == value)
                return;
            _showSelectionColumn = value;
            if (value)
            {
                // The checkboxes reflect row selection (IsRowSelected requires SelectionUnit == Row); pinning
                // both here keeps the feature self-consistent and the marker's column-index state coherent.
                SelectionMode = DataGridSelectionMode.Multiple;
                SelectionUnit = DataGridSelectionUnit.Row;
            }
            EnsureSelectionColumn();
            Invalidate();
        }
    }

    /// <summary>Whether the selection column's header shows the three-state select-all checkbox. Default true.</summary>
    public bool ShowSelectAllHeader
    {
        get => _showSelectAllHeader;
        set
        {
            if (_showSelectAllHeader == value)
                return;
            _showSelectAllHeader = value;
            Invalidate();
        }
    }

    /// <summary>Fixed width of the selection column in pixels. Default 44.</summary>
    public int SelectionColumnWidth
    {
        get => _selectionColumnWidth;
        set
        {
            if (_selectionColumnWidth == value)
                return;
            _selectionColumnWidth = value;
            EnsureSelectionColumn();
            Invalidate();
        }
    }

    /// <summary>The row highlight is suppressed while the selection column owns the indicator role.</summary>
    internal bool EffectiveShowSelectionHighlight => ShowSelectionHighlight && !_showSelectionColumn;

    internal bool AllRowsSelected => RowCount > 0 && SelectedRows.Count == RowCount;
    internal bool NoRowsSelected => SelectedRows.Count == 0;

    /// <summary>
    /// Reconciles the grid-managed selection column into <c>Columns[0]</c>. Idempotent and safe to call
    /// from any entry point, so property/builder/column-mutation order never matters: it inserts the
    /// marker when enabled, moves a stray marker back to index 0, syncs its width, and removes it when
    /// disabled.
    /// </summary>
    private void EnsureSelectionColumn()
    {
        int existing = -1;
        for (int i = 0; i < Columns.Count; i++)
            if (Columns[i].IsSelectionColumn)
            {
                existing = i;
                break;
            }

        if (_showSelectionColumn)
        {
            if (existing < 0)
            {
                Columns.Insert(
                    0,
                    new DataGridColumn
                    {
                        Header = "",
                        Width = _selectionColumnWidth,
                        Sortable = false,
                        Alignment = DataGridColumnAlignment.Center,
                        IsSelectionColumn = true,
                    }
                );
                OnColumnInsertedAt(0);
            }
            else
            {
                if (existing != 0)
                {
                    var marker = Columns[existing];
                    Columns.RemoveAt(existing);
                    Columns.Insert(0, marker);
                    OnColumnRemovedAt(existing);
                    OnColumnInsertedAt(0);
                }
                Columns[0].Width = _selectionColumnWidth;
            }
        }
        else if (existing >= 0)
        {
            Columns.RemoveAt(existing);
            OnColumnRemovedAt(existing);
        }
    }

    // Keep the grid's column-index state (sort column, focused column) pointing at the same logical
    // columns when the marker column is inserted/removed and shifts everything after it.
    private void OnColumnInsertedAt(int index)
    {
        if (_sortColumn >= index)
            _sortColumn++;
        if (_focusCol >= index)
            _focusCol++;
    }

    private void OnColumnRemovedAt(int index)
    {
        if (_sortColumn == index)
            _sortColumn = -1;
        else if (_sortColumn > index)
            _sortColumn--;
        if (_focusCol == index)
            _focusCol = -1;
        else if (_focusCol > index)
            _focusCol--;
    }

    /// <summary>Adds or removes <paramref name="sourceRow"/> from the current selection (multi-select).</summary>
    internal void ToggleRowSelection(int sourceRow)
    {
        var sel = new List<int>(SelectedRows);
        if (!sel.Remove(sourceRow))
            sel.Add(sourceRow);
        SelectRows(sel.ToArray());
    }

    /// <summary>Selects every row, or clears the selection when all rows are already selected.</summary>
    internal void ToggleSelectAll()
    {
        if (AllRowsSelected)
        {
            SelectRows();
            return;
        }
        var all = new int[RowCount];
        for (int i = 0; i < all.Length; i++)
            all[i] = i;
        SelectRows(all);
    }

    /// <summary>Draws the per-row selection checkbox, centered in the cell, reflecting the row's selection.</summary>
    internal void PaintSelectionCell(IDrawingContext ctx, int sourceRow, int cellX, int rowY, int cellWidth, bool rowHovered)
    {
        int gx = cellX + (cellWidth - CheckboxGlyphSize) / 2;
        int gy = rowY + (RowHeight - CheckboxGlyphSize) / 2;
        CheckGlyphPainter.Paint(ctx, gx, gy, CheckboxGlyphSize, IsRowSelected(sourceRow), false, Tokens, Enabled, rowHovered);
    }

    /// <summary>
    /// Draws the three-state select-all header checkbox (none = unchecked, some = indeterminate, all =
    /// checked), or nothing when <see cref="ShowSelectAllHeader"/> is false.
    /// </summary>
    internal void PaintSelectAllHeader(IDrawingContext ctx, int cellX, int originY, int cellWidth)
    {
        if (!_showSelectAllHeader)
            return;
        int gx = cellX + (cellWidth - CheckboxGlyphSize) / 2;
        int gy = originY + (HeaderHeight - CheckboxGlyphSize) / 2;
        CheckGlyphPainter.Paint(
            ctx,
            gx,
            gy,
            CheckboxGlyphSize,
            AllRowsSelected,
            !NoRowsSelected && !AllRowsSelected,
            Tokens,
            Enabled,
            false
        );
    }

    internal void RouteKeyDownForTest(int keyCode) => OnKeyDown(keyCode);
}
