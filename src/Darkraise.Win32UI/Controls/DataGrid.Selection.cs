namespace Darkraise.Win32UI.Controls;

using System.Linq;
using Darkraise.Win32UI.Graphics;

/// <summary>Whether the grid allows one selected unit at a time or several.</summary>
public enum DataGridSelectionMode
{
    /// <summary>One unit selected at a time.</summary>
    One,
    Multiple,
}

/// <summary>What a click selects: the whole row, a single cell, or the whole column.</summary>
public enum DataGridSelectionUnit
{
    Row,
    Cell,
    Column,
}

public partial class DataGrid
{
    // Selection sets. Rows/cells store SOURCE indices (sort-stable); cells are (sourceRow, column).
    private readonly HashSet<int> _selectedRows = [];
    private readonly HashSet<(int Row, int Col)> _selectedCells = [];
    private readonly HashSet<int> _selectedColumns = [];

    // Shift-range anchor (display row + column; reset on a non-shift click).
    private int _anchorDisplayRow = -1;
    private int _anchorCol = -1;

    private DataGridSelectionMode _selectionMode = DataGridSelectionMode.One;
    private DataGridSelectionUnit _selectionUnit = DataGridSelectionUnit.Row;

    /// <summary>
    /// One selected unit at a time, or several. While <see cref="ShowSelectionColumn"/> is active the
    /// checkbox column requires row-based multiple selection to keep the surrounding row-click UX
    /// coherent (G9), so this setter rejects (no-ops) any value other than Multiple until the column
    /// is turned off again.
    /// </summary>
    public DataGridSelectionMode SelectionMode
    {
        get => _selectionMode;
        set
        {
            if (_showSelectionColumn && value != DataGridSelectionMode.Multiple)
                return;
            _selectionMode = value;
        }
    }

    /// <summary>
    /// What a click selects. While <see cref="ShowSelectionColumn"/> is active this setter rejects
    /// (no-ops) any value other than Row, for the same reason as <see cref="SelectionMode"/>.
    /// </summary>
    public DataGridSelectionUnit SelectionUnit
    {
        get => _selectionUnit;
        set
        {
            if (_showSelectionColumn && value != DataGridSelectionUnit.Row)
                return;
            _selectionUnit = value;
        }
    }

    /// <summary>When true (default), every other data row paints a subtle striped background.</summary>
    public bool AlternativeMode { get; set; } = true;

    private bool _showSelectionHighlight = true;
    private bool _showSelectionBorder = true;

    /// <summary>
    /// When true (default), selected rows/cells/columns paint their selection fill and outline. Set to
    /// <c>false</c> to keep selection state and events fully working but render no highlight — useful
    /// when selection is shown another way (e.g. a select-all header checkbox driving per-row
    /// checkboxes) and a full-row highlight would be redundant. Hover and striped backgrounds are
    /// unaffected.
    /// </summary>
    public bool ShowSelectionHighlight
    {
        get => _showSelectionHighlight;
        set
        {
            if (_showSelectionHighlight == value)
                return;
            _showSelectionHighlight = value;
            Invalidate();
        }
    }

    /// <summary>
    /// When true (default), the focused row/cell/column displays a 1px BorderFocus outline. Set to
    /// <c>false</c> to hide the outline while keeping the selection fill and focused-cell cue
    /// visible — useful when the outline is visually redundant or when a custom indicator is
    /// preferred. Selection state and events are unaffected.
    /// </summary>
    public bool ShowSelectionBorder
    {
        get => _showSelectionBorder;
        set
        {
            if (_showSelectionBorder == value)
                return;
            _showSelectionBorder = value;
            Invalidate();
        }
    }

    /// <summary>Selected source row indices (ascending). Populated when <see cref="SelectionUnit"/> is Row.</summary>
    public IReadOnlyList<int> SelectedRows => [.. _selectedRows.Order()];

    /// <summary>The bound items for the selected rows.</summary>
    public IReadOnlyList<object> SelectedItems =>
        _itemsSource is null
            ? []
            : _selectedRows
                .Order()
                .Where(i => i >= 0 && i < _itemsSource.Count && _itemsSource[i] is not null)
                .Select(i => _itemsSource[i]!)
                .ToList();

    /// <summary>Selected cells as (source row, column). Populated when <see cref="SelectionUnit"/> is Cell.</summary>
    public IReadOnlyList<(int Row, int Column)> SelectedCells => [.. _selectedCells];

    /// <summary>Selected column indices (ascending). Populated when <see cref="SelectionUnit"/> is Column.</summary>
    public IReadOnlyList<int> SelectedColumns => [.. _selectedColumns.Order()];

