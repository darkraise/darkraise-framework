namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using System.Linq;
using Darkraise.Win32UI.Graphics;

public class DataGridColumn
{
    public string Header { get; set; } = "";
    public int Width { get; set; } = 100;
    public int Flex { get; set; }
    public bool Sortable { get; set; } = true;

    /// <summary>
    /// The fewest characters of <see cref="Header"/> the column always shows: it is never laid out narrower than
    /// that prefix plus "…", fixed and <see cref="Flex"/> widths alike, and a header cut to fit keeps at least that
    /// many characters. 0 (the default) sets no floor.
    /// </summary>
    public int MinHeaderChars { get; set; }

    /// <summary>
    /// The narrowest a <see cref="Flex"/> column is laid out, in pixels, so its cells keep a readable part of their
    /// text; a grid whose floors are wider than it reports them in <see cref="DataGrid.ColumnsExtent"/>. 0 (the
    /// default) sets no floor beyond <see cref="MinHeaderChars"/>.
    /// </summary>
    public int MinWidth { get; set; }

    /// <summary>
    /// True for the grid-managed checkbox selection column (see <see cref="DataGrid.ShowSelectionColumn"/>).
    /// Drives its own checked set (<see cref="DataGrid.CheckedItems"/>) for bulk-action selection —
    /// independent of row selection, and not a bound-bool data editor. Set only by the grid.
    /// </summary>
    internal bool IsSelectionColumn { get; set; }

    public Func<object, string>? ValueGetter { get; set; }

    /// <summary>
    /// The text shown while the pointer rests on a cell of this column, such as the full value of a cell
    /// too narrow for it; null or empty shows none. Read each time a cell comes under the pointer.
    /// </summary>
    public Func<object, string?>? TooltipGetter { get; set; }

    /// <summary>
    /// Optional typed sort key. When set, sorting compares this value (via
    /// <see cref="IComparable"/>) instead of the rendered <see cref="ValueGetter"/> text,
    /// so numeric and date columns order numerically/chronologically rather than lexically.
    /// </summary>
    public Func<object, object?>? SortKey { get; set; }

    // A caller can replace or clear SortKey after construction. Only the original delegate has this typed equivalent.
    private Func<object, object?>? _factoryKey;
    private Func<object?, double?>? _numberReader;
    internal Func<object?, double?>? NumberReader => ReferenceEquals(SortKey, _factoryKey) ? _numberReader : null;

    /// <summary>Horizontal alignment of this column's cell content. Defaults to <see cref="DataGridColumnAlignment.Left"/>.</summary>
    public DataGridColumnAlignment Alignment { get; set; } = DataGridColumnAlignment.Left;

    /// <summary>
    /// Horizontal alignment of this column's header. When <c>null</c> (the default) the header
    /// follows <see cref="Alignment"/>.
    /// </summary>
    public DataGridColumnAlignment? HeaderAlignment { get; set; }

    /// <summary>The header's effective alignment: <see cref="HeaderAlignment"/> when set, else <see cref="Alignment"/>.</summary>
    public DataGridColumnAlignment EffectiveHeaderAlignment => HeaderAlignment ?? Alignment;

    /// <summary>
    /// Fluent helper: set cell alignment and (optionally) a distinct header alignment. Pass only
    /// <paramref name="cells"/> to align header and cells together. Returns the column for chaining.
    /// </summary>
    public DataGridColumn Aligned(DataGridColumnAlignment cells, DataGridColumnAlignment? header = null)
    {
        Alignment = cells;
        HeaderAlignment = header;
        return this;
    }

    public SortDirection? SortDirection { get; internal set; }

    /// <summary>Which inline editor this column opens. <see cref="EditorKind.None"/> = read-only.</summary>
    public EditorKind Editor { get; set; } = EditorKind.None;

