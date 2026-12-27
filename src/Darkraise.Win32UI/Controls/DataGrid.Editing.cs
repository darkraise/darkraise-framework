namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using System.Linq;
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

    // ── Inline edit session (Text hosts a framework TextBox on the painted path; Number hosts a NumberInput) ──
    private DataGridColumn? _editColumn;
    private TextBox? _editTextBox; // painted editor; its hidden native EDIT supplies caret/clipboard/selection/IME
    private NumberInput? _editNumber; // hosted compositely through the editor host; commit reads its clamped Value
    private object? _editSeed;
    private bool _committing;
    private object? _lastEditedNewValue;

    // Shared themed host: owns the editor geometry, the painted render/hit-test seam, and the
    // open-focus handoff; the grid keeps the session semantics (seed, commit/veto, events, editor lifetime).
    private InlineEditorHost? _editorHost;
    private InlineEditorHost EditorHost => _editorHost ??= new InlineEditorHost(this);

    // ── Combo (dropdown) editor state (separate from the text-editor _editing flag) ──
    private bool _comboOpen;
    private int _comboRow = -1;
    private int _comboCol = -1;
    private DataGridColumn? _comboColumn;
    private Popover? _comboPopover;
    private ListBox? _comboList;

    // ── Date (calendar) editor state ──
    private bool _dateOpen;
    private int _dateRow = -1;
    private int _dateCol = -1;
    private DataGridColumn? _dateColumn;
    private Popover? _datePopover;
    private Calendar? _dateCalendar;

    private int RowCount => _itemsSource?.Count ?? 0;

    /// <summary>
    /// A cell is editable only when the grid permits editing (<see cref="IsReadOnly"/> is
    /// <c>false</c>) and the column itself opts in (<see cref="DataGridColumn.Editable"/>).
    /// </summary>
    private bool CanEditColumn(DataGridColumn column) => !IsReadOnly && column.Editable;

    private bool HasAnyEditableColumn()
    {
        if (IsReadOnly)
            return false;
        foreach (var c in Columns)
            if (c.Editable)
                return true;
        return false;
    }

    /// <summary>
    /// True when the grid has at least one inline-editable column (D18). An editable grid dims its
    /// selection fill and pairs it with an always-on crisp cue on the focused cell, so the user can
    /// tell which cell an edit will target — see <see cref="DataGrid.PaintSelectionFill"/> and
    /// <see cref="PaintFocusedCellCue"/>.
    /// </summary>
    internal bool IsInlineEditable => HasAnyEditableColumn();

    private void SetFocusedCell(int row, int col, bool ensureVisible = true)
    {
        int rows = RowCount;
        if (rows == 0 || Columns.Count == 0)
        {
            _focusRow = _focusCol = -1;
            return;
        }

        _focusRow = Math.Clamp(row, 0, rows - 1);
        _focusCol = Math.Clamp(col, 0, Columns.Count - 1);
        // Keyboard navigation scrolls the focused cell into view; programmatic selection (SelectRows)
        // must not, so interacting with the header (e.g. select-all) keeps the current scroll position.
        if (ensureVisible)
            EnsureVisible(_focusRow);
        Invalidate();
    }

    private void MoveFocus(int dRow, int dCol, bool shift)
    {
        if (_focusRow < 0)
            SetFocusedCell(0, 0);
        else
            SetFocusedCell(_focusRow + dRow, _focusCol + dCol);
        // Selection follows the focus; Shift extends a range (Multiple mode).
        if (_focusRow >= 0)
            ApplySelection(_focusRow, _focusCol, ctrl: false, shift: shift);
    }

    private const int CheckboxGlyphSize = 16;

    /// <summary>
    /// Left edge of the checkbox glyph within a cell, honoring the column's alignment so the drawn
    /// glyph and its hit-test stay in lock-step. Left = standard padding (unchanged default). Instance
    /// (not static) because it reads the now-instance <see cref="CellPaddingH"/>.
    /// </summary>
    private int CheckboxGlyphX(int cellLeft, int cellWidth, DataGridColumnAlignment alignment) =>
        alignment switch
        {
            DataGridColumnAlignment.Center => cellLeft + (cellWidth - CheckboxGlyphSize) / 2,
            DataGridColumnAlignment.Right => cellLeft + cellWidth - CellPaddingH - CheckboxGlyphSize,
            _ => cellLeft + CellPaddingH,
        };

    private void DrawCheckboxGlyph(
        IDrawingContext ctx,
        int cellLeft,
        int rowTop,
        int cellWidth,
        DataGridColumnAlignment alignment,
        bool isChecked,
        bool rowHovered,
        bool editable
    )
    {
        const int s = CheckboxGlyphSize;
        float radius = Tokens.RadiusSm;
        float x = CheckboxGlyphX(cellLeft, cellWidth, alignment);
        float y = rowTop + (RowHeight - s) / 2f;

        if (!editable)
        {
            // D8: a read-only glyph is a per-CELL treatment, so it cannot ride the renderer's
            // per-CONTROL DisabledOpacity layer (that dims the whole control in one pass, not one
            // cell) — it substitutes the muted ladder tokens directly (BorderSubtle border,
            // ForegroundMuted ink) instead of an opacity multiply, staying calmer but still legible.
            ctx.FillRoundedRectWithBorder(x, y, s, s, radius, Tokens.Surface1, Tokens.BorderSubtle);
            if (isChecked)
            {
                var mutedMark = Tokens.ForegroundMuted;
                float mutedScale = s / 18f;
                ctx.DrawLine(x + 4 * mutedScale, y + 9 * mutedScale, x + 7 * mutedScale, y + 12 * mutedScale, mutedMark, 2f);
                ctx.DrawLine(x + 7 * mutedScale, y + 12 * mutedScale, x + 13 * mutedScale, y + 6 * mutedScale, mutedMark, 2f);
            }
            return;
        }

        if (!isChecked)
        {
            // On a hovered row (filled Surface2) the empty box recedes to SurfaceBase with a stronger
            // BorderHover so it stays clearly distinct from the row highlight instead of blending into it.
            var boxFill = rowHovered ? Tokens.SurfaceBase : Tokens.Surface1;
            var boxBorder = rowHovered ? Tokens.BorderHover : Tokens.Border;
            ctx.FillRoundedRectWithBorder(x, y, s, s, radius, boxFill, boxBorder);
            return;
        }

        ctx.FillRoundedRect(x, y, s, s, radius, Tokens.Primary.Base);
        var mark = Tokens.Primary.Foreground;
        float scale = s / 18f;
        ctx.DrawLine(x + 4 * scale, y + 9 * scale, x + 7 * scale, y + 12 * scale, mark, 2f);
        ctx.DrawLine(x + 7 * scale, y + 12 * scale, x + 13 * scale, y + 6 * scale, mark, 2f);
    }

    /// <summary>True if a click at (clickX, clickY) lands on the checkbox glyph of a display cell.</summary>
    private bool IsWithinCheckboxGlyph(int clickX, int clickY, int displayRow, int col, int[] colWidths, int bw)
    {
        const int s = CheckboxGlyphSize;
        int cellLeft = bw;
        for (int c = 0; c < col; c++)
            cellLeft += colWidths[c];

        int gx = CheckboxGlyphX(cellLeft, colWidths[col], Columns[col].Alignment);
        int rowTop = bw + HeaderHeight + displayRow * RowHeight - _scroller.Offset;
        int gy = rowTop + (RowHeight - s) / 2;
        return clickX >= gx && clickX <= gx + s && clickY >= gy && clickY <= gy + s;
    }

    /// <summary>
    /// The control-client content area (inside the border) — the same rectangle the painter
    /// receives. Used to map a cell to client coordinates for hit-testing and popover anchoring.
    /// </summary>
    private Rectangle EditorContentArea => new(BorderWidth, BorderWidth, ContentWidth, Height - BorderWidth * 2);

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

        // ShowSelectionHighlight = false suppresses the whole selection/focus outline layer (the
        // grid's own focus ring still shows); selection state is unaffected. The checkbox selection
        // column no longer suppresses this (G9) — the current row's outline paints regardless of it.
        bool selectionOutline = ShowSelectionHighlight && _focusRow >= 0;
        // The inline editor renders above the cell content through the host's slot — the hosted
        // editor draws its own themed box; the host paints no chrome of its own.
        bool editorOpen = _editing && _editorHost is { IsOpen: true };
        if (!selectionOutline && !editorOpen)
            return;

        // Round only the bottom corners: this clip starts below the header, so its top edge sits
        // mid-frame while its bottom corners are the frame's own.
        float innerRadius = Math.Max(Tokens.RadiusLg - BorderWidth, 0);
        var state = ctx.SaveState();
        ctx.SetClipRoundedRect(
            contentArea.X,
            contentArea.Y + HeaderHeight,
            contentArea.Width,
            contentArea.Height - HeaderHeight,
            // Qualified: the Control.CornerRadius property shadows the type name here.
            Graphics.CornerRadius.Bottom(innerRadius)
        );
        if (selectionOutline)
        {
            // Painted in this (foreground) pass, after DrawRows' content-pass dimmer fill, so the crisp
            // cue always composites above the dimmed row/cell fill regardless of SelectionUnit — even in
            // Row unit, which otherwise has no cell-level marker at all.
            if (IsInlineEditable)
                PaintFocusedCellCue(ctx, contentArea);
            if (ShowSelectionBorder)
                DrawSelectionOutlines(ctx, contentArea);
        }
        if (editorOpen)
            _editorHost!.Paint(ctx);
        ctx.RestoreState(state);
    }

    /// <summary>
    /// D18: on an inline-editable grid, fills the focused cell with the full
    /// <see cref="ThemeTokens.SelectionFill"/> recipe — the always-on crisp cue that tells the user which
    /// cell an edit will target, on top of the dimmer selection fill <see cref="DataGrid.PaintSelectionFill"/>
    /// paints for the rest of the selection. Reuses <see cref="CellRect"/>, the same shape
    /// <see cref="DrawSelectionOutlines"/>'s Cell arm strokes, so there is exactly one cell marker, not two.
    /// </summary>
    private void PaintFocusedCellCue(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_focusCol >= 0 && CellRect(_focusRow, _focusCol, contentArea) is { } cell)
            ctx.FillRectangle(cell.X, cell.Y, cell.Width, RowHeight, Tokens.SelectionFill);
    }

    /// <summary>
    /// Strokes a 1px <see cref="ThemeTokens.BorderFocus"/> outline around the current (focused) unit
    /// only, shaped to <see cref="SelectionUnit"/> — data.md: "the current row additionally gets a 1px
    /// BorderFocus outline". Other selected units show <see cref="ThemeTokens.SelectionFill"/> alone;
    /// no data control invents its own per-unit current-item marker. A plain rectangle, never rounded
    /// (matches the fill — see <see cref="PaintSelectionFill"/>). Integer coords + a 1px stroke land on
    /// exactly one device pixel — crisp, not fuzzy.
    /// </summary>
    private void DrawSelectionOutlines(IDrawingContext ctx, Rectangle contentArea)
    {
        var focusColor = Tokens.BorderFocus;
        int reserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
        int dataTop = contentArea.Y + HeaderHeight;

        switch (SelectionUnit)
        {
            case DataGridSelectionUnit.Row:
                ctx.DrawRectangle(
                    contentArea.X,
                    dataTop + _focusRow * RowHeight - _scroller.Offset,
                    contentArea.Width - reserve,
                    RowHeight,
                    focusColor,
                    1f
                );
                break;

            case DataGridSelectionUnit.Cell:
                if (_focusCol >= 0 && CellRect(_focusRow, _focusCol, contentArea) is { } cell)
                    ctx.DrawRectangle(cell.X, cell.Y, cell.Width, RowHeight, focusColor, 1f);
                break;

            case DataGridSelectionUnit.Column:
                if (_focusCol >= 0 && CellRect(0, _focusCol, contentArea) is { } c0)
                {
                    int rowsBottom = dataTop + RowCount * RowHeight - _scroller.Offset;
                    int height = Math.Max(0, Math.Min(dataTop + DataAreaHeight, rowsBottom) - dataTop);
                    ctx.DrawRectangle(c0.X, dataTop, c0.Width, height, focusColor, 1f);
                }
                break;
        }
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
        if (!CanEditColumn(column))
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
        ApplySelection(displayRow, col, ctrl: false, shift: false); // editing a cell selects it (Tab/F2 land)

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
                BeginInlineEdit(column);
                break;
            case EditorKind.Number:
                BeginNumberEdit(column);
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

    /// <summary>
    /// Press-based double-click detection. The router also delivers WM_LBUTTONDBLCLK to
    /// <see cref="Control.OnMouseDoubleClick"/>, but this path already sits behind every exclusion the
    /// body press applies (header, hosted controls, editors, checkbox glyphs, combo cells).
    /// </summary>
    private void HandleCellMouseDown(int displayRow, int col, bool ctrl = false, bool shift = false)
    {
        long now = Environment.TickCount64;
        bool isDouble = displayRow == _lastClickRow && col == _lastClickCol && now - _lastClickTick <= DoubleClickMs;

        _lastClickTick = now;
        _lastClickRow = displayRow;
        _lastClickCol = col;

        if (isDouble)
        {
            BeginEdit(displayRow, col);
            RowDoubleClicked?.Invoke(SourceIndex(displayRow));
            return;
        }

        if (_editing && !CommitEdit())
            return; // current edit vetoed → keep editor open, do not move focus or selection
        ApplySelection(displayRow, col, ctrl, shift);
        SetFocusedCell(displayRow, col);
        RowClicked?.Invoke(SourceIndex(displayRow));
    }

    /// <summary>
    /// Opens the Text editor: hosts a real <see cref="TextBox"/> on the painted path over the cell,
    /// so it looks like a normal framework text field (its own rounded themed box) while the hidden
    /// native EDIT supplies caret, clipboard, selection, and IME.
    /// </summary>
    private void BeginInlineEdit(DataGridColumn column)
    {
        object? item = EditItem(_editRow);
        if (item is null)
            return;

        _editColumn = column;
        column.EditedIn = this;
        _lastEditedNewValue = null;
        _editSeed = column.GetEditValue?.Invoke(item);

        string seed = _editSeed as string ?? _editSeed?.ToString() ?? "";

        // HostSurfaceOverride: detached-host stamp (host-surface seam) — the editor floats over a
        // cell on the grid's SurfaceBase plate, attached by OwnerWindow only.
        _editTextBox = new TextBox { Text = seed, HostSurfaceOverride = SurfaceLevel.Base };
        _editTextBox.Select(seed.Length, 0); // caret-to-end on edit entry, not the EDIT's default index 0
        _editTextBox.Submitted += OnInlineEditorSubmitted; // Enter
        _editTextBox.Cancelled += OnInlineEditorCancelled; // Esc
        _editTextBox.FocusLost += OnInlineEditorBlur; // click-away / focus change commits

        _editing = true;
        ShowInlineEditor(_editRow, _editCol);
    }

    /// <summary>
    /// Opens the Number editor: hosts a <see cref="NumberInput"/> over the cell through the editor
    /// host's composite path (a NumberInput is a composite Panel — it needs the grid's paint pass and
    /// mouse routing, not the native-EDIT arrange). Wires <see cref="DataGridColumn.NumberStep"/> /
    /// <see cref="DataGridColumn.NumberMin"/> / <see cref="DataGridColumn.NumberMax"/> into the
    /// control, per data.md's Number recipe — Up/Down arrow keys step (the control's own key
    /// handling, reached through the inner field's EDIT subclass while it holds OS focus). The commit
    /// reads the clamped <see cref="NumberInput.Value"/>, never text parsing.
    /// </summary>
    private void BeginNumberEdit(DataGridColumn column)
    {
        object? item = EditItem(_editRow);
        if (item is null)
            return;

        _editColumn = column;
        column.EditedIn = this;
        _lastEditedNewValue = null;
        _editSeed = column.GetEditValue?.Invoke(item);

        // HostSurfaceOverride: detached-host stamp (host-surface seam), same rule as BeginInlineEdit
        // above — stamped explicitly rather than left to InlineEditorHost.Open's `??=` fallback, so
        // the composite's plate is local, declared intent instead of a borrowed default.
        _editNumber = new NumberInput
        {
            ShowStepper = true, // data.md: the stepper is visible so the cell reads as a number field
            Step1 = column.NumberStep,
            Min = column.NumberMin,
            Max = column.NumberMax,
            Value = _editSeed is double d ? d : 0d, // ApplyValue clamps an out-of-bounds seed on open
            CharacterFilter = column.EditorCharacterFilter ?? NumericEditFilter(column.Decimals > 0),
            HostSurfaceOverride = SurfaceLevel.Base,
            SubmitConsumesEnter = true,
            CancelConsumesEscape = true,
        };
        _editNumber.Submitted += OnInlineEditorSubmitted; // Enter (the control's own commit runs first)
        _editNumber.Cancelled += OnInlineEditorCancelled; // Esc (after the control restores its snapshot)
        _editNumber.InputBox.FocusLost += OnInlineEditorBlur; // click-away / focus change commits

        _editing = true;
        ShowInlineEditor(_editRow, _editCol);
    }

    /// <summary>
    /// Default per-character allowlist for the Number editor's field: ASCII digits and a sign
    /// always; the decimal separator only for a float column. Both the culture separator and '.'
    /// are accepted — the commit parses invariant, so a culture whose separator is not '.' must
    /// still be able to type a parseable value. Control characters never reach the filter (see
    /// <see cref="TextBox.CharacterFilter"/>), so Backspace and clipboard chords keep working.
    /// </summary>
    internal static Func<char, bool> NumericEditFilter(bool allowDecimalSeparator) =>
        c =>
            char.IsAsciiDigit(c)
            || c is '-' or '+'
            || (
                allowDecimalSeparator && (c == '.' || CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator.Contains(c))
            );

    private void ShowInlineEditor(int displayRow, int col)
    {
        // The host renders the editor through its painted slot (headless-visible) and, under a real
        // window, focuses a TextBox editor's hidden EDIT; the composite NumberInput is focused
        // below. Without a rect the editor still exists for the commit pipeline.
        Control? editor = _editTextBox ?? (Control?)_editNumber;
        if (editor is not null && CellRect(displayRow, col, EditorContentArea) is { } rect)
        {
            EditorHost.Open(editor, rect);
            FocusCompositeEditor();
        }
        else
        {
            Invalidate();
        }
    }

    /// <summary>
    /// The host focuses only <see cref="TextBox"/> editors — which inner control of a composite
    /// takes focus is consumer knowledge (see <see cref="InlineEditorHost"/>). Arrange the NumberInput subtree
    /// first so the inner field's offscreen native EDIT exists (it is only created inside an
    /// arrange pass under a live owner window), then move keyboard focus into it so typing and
    /// arrow-key stepping work immediately. Headless both steps are inert.
    /// </summary>
    private void FocusCompositeEditor()
    {
        if (_editNumber is null)
            return;
        var rect = EditorHost.EditorRect;
        _editNumber.ArrangeOverride(new Rectangle(0, 0, rect.Width, rect.Height));
        _editNumber.Focus();
    }

    /// <summary>
    /// Re-asserts keyboard focus on the open editor's field from inside a mouse-down dispatch.
    /// The hosted editor lives outside the grid's child tree, so <c>InputRouter</c>'s hit resolves
    /// to the grid and its post-dispatch click focus would land there — blurring the field and
    /// committing the very session the press belongs to. Focusing the field during the dispatch
    /// makes the router record a redirect and leave the focus alone. <c>focusVisible: false</c>
    /// keeps the mouse modality ringless (§6) even when the session was opened from the keyboard.
    /// </summary>
    private void RefocusInlineEditorField()
    {
        // A composite decides which of its inner controls holds focus — the NumberInput's field is
        // the one its blur-commit is wired to (see BeginNumberEdit).
        Control? field = _editTextBox ?? _editNumber?.InputBox;
        if (field is not null)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(field, focusVisible: false);
    }

    private void OnInlineEditorSubmitted() => CommitEdit();

    private void OnInlineEditorCancelled() => CancelEdit();

    /// <summary>Editor lost focus (clicked away / focus moved elsewhere): commit Excel-style.</summary>
    private void OnInlineEditorBlur()
    {
        if (_editing && !EditorHost.IsOpening && !_committing)
            CommitEdit();
    }

    /// <summary>The source item under a display row (honors the active sort).</summary>
    private object? EditItem(int displayRow) =>
        _itemsSource is not null && displayRow >= 0 && displayRow < _itemsSource.Count
            ? _itemsSource[SourceIndex(displayRow)]
            : null;

    // A grid with nothing to edit is one Tab stop (data.md): a focused row alone must not keep Tab.
    protected internal override bool WantsTabKey =>
        _editing || _comboOpen || _dateOpen || (_focusRow >= 0 && HasAnyEditableColumn());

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
            if (CanEditColumn(Columns[c]))
                return (r, c);
        }
        return null;
    }

    /// <summary>
    /// Commits the open Text/Number editor: reads the value from the hosted control, fires
    /// <c>CellEditCommitting</c> (vetoable), writes via <c>SetValue</c>, closes, then fires
    /// <c>CellEdited</c>. Returns true if the editor closed (committed or no-change), false if a
    /// veto kept it open. A no-change edit closes silently. Re-entrant calls are ignored.
    /// </summary>
    private bool CommitEdit()
    {
        if (!_editing)
            return true; // nothing open
        if (_committing)
            return false; // re-entrant commit mid-flight → treat as blocked
        if (_editColumn is null || (_editTextBox is null && _editNumber is null))
        {
            CloseEditor();
            return true;
        }

        var column = _editColumn;
        object? item = EditItem(_editRow);
        if (item is null)
        {
            CloseEditor();
            return true;
        }

        object? newValue;
        if (_editNumber is not null)
        {
            // Flush mid-typed text through the control's own parse → clamp path (unparseable or
            // cleared text keeps the last committed value), then read the clamped Value — the
            // commit never parses field text itself.
            _editNumber.CommitInput();
            newValue = _editNumber.Value;
        }
        else
        {
            newValue = _editTextBox!.Text;
        }

        object? oldValue = _editSeed;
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
        if (_comboColumn is not null)
            _comboColumn.EditedIn = null;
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
        column.EditedIn = this;
        _comboRow = displayRow;
        _comboCol = col;
        _comboOpen = true;

        _comboList = new ListBox { ActivateOnClick = true }; // a single click on an option commits + closes
        foreach (var o in ComboOptions)
            _comboList.Items.Add(column.ComboLabel?.Invoke(o) ?? o?.ToString() ?? "");
        _comboList.SelectedIndex = ComboCurrentIndex();
        _comboList.ItemActivated += CommitComboSelection;

        var window = OwnerWindow ?? FindOwnerWindow();
        if (window is not null)
        {
            // Recreate per open. Reusing a cached popover that is still playing its close
            // animation rides Popover's _leaving fast-path, which keeps the previous cell's
            // content (stale hit-test list) and position. AttachTriggerEvents = false anchors
            // to this grid for positioning only — the grid's own clicks must not toggle it.
            if (_comboPopover is not null)
            {
                _comboPopover.Closed -= OnComboPopoverClosed;
                _comboPopover.Dispose();
            }
            _comboPopover = new Popover
            {
                AttachTriggerEvents = false,
                Target = this,
                Placement = PopoverPlacement.BottomStart,
                ContentPadding = Popover.NoContentPadding,
                DismissOnTriggerClick = false,
                HwndFreeOpenForTest = HwndFreeOverlayEditorsForTest,
            };
            _comboPopover.Closed += OnComboPopoverClosed;
            _comboPopover.Content = _comboList;
            _comboPopover.AnchorRect = CellRect(displayRow, col, EditorContentArea);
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
        column.EditedIn = this;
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
            // Recreate per open (see OpenComboEditor) so a reopen mid close-animation can't keep
            // the previous cell's calendar/position. AttachTriggerEvents = false: positioning-only
            // anchor so grid clicks don't toggle the calendar back open after it closes.
            if (_datePopover is not null)
            {
                _datePopover.Closed -= OnDatePopoverClosed;
                _datePopover.Dispose();
            }
            _datePopover = new Popover
            {
                AttachTriggerEvents = false,
                Target = this,
                Placement = PopoverPlacement.BottomStart,
                ContentPadding = Popover.NoContentPadding,
                DismissOnTriggerClick = false,
                HwndFreeOpenForTest = HwndFreeOverlayEditorsForTest,
            };
            _datePopover.Closed += OnDatePopoverClosed;
            _datePopover.Content = _dateCalendar;
            _datePopover.AnchorRect = CellRect(displayRow, col, EditorContentArea);
            _datePopover.IsOpen = true;
        }

        Invalidate();
    }

    private void OnCalendarDatePicked(DateTime? date)
    {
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
        if (_dateColumn is not null)
            _dateColumn.EditedIn = null;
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
            case 0x0D: // VK_RETURN — commit the highlighted (grid-focused) day
            case 0x09: // VK_TAB
                if (_dateCalendar is { } cal && cal.FocusedDate >= cal.MinDate && cal.FocusedDate <= cal.MaxDate)
                    CommitDate(cal.FocusedDate);
                else
                    CancelDateEditor();
                return;
            case 0x25: // Left
            case 0x27: // Right
            case 0x26: // Up
            case 0x28: // Down
            case 0x21: // PageUp
            case 0x22: // PageDown
            case 0x24: // Home
            case 0x23: // End
                // Arrows move the Calendar's grid focus only (7.6) — no selection, no commit.
                _dateCalendar?.OnKeyDown(keyCode);
                return;
        }
    }

    private void CancelEdit()
    {
        if (_editing)
            CloseEditor();
    }

    /// <summary>Cancels any in-flight edit because the row layout is about to change (sort/scroll/source), or because
    /// the grid or the edited column was locked.</summary>
    internal void CancelEditForLifecycle()
    {
        CancelEdit();
        CancelOverlayEditors();
    }

    /// <summary>Right-click / external focus change dismisses any open dropdown overlay.</summary>
    private void CommitEditOnFocusLoss()
    {
        // A real click on the open combo/date popover's own content (the option list, the calendar)
        // moves keyboard focus there via Popover.PressAndFocusChild BEFORE the matching mouse-up would
        // fire ItemActivated/CommitComboSelection — which reaches here as the grid losing focus. Popover
        // pushes its focus scope before that redirect (see InputRouter.PushFocusScope), so the scope on
        // top of the stack is already the popover the click landed in; cancelling here would close the
        // editor out from under the very click meant to commit it. Only an actual external focus change
        // (the scope is something else, or nothing) is a dismissal.
        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        var scope = router?.TopFocusScopeOwner;
        if (scope is not null && (ReferenceEquals(scope, _comboPopover) || ReferenceEquals(scope, _datePopover)))
            return;

        // The Text/Number editor lives in a captured popover that commits itself on click-away,
        // so the grid does not commit on its own focus loss (that would auto-close on begin-edit).
        CancelOverlayEditors();
    }

    private void CloseEditor()
    {
        _editing = false;
        _editorHost?.Close();
        if (_editTextBox is not null)
        {
            _editTextBox.FocusLost -= OnInlineEditorBlur;
            _editTextBox.Submitted -= OnInlineEditorSubmitted;
            _editTextBox.Cancelled -= OnInlineEditorCancelled;
            _editTextBox.Dispose(); // destroys the native EDIT child window
        }
        if (_editNumber is not null)
        {
            _editNumber.InputBox.FocusLost -= OnInlineEditorBlur;
            _editNumber.Submitted -= OnInlineEditorSubmitted;
            _editNumber.Cancelled -= OnInlineEditorCancelled;
            // Control.Dispose does not cascade to children — DisposeChildren destroys the inner
            // field's native EDIT (the same teardown ContainerControl.Remove would run).
            _editNumber.DisposeChildren();
            _editNumber.Dispose();
        }
        _editTextBox = null;
        _editNumber = null;
        if (_editColumn is not null)
            _editColumn.EditedIn = null;
        _editColumn = null;
        _editSeed = null;
        _editRow = _editCol = -1;
        Invalidate();
    }

    // ── Test seams ──
    internal (int Row, int Col)? FocusedCellForTest => _focusRow >= 0 ? (_focusRow, _focusCol) : null;

    internal void SetFocusedCellForTest(int row, int col) => SetFocusedCell(row, col);

    internal void MoveFocusForTest(int dRow, int dCol, bool shift = false) => MoveFocus(dRow, dCol, shift);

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

    internal string EditorTextForTest => _editTextBox?.Text ?? _editNumber?.InputBox.Text ?? "";

    internal TextBox? InlineEditorForTest => _editTextBox;

    internal NumberInput? NumberEditorForTest => _editNumber;

    internal InlineEditorHost? EditorHostForTest => _editorHost;

    internal void SetEditorTextForTest(string text)
    {
        if (_editTextBox is not null)
            _editTextBox.Text = text;
        else if (_editNumber is not null)
            _editNumber.InputBox.Text = text;
    }

    internal void SetEditorNumberForTest(double value)
    {
        if (_editNumber is not null)
            _editNumber.Value = value;
    }

    internal void CommitEditForTest() => CommitEdit();

    internal void CancelEditForTest() => CancelEdit();

    internal void LostFocusForTest() => OnLostFocus();

    internal object? EditedNewValueForTest => _lastEditedNewValue;

    internal bool IsComboOpenForTest => _comboOpen;
    internal string[] ComboOptionLabelsForTest =>
        _comboColumn is null ? [] : ComboOptions.Select(o => _comboColumn.ComboLabel?.Invoke(o) ?? o?.ToString() ?? "").ToArray();
    internal int ComboSelectedIndexForTest => ComboCurrentIndex();
    internal ListBox? ComboListForTest => _comboList;

    internal void ActivateComboOptionForTest(int index) => CommitComboSelection(index);

    internal bool IsDateOpenForTest => _dateOpen;
    internal Calendar? DateCalendarForTest => _dateCalendar;

    /// <summary>
    /// Routes the combo/date popovers' opens through <see cref="Popover.HwndFreeOpenForTest"/> (mirrors
    /// <see cref="ComboBox.EnableHwndFreeDropdownForTest"/>), so a test can drive the real open/commit/close
    /// pipeline — including <see cref="Popover"/>'s logical teardown — without a thread-affine popup HWND.
    /// Must be set before <see cref="BeginEditForTest"/> opens the editor; it only takes effect on the next
    /// <see cref="OpenComboEditor"/>/<see cref="OpenDateEditor"/> call, which is where the popover is built.
    /// </summary>
    internal bool HwndFreeOverlayEditorsForTest { get; set; }

    internal Popover? ComboPopoverForTest => _comboPopover;
    internal Popover? DatePopoverForTest => _datePopover;

    internal void PickDateForTest(DateTime date)
    {
        if (_dateCalendar is not null)
            _dateCalendar.SelectedDate = date; // fires SelectedDateChanged → OnCalendarDatePicked
    }
}