    /// <summary>Selects one or more rows by source index, replacing the current selection.</summary>
    public void SelectRows(params int[] sourceRows)
    {
        int count = _itemsSource?.Count ?? 0;
        ClearSelectionSets();
        int primary = -1;
        foreach (var r in sourceRows)
            if (r >= 0 && r < count)
            {
                _selectedRows.Add(r);
                primary = r;
            }
        _selectedIndex = primary;
        // Focus the primary row so the selection outline renders (matching a click), but DON'T scroll —
        // programmatic selection (e.g. a header select-all) must keep the current scroll position.
        if (primary >= 0)
            SetFocusedCell(DisplayRowForSource(primary), _focusCol >= 0 ? _focusCol : 0, ensureVisible: false);
        else
            _focusRow = _focusCol = -1;
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
    }

    /// <summary>Selects a single cell (source row + column), replacing the current selection.</summary>
    public void SelectCell(int sourceRow, int column)
    {
        int count = _itemsSource?.Count ?? 0;
        ClearSelectionSets();
        if (sourceRow >= 0 && sourceRow < count && column >= 0 && column < Columns.Count)
        {
            _selectedCells.Add((sourceRow, column));
            _selectedIndex = sourceRow;
            SetFocusedCell(DisplayRowForSource(sourceRow), column);
        }
        else
        {
            _selectedIndex = -1;
            _focusRow = _focusCol = -1;
        }
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
    }

    /// <summary>Selects a single column, replacing the current selection.</summary>
    public void SelectColumn(int column)
    {
        ClearSelectionSets();
        if (column >= 0 && column < Columns.Count)
        {
            _selectedColumns.Add(column);
            SetFocusedCell(_focusRow >= 0 ? _focusRow : 0, column);
        }
        else
            _focusRow = _focusCol = -1;
        _selectedIndex = -1;
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
    }

    /// <summary>Programmatically focuses and selects a display cell — shows its highlight outline.</summary>
    public void FocusCell(int displayRow, int column)
    {
        int count = _itemsSource?.Count ?? 0;
        if (count == 0 || Columns.Count == 0)
            return;
        SetFocusedCell(displayRow, column);
        ApplySelection(displayRow, column, ctrl: false, shift: false);
    }

    // Map a SOURCE row index to its current DISPLAY row (identity when unsorted), so a programmatic
    // selection's focus outline lands on the same visible row as its fill.
    private int DisplayRowForSource(int sourceRow)
    {
        if (_sortedIndices is null)
            return sourceRow;
        for (int i = 0; i < _sortedIndices.Length; i++)
            if (_sortedIndices[i] == sourceRow)
                return i;
        return sourceRow;
    }

    /// <summary>
    /// Paints the row/cell/column selection fill. A plain rectangle, never rounded — data.md's DataGrid
    /// recipe is "full-row fill", unlike TreeView's inset pill. Non-editable grids use the constant
    /// <see cref="Theming.ThemeTokens.SelectionFill"/> (design-system.md §3.4: Primary.Base @ 14%, straight
    /// source-over) exactly as before. Inline-editable grids (D18) dim this to a DERIVED tint —
    /// <c>Primary.Base.WithAlpha(22)</c>, ~8.6%, computed from the token rather than a new one and never
    /// mutating <see cref="Theming.ThemeTokens.SelectionFill"/> itself — because the full recipe is reserved for
    /// the always-on focused-cell cue (<see cref="PaintFocusedCellCue"/>) that tells the user which cell
    /// an edit will target.
    /// </summary>
    private void PaintSelectionFill(IDrawingContext ctx, int x, int y, int width) =>
        ctx.FillRectangle(x, y, width, RowHeight, IsInlineEditable ? Tokens.Primary.Base.WithAlpha(22) : Tokens.SelectionFill);

    private bool IsRowSelected(int sourceRow) => SelectionUnit == DataGridSelectionUnit.Row && _selectedRows.Contains(sourceRow);

    private bool IsCellSelected(int sourceRow, int col) =>
        SelectionUnit == DataGridSelectionUnit.Cell && _selectedCells.Contains((sourceRow, col));

    private bool IsColumnSelected(int col) => SelectionUnit == DataGridSelectionUnit.Column && _selectedColumns.Contains(col);

    /// <summary>True if the unit (row/cell/column per <see cref="SelectionUnit"/>) at this position is selected.</summary>
    private bool IsUnitSelected(int sourceRow, int col) =>
        SelectionUnit switch
        {
            DataGridSelectionUnit.Cell => _selectedCells.Contains((sourceRow, col)),
            DataGridSelectionUnit.Column => _selectedColumns.Contains(col),
            _ => _selectedRows.Contains(sourceRow),
        };

    private void ClearSelectionSets()
    {
        _selectedRows.Clear();
        _selectedCells.Clear();
        _selectedColumns.Clear();
        _anchorDisplayRow = _anchorCol = -1;
    }

