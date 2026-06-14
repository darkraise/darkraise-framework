namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using System.Linq;
using Darkraise.Win32UI.Controls.Editing;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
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

    // ── Text edit session ──
    private InlineTextEditor? _editor;
    private object? _editSeed;
    private bool _committing;
    private object? _lastEditedNewValue;
    private bool _editInvalid;

    // ── Combo (dropdown) editor state (separate from the text-editor _editing flag) ──
    private bool _comboOpen;
    private int _comboRow = -1;
    private int _comboCol = -1;
    private DataGridColumn? _comboColumn;
    private Popover? _comboPopover;
    private ListBox? _comboList;

    // ── Date (calendar) editor state ──
    private bool _dateOpen;
    private bool _dateNavigating; // true while forwarding arrow keys to the Calendar (suppresses the commit)
    private int _dateRow = -1;
    private int _dateCol = -1;
    private DataGridColumn? _dateColumn;
    private Popover? _datePopover;
    private Calendar? _dateCalendar;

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

    private const int CheckboxGlyphSize = 16;

    private void DrawCheckboxGlyph(IDrawingContext ctx, int cellLeft, int rowTop, bool isChecked)
    {
        const int s = CheckboxGlyphSize;
        float radius = Tokens.RadiusSm;
        float x = cellLeft + CellPaddingH;
        float y = rowTop + (RowHeight - s) / 2f;

        if (!isChecked)
        {
            ctx.FillRoundedRectWithBorder(x, y, s, s, radius, Tokens.Surface1, Tokens.Border);
            return;
        }

        ctx.FillRoundedRect(x, y, s, s, radius, Tokens.Primary.Base);
        var white = Color.FromArgb(255, 255, 255, 255);
        float scale = s / 18f;
        ctx.DrawLine(x + 4 * scale, y + 9 * scale, x + 7 * scale, y + 12 * scale, white, 2f);
        ctx.DrawLine(x + 7 * scale, y + 12 * scale, x + 13 * scale, y + 6 * scale, white, 2f);
    }

    /// <summary>True if a click at (clickX, clickY) lands on the checkbox glyph of a display cell.</summary>
    private bool IsWithinCheckboxGlyph(int clickX, int clickY, int displayRow, int col, int[] colWidths, int bw)
    {
        const int s = CheckboxGlyphSize;
        int cellLeft = bw;
        for (int c = 0; c < col; c++)
            cellLeft += colWidths[c];

        int gx = cellLeft + CellPaddingH;
        int rowTop = bw + HeaderHeight + displayRow * RowHeight - _scroller.Offset;
        int gy = rowTop + (RowHeight - s) / 2;
        return clickX >= gx && clickX <= gx + s && clickY >= gy && clickY <= gy + s;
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

    private void PaintEditor(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_editor is null)
            return;
        var cell = CellRect(_editRow, _editCol, contentArea);
        if (cell is not { } rect)
            return;
        if (rect.Y + rect.Height <= contentArea.Y + HeaderHeight || rect.Y >= contentArea.Y + contentArea.Height)
            return;

        float bx = rect.X + 1,
            by = rect.Y + 1,
            bw = rect.Width - 2,
            bh = rect.Height - 2;
        var border = _editInvalid ? Tokens.Destructive.Base : Tokens.Primary.Base;
        ctx.FillRoundedRect(bx, by, bw, bh, 4f, Tokens.SurfaceBase);
        ctx.DrawRoundedRect(bx, by, bw, bh, 4f, border, 1.5f);

        float tx = bx + CellPaddingH;
        float tw = bw - CellPaddingH * 2;
        Renderer.DrawText(
            ctx,
            _editor.Text,
            Tokens.Foreground,
            tx,
            by,
            tw,
            bh,
            Tokens.FontSizeMd,
            Tokens.FontWeightNormal,
            hAlign: 0,
            vAlign: 1
        );

        // Caret: a thin bar at the measured pixel width of the text up to the caret.
        float caretW = Renderer.MeasureText(ctx, _editor.Text[.._editor.Caret], Tokens.FontSizeMd, Tokens.FontWeightNormal).Width;
        ctx.FillRectangle(tx + caretW, by + 6, 1.5f, bh - 12, Tokens.Primary.Base);
    }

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

        if (_comboOpen || _dateOpen)
            CancelOverlayEditors(); // starting a new edit dismisses any open dropdown

        if (_editing)
        {
            // Commit the current editor first; a veto blocks the move and leaves the
            // old cell (focus, selection, open editor) untouched.
            if (!CommitEdit())
                return;
        }

        SetFocusedCell(displayRow, col);

        if (column.Editor == EditorKind.Checkbox)
        {
            ToggleCheckbox(column, displayRow, col);
            return;
        }

        _editRow = displayRow;
        _editCol = col;
        BeginEditForKind(column);
    }

    private void BeginEditForKind(DataGridColumn column)
    {
        switch (column.Editor)
        {
            case EditorKind.Text:
            case EditorKind.Number:
                BeginTextEdit(column);
                break;
            case EditorKind.Combo:
                OpenComboEditor(column, _editRow, _editCol);
                break;
            case EditorKind.Date:
                OpenDateEditor(column, _editRow, _editCol);
                break;
            default:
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
        {
            BeginEdit(displayRow, col);
            return;
        }

        if (_editing && !CommitEdit())
            return; // current edit vetoed → keep editor open, do not move focus
        SetFocusedCell(displayRow, col);
    }

    private void BeginTextEdit(DataGridColumn column)
    {
        object? item = EditItem(_editRow);
        if (item is null)
            return;

        _lastEditedNewValue = null; // start this session clean (so a cancel leaves no stale value)
        _editSeed = column.GetEditValue?.Invoke(item) ?? "";
        _editor = new InlineTextEditor(_editSeed as string ?? _editSeed?.ToString() ?? "");
        _editing = true;
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: true); // route OS focus so OnChar arrives
        Invalidate();
    }

    /// <summary>The source item under a display row (honors the active sort).</summary>
    private object? EditItem(int displayRow) =>
        _itemsSource is not null && displayRow >= 0 && displayRow < _itemsSource.Count
            ? _itemsSource[SourceIndex(displayRow)]
            : null;

    protected internal override bool WantsTabKey => _editing || _comboOpen || _dateOpen || _focusRow >= 0;

    private void HandleEditingKey(int keyCode)
    {
        if (_editor is null)
            return;

        switch (keyCode)
        {
            case 0x0D: // VK_RETURN
                CommitEdit();
                return;
            case 0x1B: // VK_ESCAPE
                CancelEdit();
                return;
            case 0x09: // VK_TAB
                if (CommitEdit())
                    TabToNextEditable(forward: (NativeMethods.GetKeyState(0x10) & 0x8000) == 0); // Shift = 0x10 → backward
                return;
        }

        if (_editor.HandleKey(keyCode))
        {
            _editInvalid = false;
            Invalidate();
        }
    }

    private void TabToNextEditable(bool forward)
    {
        if (!HasAnyEditableColumn())
            return; // nothing editable → no movement, no loop

        var next = NextEditableCell(_focusRow, _focusCol, forward);
        if (next is { } cell)
        {
            // BeginEdit re-validates Editable, moves focus, and opens the editor for editable kinds.
            BeginEdit(cell.Row, cell.Col);
        }
        else
        {
            // past the last (or before the first) editable cell — release focus.
            _focusRow = _focusCol = -1;
            Invalidate();
        }
    }

    private (int Row, int Col)? NextEditableCell(int row, int col, bool forward)
    {
        int rows = RowCount,
            cols = Columns.Count;
        if (rows == 0 || cols == 0)
            return null;

        int r = row < 0 ? 0 : row;
        int c = col < 0 ? -1 : col;
        int step = forward ? 1 : -1;

        for (int guard = 0; guard < rows * cols; guard++)
        {
            c += step;
            if (c >= cols)
            {
                c = 0;
                r++;
            }
            else if (c < 0)
            {
                c = cols - 1;
                r--;
            }
            if (r < 0 || r >= rows)
                return null; // ran off the grid → release
            if (Columns[c].Editable)
                return (r, c);
        }
        return null;
    }

    private enum ResolvedEdit
    {
        Ok,
        Empty,
        Invalid,
    }

    /// <summary>
    /// Converts the editor's text into the column's committed value type. Text columns
    /// pass the string through; Number columns parse to a <see cref="double"/> (empty →
    /// no-op, unparseable → invalid).
    /// </summary>
    private static ResolvedEdit ResolveEditValue(DataGridColumn column, string text, out object? value)
    {
        if (column.Editor == EditorKind.Number)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                value = null;
                return ResolvedEdit.Empty;
            }
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            {
                value = d;
                return ResolvedEdit.Ok;
            }
            value = null;
            return ResolvedEdit.Invalid;
        }

        value = text;
        return ResolvedEdit.Ok;
    }

    /// <summary>
    /// Commits the open editor: fires <c>CellEditCommitting</c> (vetoable), writes via
    /// <c>SetValue</c>, closes, then fires <c>CellEdited</c>. Returns true if the editor
    /// closed (committed or no-change), false if a veto kept it open. A no-change edit
    /// closes silently. Re-entrant calls are ignored.
    /// </summary>
    private bool CommitEdit()
    {
        if (!_editing || _editor is null)
            return !_editing; // nothing to commit; "closed" only when there was no open editor
        if (_committing)
            return false; // re-entrant commit mid-flight → treat as blocked

        var column = Columns[_editCol];
        object? item = EditItem(_editRow);
        if (item is null)
        {
            CloseEditor();
            return true;
        }

        switch (ResolveEditValue(column, _editor.Text, out object? newValue))
        {
            case ResolvedEdit.Empty:
                CloseEditor(); // empty input → close without writing or events
                return true;
            case ResolvedEdit.Invalid:
                _editInvalid = true; // keep the editor open (red border) so the user can fix it
                Invalidate();
                return false;
        }

        ResolveEditValue(column, _editSeed as string ?? _editSeed?.ToString() ?? "", out object? oldValue);
        if (Equals(oldValue, newValue))
        {
            CloseEditor(); // no change → close without writing or events
            return true;
        }

        _committing = true;
        try
        {
            int sourceRow = SourceIndex(_editRow);
            int editCol = _editCol; // capture before CloseEditor clears it
            if (!TryWriteCell(sourceRow, editCol, column, item, oldValue, newValue))
                return false; // veto → editor stays open

            CloseEditor();
            CellEdited?.Invoke(this, new DataGridCellEditEventArgs(sourceRow, editCol, column, item, oldValue, newValue));
            return true;
        }
        finally
        {
            _committing = false;
        }
    }

    /// <summary>
    /// Fires <c>CellEditCommitting</c> for a resolved value and, unless vetoed, writes it via
    /// <c>SetValue</c> and records it. Returns true if written (the caller fires <c>CellEdited</c>
    /// after its own cleanup), false if vetoed. Caller owns the <see cref="_committing"/> guard.
    /// </summary>
    private bool TryWriteCell(int sourceRow, int col, DataGridColumn column, object item, object? oldValue, object? newValue)
    {
        var committing = new DataGridCellEditEventArgs(sourceRow, col, column, item, oldValue, newValue);
        CellEditCommitting?.Invoke(this, committing);
        if (committing.Cancel)
            return false;

        column.SetValue?.Invoke(item, newValue);
        _lastEditedNewValue = newValue;
        return true;
    }

    private void ToggleCheckbox(DataGridColumn column, int displayRow, int col)
    {
        if (_committing)
            return;
        object? item = EditItem(displayRow);
        if (item is null)
            return;

        bool current = column.GetEditValue?.Invoke(item) is true;
        int sourceRow = SourceIndex(displayRow);
        _committing = true;
        try
        {
            if (!TryWriteCell(sourceRow, col, column, item, current, !current))
                return; // vetoed
            CellEdited?.Invoke(this, new DataGridCellEditEventArgs(sourceRow, col, column, item, current, !current));
        }
        finally
        {
            _committing = false;
        }
    }

    private IReadOnlyList<object> ComboOptions => _comboColumn?.ComboOptions ?? [];

    private int ComboCurrentIndex()
    {
        if (_comboColumn?.GetEditValue is null)
            return -1;
        object? item = EditItem(_comboRow);
        if (item is null)
            return -1;
        object? current = _comboColumn.GetEditValue(item);
        var opts = ComboOptions;
        for (int i = 0; i < opts.Count; i++)
            if (Equals(opts[i], current))
                return i;
        return -1;
    }

    /// <summary>Commits the option at <paramref name="index"/> and closes the dropdown (unless vetoed).</summary>
    private void CommitComboSelection(int index)
    {
        if (_committing || _comboColumn is null)
            return;
        var opts = ComboOptions;
        if (index < 0 || index >= opts.Count)
            return;
        object? item = EditItem(_comboRow);
        if (item is null)
        {
            CancelComboEditor();
            return;
        }

        object? oldValue = _comboColumn.GetEditValue?.Invoke(item);
        object? newValue = opts[index];
        int col = _comboCol;
        if (Equals(oldValue, newValue))
        {
            CancelComboEditor();
            return;
        }

        _committing = true;
        try
        {
            var column = _comboColumn;
            int sourceRow = SourceIndex(_comboRow);
            if (!TryWriteCell(sourceRow, col, column, item, oldValue, newValue))
                return; // vetoed → keep the dropdown open
            CloseComboPopover();
            CellEdited?.Invoke(this, new DataGridCellEditEventArgs(sourceRow, col, column, item, oldValue, newValue));
        }
        finally
        {
            _committing = false;
        }
    }

    /// <summary>Closes the dropdown without committing.</summary>
    private void CancelComboEditor()
    {
        if (_comboOpen)
            CloseComboPopover();
    }

    private void CloseComboPopover()
    {
        _comboOpen = false;
        _comboRow = _comboCol = -1;
        _comboColumn = null;
        if (_comboPopover is not null)
        {
            _comboPopover.Closed -= OnComboPopoverClosed;
            _comboPopover.IsOpen = false;
        }
        _comboList = null;
        Invalidate();
    }

    private void OpenComboEditor(DataGridColumn column, int displayRow, int col)
    {
        _comboColumn = column;
        _comboRow = displayRow;
        _comboCol = col;
        _comboOpen = true;

        _comboList = new ListBox();
        foreach (var o in ComboOptions)
            _comboList.Items.Add(column.ComboLabel?.Invoke(o) ?? o?.ToString() ?? "");
        _comboList.SelectedIndex = ComboCurrentIndex();
        _comboList.ItemActivated += CommitComboSelection;

        var window = OwnerWindow ?? FindOwnerWindow();
        if (window is not null)
        {
            _comboPopover ??= new Popover
            {
                Target = this,
                Placement = PopoverPlacement.BottomStart,
                ContentPadding = 0,
                DismissOnTriggerClick = false,
            };
            _comboPopover.Closed -= OnComboPopoverClosed;
            _comboPopover.Closed += OnComboPopoverClosed;
            _comboPopover.Content = _comboList;
            _comboPopover.AnchorRect = CellRect(
                displayRow,
                col,
                new Rectangle(BorderWidth, BorderWidth, ContentWidth, Height - BorderWidth * 2)
            );
            _comboPopover.IsOpen = true;
        }

        Invalidate();
    }

    private void OnComboPopoverClosed()
    {
        if (_comboOpen)
            CloseComboPopover();
    }

    private DateTime? CurrentDate(DataGridColumn column, int displayRow)
    {
        object? item = EditItem(displayRow);
        return item is not null && column.GetEditValue?.Invoke(item) is DateTime d ? d : null;
    }

    private void OpenDateEditor(DataGridColumn column, int displayRow, int col)
    {
        _dateColumn = column;
        _dateRow = displayRow;
        _dateCol = col;
        _dateOpen = true;

        var current = CurrentDate(column, displayRow);
        _dateCalendar = new Calendar
        {
            MinDate = column.MinDate ?? DateTime.MinValue,
            MaxDate = column.MaxDate ?? DateTime.MaxValue,
            DisplayMode = CalendarDisplayMode.Month,
            DisplayDate = current ?? DateTime.Today,
        };
        _dateCalendar.SelectedDate = current; // seed BEFORE subscribing so the seed never commits
        _dateCalendar.SelectedDateChanged += OnCalendarDatePicked;

        var window = OwnerWindow ?? FindOwnerWindow();
        if (window is not null)
        {
            _datePopover ??= new Popover
            {
                Target = this,
                Placement = PopoverPlacement.BottomStart,
                ContentPadding = 0,
                DismissOnTriggerClick = false,
            };
            _datePopover.Closed -= OnDatePopoverClosed;
            _datePopover.Closed += OnDatePopoverClosed;
            _datePopover.Content = _dateCalendar;
            _datePopover.AnchorRect = CellRect(
                displayRow,
                col,
                new Rectangle(BorderWidth, BorderWidth, ContentWidth, Height - BorderWidth * 2)
            );
            _datePopover.IsOpen = true;
        }

        Invalidate();
    }

    private void OnCalendarDatePicked(DateTime? date)
    {
        if (_dateNavigating)
            return; // arrow-key move, not a commit
        if (date is { } d)
            CommitDate(d);
    }

    private void CommitDate(DateTime newDate)
    {
        if (_committing || _dateColumn is null)
            return;
        object? item = EditItem(_dateRow);
        if (item is null)
        {
            CancelDateEditor();
            return;
        }

        object? oldValue = _dateColumn.GetEditValue?.Invoke(item);
        object? newValue = newDate;
        if (Equals(oldValue, newValue))
        {
            CancelDateEditor();
            return;
        }

        _committing = true;
        try
        {
            var column = _dateColumn;
            int sourceRow = SourceIndex(_dateRow);
            int col = _dateCol;
            if (!TryWriteCell(sourceRow, col, column, item, oldValue, newValue))
                return; // vetoed → keep the calendar open
            CloseDatePopover();
            CellEdited?.Invoke(this, new DataGridCellEditEventArgs(sourceRow, col, column, item, oldValue, newValue));
        }
        finally
        {
            _committing = false;
        }
    }

    private void CancelDateEditor()
    {
        if (_dateOpen)
            CloseDatePopover();
    }

    private void CloseDatePopover()
    {
        _dateOpen = false;
        _dateRow = _dateCol = -1;
        _dateColumn = null;
        if (_dateCalendar is not null)
            _dateCalendar.SelectedDateChanged -= OnCalendarDatePicked;
        if (_datePopover is not null)
        {
            _datePopover.Closed -= OnDatePopoverClosed;
            _datePopover.IsOpen = false;
        }
        _dateCalendar = null;
        Invalidate();
    }

    private void OnDatePopoverClosed()
    {
        if (_dateOpen)
            CloseDatePopover();
    }

    /// <summary>Cancels whichever overlay dropdown (combo / date) is open.</summary>
    private void CancelOverlayEditors()
    {
        CancelComboEditor();
        CancelDateEditor();
    }

    private void HandleComboKey(int keyCode)
    {
        switch (keyCode)
        {
            case 0x1B: // VK_ESCAPE
                CancelComboEditor();
                return;
            case 0x0D: // VK_RETURN
            case 0x09: // VK_TAB — commit the highlighted option
                CommitComboSelection(_comboList?.SelectedIndex ?? -1);
                return;
            case 0x26: // VK_UP
                if (_comboList is not null && _comboList.Items.Count > 0)
                    _comboList.SelectedIndex = Math.Max(0, _comboList.SelectedIndex - 1);
                return;
            case 0x28: // VK_DOWN
                if (_comboList is not null && _comboList.Items.Count > 0)
                    _comboList.SelectedIndex = Math.Min(_comboList.Items.Count - 1, _comboList.SelectedIndex + 1);
                return;
        }
    }

    private void HandleDateKey(int keyCode)
    {
        switch (keyCode)
        {
            case 0x1B: // VK_ESCAPE
                CancelDateEditor();
                return;
            case 0x0D: // VK_RETURN — commit the highlighted day
            case 0x09: // VK_TAB
                if (_dateCalendar?.SelectedDate is { } d)
                    CommitDate(d);
                else
                    CancelDateEditor();
                return;
            case 0x25: // Left
            case 0x27: // Right
            case 0x26: // Up
            case 0x28: // Down
            case 0x21: // PageUp
            case 0x22: // PageDown
                if (_dateCalendar is not null)
                {
                    _dateNavigating = true; // suppress the commit while the Calendar moves its selection
                    try
                    {
                        _dateCalendar.OnKeyDown(keyCode);
                    }
                    finally
                    {
                        _dateNavigating = false;
                    }
                }
                return;
        }
    }

    private void CancelEdit()
    {
        if (_editing)
            CloseEditor();
    }

    /// <summary>Cancels any in-flight edit because the row layout is about to change (sort/scroll/source).</summary>
    private void CancelEditForLifecycle()
    {
        CancelEdit();
        CancelOverlayEditors();
    }

    /// <summary>Excel-style: focus leaving the grid commits the open editor (best-effort).</summary>
    private void CommitEditOnFocusLoss()
    {
        if (_editing)
            CommitEdit();
        CancelOverlayEditors();
    }

    private void CloseEditor()
    {
        _editing = false;
        _editor = null;
        _editSeed = null;
        _editInvalid = false;
        _editRow = _editCol = -1;
        Invalidate();
    }

    protected internal override void OnChar(char c)
    {
        if (!_editing || _editor is null)
        {
            base.OnChar(c);
            return;
        }
        if (c < 0x20 || c == 0x7F)
            return; // ignore control chars (Enter/Tab/Esc come through OnKeyDown)
        if (Columns[_editCol].Editor == EditorKind.Number && !IsNumericInputChar(c))
            return; // a Number cell accepts only digits, a decimal point, and a leading sign
        _editInvalid = false;
        _editor.TypeChar(c);
        Invalidate();
    }

    private static bool IsNumericInputChar(char c) => char.IsAsciiDigit(c) || c == '.' || c == '-';

    private bool DrawsCellText(int displayRow, int col) => !(_editing && displayRow == _editRow && col == _editCol);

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

    internal void BeginEditForTest(int row, int col) => BeginEdit(row, col);

    internal string EditorTextForTest => _editor?.Text ?? "";

    internal int EditorCaretForTest => _editor?.Caret ?? -1;

    internal bool EditorCaretVisibleForTest => _editing && _editor is not null;

    internal void TypeCharForTest(char c) => OnChar(c);

    internal void CommitEditForTest() => CommitEdit();

    internal void CancelEditForTest() => CancelEdit();

    internal void LostFocusForTest() => OnLostFocus();

    internal object? EditedNewValueForTest => _lastEditedNewValue;

    internal bool EditorInvalidForTest => _editInvalid;

    internal bool DrawsCellTextForTest(int displayRow, int col) => DrawsCellText(displayRow, col);

    internal bool IsComboOpenForTest => _comboOpen;
    internal string[] ComboOptionLabelsForTest =>
        _comboColumn is null ? [] : ComboOptions.Select(o => _comboColumn.ComboLabel?.Invoke(o) ?? o?.ToString() ?? "").ToArray();
    internal int ComboSelectedIndexForTest => ComboCurrentIndex();
    internal ListBox? ComboListForTest => _comboList;

    internal void ActivateComboOptionForTest(int index) => CommitComboSelection(index);

    internal bool IsDateOpenForTest => _dateOpen;
    internal Calendar? DateCalendarForTest => _dateCalendar;

    internal void PickDateForTest(DateTime date)
    {
        if (_dateCalendar is not null)
            _dateCalendar.SelectedDate = date; // fires SelectedDateChanged → OnCalendarDatePicked
    }
}
