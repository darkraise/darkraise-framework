namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Graphics;

public partial class DataGrid
{
    private bool _showSelectionColumn;
    private bool _showSelectAllHeader = true;
    private int _selectionColumnWidth;

    // The checkbox column's own checked set (G9) — bulk-action selection, fully independent of row
    // selection (_selectedRows). Source row indices, mirroring the other selection sets.
    private readonly HashSet<int> _checkedRows = [];

    /// <summary>
    /// Adds a built-in leftmost checkbox column driving its own checked set: per-row checkboxes plus a
    /// three-state select-all header, for bulk-action selection (data.md: "use the checkbox column for
    /// multi-row actions; don't hijack row selection to mean checked"). Fully independent of row
    /// selection — a checkbox click toggles ONLY <see cref="CheckedItems"/> / <see cref="IsChecked"/>
    /// and never touches <see cref="SelectedRows"/>, while a row click still drives normal selection
    /// and its SelectionFill/focus outline (unaffected by the column). Enabling forces
    /// <see cref="SelectionMode"/> to Multiple and <see cref="SelectionUnit"/> to Row for a coherent
    /// row-click UX alongside the checkboxes; both setters reject other values while the column is
    /// active. Read the checked state through <see cref="CheckedItems"/> / <see cref="IsChecked"/> /
    /// <see cref="CheckedChanged"/>. Distinct from a bound-bool editor column.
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
                // Row-based multiple selection keeps the row-click UX coherent alongside the bulk-action
                // checkboxes; SelectionMode/SelectionUnit reject other values while the column is active.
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

    /// <summary>Fixed width of the selection column in pixels. Default <see cref="Theming.ThemeTokens.Cell"/> (32px, data.md).</summary>
    public int SelectionColumnWidth
    {
        get => _selectionColumnWidth > 0 ? _selectionColumnWidth : Tokens.Cell;
        set
        {
            if (SelectionColumnWidth == value)
                return;
            _selectionColumnWidth = value;
            EnsureSelectionColumn();
            Invalidate();
        }
    }

    internal bool AllRowsChecked => RowCount > 0 && _checkedRows.Count == RowCount;
    internal bool NoRowsChecked => _checkedRows.Count == 0;

    /// <summary>The bound items whose checkbox is checked — bulk-action selection, independent of <see cref="SelectedItems"/>.</summary>
    public IReadOnlyList<object> CheckedItems =>
        _itemsSource is null
            ? []
            : _checkedRows
                .Order()
                .Where(i => i >= 0 && i < _itemsSource.Count && _itemsSource[i] is not null)
                .Select(i => _itemsSource[i]!)
                .ToList();

    /// <summary>Whether the row at the given SOURCE index is checked.</summary>
    public bool IsChecked(int sourceRow) => _checkedRows.Contains(sourceRow);

    /// <summary>Raised whenever the checked set changes (a checkbox toggle or the select-all header), with the new <see cref="CheckedItems"/>.</summary>
    public event Action<IReadOnlyList<object>>? CheckedChanged;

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
                        Width = SelectionColumnWidth,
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
                Columns[0].Width = SelectionColumnWidth;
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

    /// <summary>Adds or removes <paramref name="sourceRow"/> from the checked set (bulk-action selection, independent of row selection).</summary>
    internal void ToggleRowCheck(int sourceRow)
    {
        if (!_checkedRows.Remove(sourceRow))
            _checkedRows.Add(sourceRow);
        Invalidate();
        CheckedChanged?.Invoke(CheckedItems);
    }

    /// <summary>Checks every row, or clears the checked set when all rows are already checked.</summary>
    internal void ToggleCheckAll()
    {
        bool wasAll = AllRowsChecked;
        _checkedRows.Clear();
        if (!wasAll)
            for (int i = 0; i < RowCount; i++)
                _checkedRows.Add(i);
        Invalidate();
        CheckedChanged?.Invoke(CheckedItems);
    }

    /// <summary>
    /// Replaces the checked set with <paramref name="sourceRows"/> (SOURCE indices; rows outside the source are ignored)
    /// and raises <see cref="CheckedChanged"/> when the set changed. For a consumer that ticks rows from code: a keyboard
    /// select-all, or ticks kept across a refreshed <see cref="ItemsSource"/>.
    /// </summary>
    public void SetChecked(IEnumerable<int> sourceRows)
    {
        ArgumentNullException.ThrowIfNull(sourceRows);
        var next = sourceRows.Where(i => i >= 0 && i < RowCount).ToHashSet();
        if (next.SetEquals(_checkedRows))
            return;
        _checkedRows.Clear();
        _checkedRows.UnionWith(next);
        Invalidate();
        CheckedChanged?.Invoke(CheckedItems);
    }

    /// <summary>Clears the checked set; raises <see cref="CheckedChanged"/> when anything was checked.</summary>
    public void ClearChecked() => SetChecked([]);

    /// <summary>Draws the per-row selection checkbox, centered in the cell, reflecting the row's checked state.</summary>
    internal void PaintSelectionCell(IDrawingContext ctx, int sourceRow, int cellX, int rowY, int cellWidth, bool rowHovered)
    {
        int gx = cellX + (cellWidth - CheckboxGlyphSize) / 2;
        int gy = rowY + (RowHeight - CheckboxGlyphSize) / 2;
        CheckGlyphPainter.Paint(ctx, gx, gy, CheckboxGlyphSize, IsChecked(sourceRow), false, Tokens, Enabled, rowHovered);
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
            AllRowsChecked,
            !NoRowsChecked && !AllRowsChecked,
            Tokens,
            Enabled,
            false
        );
    }

    internal bool RouteKeyDownForTest(int keyCode, bool ctrl = false, bool shift = false) => HandleKeyDown(keyCode, ctrl, shift);

    internal int HeaderFocusColForTest => _headerFocusCol;
}