    /// <summary>
    /// Applies a selection gesture at a display cell. <paramref name="ctrl"/> toggles (Multiple),
    /// <paramref name="shift"/> extends a range from the anchor (Multiple); otherwise it replaces.
    /// Updates the per-<see cref="SelectionUnit"/> set, the primary <see cref="SelectedIndex"/>, and
    /// fires <see cref="SelectionChanged"/>.
    /// </summary>
    private void ApplySelection(int displayRow, int col, bool ctrl, bool shift)
    {
        int count = _itemsSource?.Count ?? 0;
        if (count == 0 || Columns.Count == 0)
            return;

        displayRow = Math.Clamp(displayRow, 0, count - 1);
        col = Math.Clamp(col, 0, Columns.Count - 1);
        int srcRow = SourceIndex(displayRow);

        bool multi = SelectionMode == DataGridSelectionMode.Multiple;
        bool extend = multi && shift && _anchorDisplayRow >= 0;
        bool toggle = multi && ctrl && !shift;

        switch (SelectionUnit)
        {
            case DataGridSelectionUnit.Cell:
                if (extend)
                {
                    _selectedCells.Clear();
                    int r0 = Math.Min(_anchorDisplayRow, displayRow),
                        r1 = Math.Max(_anchorDisplayRow, displayRow);
                    int c0 = Math.Min(_anchorCol, col),
                        c1 = Math.Max(_anchorCol, col);
                    for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                        _selectedCells.Add((SourceIndex(r), c));
                }
                else if (toggle)
                {
                    var key = (srcRow, col);
                    if (!_selectedCells.Add(key))
                        _selectedCells.Remove(key);
                }
                else
                {
                    _selectedCells.Clear();
                    _selectedCells.Add((srcRow, col));
                }
                break;

            case DataGridSelectionUnit.Column:
                if (extend)
                {
                    _selectedColumns.Clear();
                    int c0 = Math.Min(_anchorCol, col),
                        c1 = Math.Max(_anchorCol, col);
                    for (int c = c0; c <= c1; c++)
                        _selectedColumns.Add(c);
                }
                else if (toggle)
                {
                    if (!_selectedColumns.Add(col))
                        _selectedColumns.Remove(col);
                }
                else
                {
                    _selectedColumns.Clear();
                    _selectedColumns.Add(col);
                }
                break;

            default: // Row
                if (extend)
                {
                    _selectedRows.Clear();
                    int r0 = Math.Min(_anchorDisplayRow, displayRow),
                        r1 = Math.Max(_anchorDisplayRow, displayRow);
                    for (int r = r0; r <= r1; r++)
                        _selectedRows.Add(SourceIndex(r));
                }
                else if (toggle)
                {
                    if (!_selectedRows.Add(srcRow))
                        _selectedRows.Remove(srcRow);
                }
                else
                {
                    _selectedRows.Clear();
                    _selectedRows.Add(srcRow);
                }
                break;
        }

        _selectedIndex = srcRow; // primary (drives SelectedItem)
        if (!shift)
        {
            _anchorDisplayRow = displayRow;
            _anchorCol = col;
        }
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
    }

    /// <summary>
    /// Ctrl+A (data.md: "Ctrl+A selects all"): selects every unit of the current
    /// <see cref="SelectionUnit"/>. <see cref="DataGridSelectionMode.Multiple"/> only — a
    /// <see cref="DataGridSelectionMode.One"/> grid leaves the key unhandled. The checkbox CHECKED set
    /// is deliberately untouched (G9: checked ≠ selected; the select-all header owns that set).
    /// </summary>
    private bool SelectAllUnits()
    {
        if (SelectionMode != DataGridSelectionMode.Multiple)
            return false;
        int count = _itemsSource?.Count ?? 0;
        if (count == 0 || Columns.Count == 0)
            return false;

        ClearSelectionSets();
        switch (SelectionUnit)
        {
            case DataGridSelectionUnit.Cell:
                for (int r = 0; r < count; r++)
                for (int c = 0; c < Columns.Count; c++)
                    _selectedCells.Add((r, c));
                break;

            case DataGridSelectionUnit.Column:
                for (int c = 0; c < Columns.Count; c++)
                    _selectedColumns.Add(c);
                break;

            default:
                for (int r = 0; r < count; r++)
                    _selectedRows.Add(r);
                break;
        }

        // Keep the current row as primary (no scroll jump); a grid without one anchors at the top.
        if (_focusRow < 0)
            SetFocusedCell(0, 0, ensureVisible: false);
        _selectedIndex = SourceIndex(_focusRow);
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
        return true;
    }

    // ── Test seams ──
    internal void ApplySelectionForTest(int displayRow, int col, bool ctrl = false, bool shift = false) =>
        ApplySelection(displayRow, col, ctrl, shift);
}