    /// <summary>
    /// When true (the default), the column never enters edit mode even if it declares an
    /// editor. The typed editor factories (<see cref="Text{T}"/>, <see cref="Number{T}"/>,
    /// <see cref="Checkbox{T}"/>, <see cref="Combo{T,TOpt}"/>, <see cref="Date{T}"/>) flip
    /// this to <c>false</c>; set it back to <c>true</c> to lock an otherwise-editable column,
    /// which also closes an editor or dropdown that is open on it.
    /// </summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly == value)
                return;
            _isReadOnly = value;
            if (value)
                EditedIn?.CancelEditForLifecycle();
            PaintedIn?.Invalidate(); // a Combo cell, and any painter that asks Editable, looks different when locked
        }
    }

    private bool _isReadOnly = true;

    /// <summary>The grid that has an editor open on this column; null while there is none.</summary>
    internal DataGrid? EditedIn { get; set; }

    /// <summary>The grid that last painted this column; null until one does.</summary>
    internal DataGrid? PaintedIn { get; set; }

    /// <summary>Reads the typed value to seed the editor from the bound source item.</summary>
    public Func<object, object?>? GetEditValue { get; set; }

    /// <summary>Writes the committed value back to the bound source item.</summary>
    public Action<object, object?>? SetValue { get; set; }

    /// <summary>Options for a <see cref="EditorKind.Combo"/> column (used by the Combo editor plan).</summary>
    public IReadOnlyList<object>? ComboOptions { get; set; }

    /// <summary>Renders a combo option to display text; defaults to <c>ToString()</c>.</summary>
    public Func<object, string>? ComboLabel { get; set; }

    /// <summary>Decimal places for a <see cref="EditorKind.Number"/> column's display (used by the Number editor plan).</summary>
    public int Decimals { get; set; } = 2;

    /// <summary>Optional explicit numeric display format; overrides <see cref="Decimals"/> when set.</summary>
    public string? NumberFormat { get; set; }

    /// <summary>Increment applied by the <see cref="EditorKind.Number"/> editor's +/- steppers (and Up/Down keys).</summary>
    public double NumberStep { get; set; } = 1.0;

    /// <summary>Optional inclusive lower bound enforced by the Number editor's steppers.</summary>
    public double? NumberMin { get; set; }

    /// <summary>Optional inclusive upper bound enforced by the Number editor's steppers.</summary>
    public double? NumberMax { get; set; }

    /// <summary>
    /// Optional per-character allowlist for the Number editor's text field (see
    /// <see cref="TextBox.CharacterFilter"/>). When <c>null</c> the editor applies the default
    /// numeric allowlist: ASCII digits and a sign always, plus the decimal separator only when
    /// <see cref="Decimals"/> is positive — an integer column rejects the separator per keystroke.
    /// </summary>
    public Func<char, bool>? EditorCharacterFilter { get; set; }

    /// <summary>Lower bound for a <see cref="EditorKind.Date"/> column (used by the Date editor plan).</summary>
    public DateTime? MinDate { get; set; }

    /// <summary>Upper bound for a <see cref="EditorKind.Date"/> column (used by the Date editor plan).</summary>
    public DateTime? MaxDate { get; set; }

    /// <summary>
    /// A column accepts inline edits only when it opts in (<see cref="IsReadOnly"/> is
    /// <c>false</c>), declares an editor kind, can write the value back, and is not a
    /// custom-painted column.
    /// </summary>
    public bool Editable =>
        !IsReadOnly && Editor != EditorKind.None && SetValue is not null && CustomPaint is null && CellControl is null;

    /// <summary>
    /// Draws this column's cell content inside the grid's paint loop (clipped to the cell).
    /// When set, the grid paints the cell via this callback instead of text/checkbox, and the
    /// column is non-editable.
    /// </summary>
    public Action<DataGridCellPaintContext>? CustomPaint { get; set; }

    /// <summary>
    /// Draws this column's cell content at rest like <see cref="CustomPaint"/>, but WITHOUT disabling
    /// inline editing — unlike <see cref="CustomPaint"/>, it is not part of the <see cref="Editable"/>
    /// guard. An editable column (Text/Combo/…) can therefore render a custom face (a mono email, a role
    /// chip) at rest and still open its editor on double-click; the inline editor overlays this at edit
    /// time. Set at most one of <see cref="CustomPaint"/> / <see cref="DisplayPaint"/> per column.
    /// </summary>
    public Action<DataGridCellPaintContext>? DisplayPaint { get; set; }

    /// <summary>
    /// Handles a left-click inside one of this column's cells. Set
    /// <see cref="DataGridCellMouseContext.Handled"/> to suppress the grid's selection.
    /// </summary>
    public Action<DataGridCellMouseContext>? CustomClick { get; set; }

    /// <summary>
    /// Draws this column's HEADER cell content (a select-all checkbox, an icon, a button, a link, …)
    /// inside the grid header, clipped to the header cell. When set, the grid paints the header via
    /// this callback instead of the default header text + sort glyph.
    /// </summary>
    public Action<DataGridHeaderPaintContext>? HeaderPaint { get; set; }

    /// <summary>
    /// Handles a left-click inside this column's header cell. Set
    /// <see cref="DataGridHeaderMouseContext.Handled"/> to suppress the grid's default sort toggle
    /// (e.g. a select-all checkbox that should not also sort). Fires even on non-sortable columns.
    /// </summary>
    public Action<DataGridHeaderMouseContext>? HeaderClick { get; set; }

    /// <summary>
    /// Fluent helper: attach a custom header painter (and optional click handler) to this column.
    /// Chains onto any column factory, e.g.
    /// <c>DataGridColumn.Text&lt;T&gt;(...).WithCustomHeader(paint, onClick)</c>.
    /// </summary>
    public DataGridColumn WithCustomHeader(
        Action<DataGridHeaderPaintContext> paint,
        Action<DataGridHeaderMouseContext>? onClick = null
    )
    {
        HeaderPaint = paint;
        HeaderClick = onClick;
        return this;
    }

    /// <summary>
    /// A live control hosted in this column's header (a CheckBox, Button, or any custom control).
    /// When set, the grid renders it and routes mouse input to it — the consumer writes no render
    /// code and owns the instance + its events. Takes precedence over Header text, the sort glyph,
    /// and HeaderPaint/HeaderClick for this column.
    /// </summary>
    public Control? HeaderContent { get; set; }

    /// <summary>Fluent helper: host a control in this column's header. Returns the column.</summary>
    public DataGridColumn WithHeaderControl(Control control)
    {
        HeaderContent = control;
        return this;
    }

    /// <summary>
    /// A factory that builds the live control hosted in each of this column's cells — one instance
    /// per row item, built lazily on first render and owned by the grid (it disposes them when the
    /// row leaves the source or the grid is disposed). The grid renders the control through the full
    /// box-model pipeline and routes mouse input to it, so the consumer writes no paint code and may
    /// reuse any built-in control (a <c>Button</c>, <c>Badge</c>, <c>ProgressBar</c>, <c>CheckBox</c>, …).
    /// Takes precedence over the default text/checkbox rendering for this column. Because it realizes
    /// one control per row (not slot-virtualized), it suits bounded row counts; for very large
    /// datasets prefer <see cref="CustomPaint"/>.
    /// </summary>
    public Func<object, Control>? CellControl { get; set; }

    /// <summary>Fluent helper: host a control (built per row) in this column's cells. Returns the column.</summary>
    public DataGridColumn WithCellControl(Func<object, Control> factory)
    {
        CellControl = factory;
        return this;
    }

    /// <summary>
    /// Fluent helper: attach an at-rest display painter to an editable column — a custom cell face (mono
    /// email, role chip, …) that survives inline editing. Chains onto the editor factories, e.g.
    /// <c>DataGridColumn.Text&lt;T&gt;(...).WithDisplay(paint)</c>. Returns the column.
    /// </summary>
    public DataGridColumn WithDisplay(Action<DataGridCellPaintContext> paint)
    {
        DisplayPaint = paint;
        return this;
    }

    /// <summary>
    /// Declares a text-editing column bound to <typeparamref name="T"/>. The display
    /// value and the edit seed are the same string; <paramref name="set"/> writes the
    /// committed text back.
    /// </summary>
    public static DataGridColumn Text<T>(string header, Func<T, string> get, Action<T, string> set, int flex = 1)
        where T : class =>
        new()
        {
            Header = header,
            Flex = flex,
            Editor = EditorKind.Text,
            IsReadOnly = false,
            ValueGetter = o => o is T t ? get(t) : "",
            GetEditValue = o => o is T t ? get(t) : "",
            SetValue = (o, v) =>
            {
                if (o is T t)
                    set(t, v as string ?? "");
            },
        };

    /// <summary>
    /// Declares a boolean checkbox column bound to <typeparamref name="T"/>. The cell shows a
    /// checkbox glyph and toggles immediately; the column is fixed-width (no flex).
    /// </summary>
    public static DataGridColumn Checkbox<T>(string header, Func<T, bool> get, Action<T, bool> set, int width = 80)
        where T : class =>
        new()
        {
            Header = header,
            Flex = 0,
            Width = width,
            Editor = EditorKind.Checkbox,
            IsReadOnly = false,
            ValueGetter = o => o is T t ? (get(t) ? "1" : "0") : "0", // sortable key; the glyph is drawn, not this text
            SortKey = o => o is T t && get(t),
            GetEditValue = o => o is T t && get(t),
            SetValue = (o, v) =>
            {
                if (o is T t && v is bool b)
                    set(t, b);
            },
        };

    /// <summary>
    /// Declares a numeric (<see cref="double"/>) editing column bound to <typeparamref name="T"/>.
    /// The cell displays the value formatted via <paramref name="format"/> (or <paramref name="decimals"/>
    /// fixed places); the editor seeds with the round-trip value and commits the parsed <see cref="double"/>.
    /// </summary>
    public static DataGridColumn Number<T>(
        string header,
        Func<T, double> get,
        Action<T, double> set,
        int decimals = 2,
        string? format = null,
        double step = 1.0,
        double? min = null,
        double? max = null,
        int flex = 1
    )
        where T : class
    {
        var column = new DataGridColumn
        {
            Header = header,
            Flex = flex,
            Editor = EditorKind.Number,
            IsReadOnly = false,
            Decimals = decimals,
            NumberFormat = format,
            NumberStep = step,
            NumberMin = min,
            NumberMax = max,
            ValueGetter = o => o is T t ? get(t).ToString(format ?? "F" + decimals, CultureInfo.InvariantCulture) : "",
            SortKey = o => o is T t ? get(t) : null,
            GetEditValue = o => o is T t ? (object?)get(t) : null,
            SetValue = (o, v) =>
            {
                if (o is T t && v is double d)
                    set(t, d);
            },
        };
        column._factoryKey = column.SortKey;
        column._numberReader = o => o is T row ? get(row) : null;
        return column;
    }

    /// <summary>
    /// Declares a date-editing column bound to <typeparamref name="T"/>. The cell shows the
    /// formatted date; editing opens a calendar (bounded by <paramref name="min"/>/<paramref name="max"/>)
    /// and commits the picked <see cref="DateTime"/>.
    /// </summary>
    public static DataGridColumn Date<T>(
        string header,
        Func<T, DateTime> get,
        Action<T, DateTime> set,
        DateTime? min = null,
        DateTime? max = null,
        string? format = null,
        int flex = 1
    )
        where T : class =>
        new()
        {
            Header = header,
            Flex = flex,
            Editor = EditorKind.Date,
            IsReadOnly = false,
            MinDate = min,
            MaxDate = max,
            ValueGetter = o => o is T row ? get(row).ToString(format ?? "d", CultureInfo.InvariantCulture) : "",
            SortKey = o => o is T row ? get(row) : null,
            GetEditValue = o => o is T row ? (object?)get(row) : null,
            SetValue = (o, v) =>
            {
                if (o is T row && v is DateTime d)
                    set(row, d);
            },
        };

    /// <summary>
    /// Declares a custom-painted column bound to <typeparamref name="T"/>. The cell is drawn by
    /// <paramref name="paint"/>; pass <paramref name="text"/> to enable sorting, copy, and the
    /// context-menu value, and <paramref name="onClick"/> to handle in-cell clicks. Custom
    /// columns are never editable.
    /// </summary>
    public static DataGridColumn Custom<T>(
        string header,
        Action<DataGridCellPaintContext> paint,
        Func<T, string>? text = null,
        Action<DataGridCellMouseContext>? onClick = null,
        int width = 100,
        int flex = 0,
        bool sortable = true
    )
        where T : class =>
        new()
        {
            Header = header,
            Width = width,
            Flex = flex,
            Sortable = sortable && text is not null,
            ValueGetter = text is null ? null : o => o is T t ? text(t) : "",
            CustomPaint = paint,
            CustomClick = onClick,
        };

    /// <summary>
    /// Declares a column bound to <typeparamref name="T"/> that hosts a live control in every cell,
    /// built once per row by <paramref name="build"/>. The grid renders and routes input to the
    /// control, so no paint code is needed — wire the control's own events inside the factory. Pass
    /// <paramref name="text"/> to enable sorting, copy, and the context-menu value. The column is
    /// never editable.
    /// </summary>
    public static DataGridColumn Hosted<T>(
        string header,
        Func<T, Control> build,
        Func<T, string>? text = null,
        int width = 100,
        int flex = 0,
        bool sortable = true
    )
        where T : class =>
        new()
        {
            Header = header,
            Width = width,
            Flex = flex,
            Sortable = sortable && text is not null,
            ValueGetter = text is null ? null : o => o is T t ? text(t) : "",
            CellControl = o => build((T)o),
        };

    /// <summary>
    /// Declares a dropdown column bound to <typeparamref name="T"/> whose value is chosen from a
    /// fixed list of <typeparamref name="TOpt"/> options. The cell displays the current option's
    /// label; editing opens a dropdown and commits the picked option.
    /// </summary>
    public static DataGridColumn Combo<T, TOpt>(
        string header,
        Func<T, TOpt> get,
        Action<T, TOpt> set,
        IReadOnlyList<TOpt> options,
        Func<TOpt, string>? label = null,
        int flex = 1
    )
        where T : class
    {
        string LabelOf(TOpt o) => label is not null ? label(o) : o?.ToString() ?? "";
        int OptionIndex(TOpt value)
        {
            for (var i = 0; i < options.Count; i++)
            {
                if (EqualityComparer<TOpt>.Default.Equals(options[i], value))
                    return i;
            }
            return -1;
        }
        var column = new DataGridColumn
        {
            Header = header,
            Flex = flex,
            Editor = EditorKind.Combo,
            IsReadOnly = false,
            ComboOptions = options.Cast<object>().ToList(),
            ComboLabel = o => o is TOpt t ? LabelOf(t) : o?.ToString() ?? "",
            ValueGetter = o => o is T row ? LabelOf(get(row)) : "",
            SortKey = o => o is T row ? OptionIndex(get(row)) : -1,
            GetEditValue = o => o is T row ? (object?)get(row) : null,
            SetValue = (o, v) =>
            {
                if (o is T row && v is TOpt sel)
                    set(row, sel);
            },
        };
        // A consumer chains WithDisplay(...) AFTER this factory returns, so the assignment below is
        // simply overwritten by theirs (last write wins) — it never needs an is-null guard.
        column.DisplayPaint = c => PaintComboTriggerFace(c, column);
        return column;
    }

    // Default DisplayPaint for Combo columns: reproduces ComboBox's own trigger chrome (bordered
    // box + chevron, ComboBox.cs ComputeBoxStyle/OnPaintContent) so a combo cell reads as a combo
    // at rest instead of plain text. DisplayPaint REPLACES the grid's default text render (see
    // DataGrid.DrawRows), so this also has to draw the option label itself or the cell goes blank.
    private static void PaintComboTriggerFace(DataGridCellPaintContext c, DataGridColumn column)
    {
        var tokens = c.Tokens;
        float x = c.Bounds.X + c.Padding;
        // Inset top/bottom by SpacingXs so the trigger box reads as a floating control instead of
        // filling the row edge to edge (DataGrid-2). No minimum-height floor: RowHeight defaults to
        // 36 and is never density-scaled, while SpacingXs only ranges 4 (Compact/Comfortable) to 5
        // (Spacious) — the shortest box any shipped Combo column ever produces is Spacious's
        // 36 - 2*5 = 26px, far clear of the 16px chevron. A floor here would guard a case nothing in
        // the framework can reach.
        float y = c.Bounds.Y + tokens.SpacingXs;
        float w = c.Bounds.Width - c.Padding * 2;
        float h = c.Bounds.Height - tokens.SpacingXs * 2;
        if (w <= 0)
            return;

        // D8: a read-only combo is still a static painter with no per-control opacity layer to ride,
        // so it steps one rung further down the SAME muted ladder the editable face already uses
        // (Border → BorderSubtle, ForegroundMuted → ForegroundSubtle) instead of DisabledOpacity. The
        // option label stays at full Foreground — only the interactive-looking chrome dims.
        // c.Editable is the grid+column gate (DataGrid.CanEditColumn), not just column.IsReadOnly — a
        // grid-level lock mutes the face even when the column itself still opts in.
        var borderColor = c.Editable ? tokens.Border : tokens.BorderSubtle;
        var chevronColor = c.Editable ? tokens.ForegroundMuted : tokens.ForegroundSubtle;

        c.Context.DrawRoundedRect(x, y, w, h, tokens.RadiusMd, borderColor);

        const float iconSize = 16f;
        float padding = tokens.SpacingSm;
        float iconX = x + w - padding - 2 - iconSize;
        float iconY = y + (h - iconSize) / 2f;
        IconPainter.Stroke(c.Context, IconKind.ChevronDown, iconX, iconY, iconSize, chevronColor);

        var text = column.ValueGetter?.Invoke(c.RowItem) ?? "";
        float textX = x + padding + 2;
        float textW = iconX - padding - textX;
        // Normal foreground regardless of selection (matches the grid's own default text render —
        // Primary.Foreground would be unreadable on the lighter selection tint).
        ThemeRenderer.DrawText(
            c.Context,
            text,
            tokens.Foreground,
            textX,
            y,
            textW,
            h,
            tokens.FontSizeMd,
            tokens.FontWeightNormal,
            hAlign: 0,
            vAlign: 1
        );
    }
}

public enum SortDirection
{
    Ascending,
    Descending,
}

/// <summary>Horizontal alignment of a <see cref="DataGridColumn"/>'s header and cell content.</summary>
public enum DataGridColumnAlignment
{
    Left,
    Center,
    Right,
}
