namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using System.Linq;

public class DataGridColumn
{
    public string Header { get; set; } = "";
    public int Width { get; set; } = 100;
    public int Flex { get; set; }
    public bool Sortable { get; set; } = true;
    public Func<object, string>? ValueGetter { get; set; }
    public Func<object, Control>? TemplateFactory { get; set; }

    public SortDirection? SortDirection { get; internal set; }

    /// <summary>Which inline editor this column opens. <see cref="EditorKind.None"/> = read-only.</summary>
    public EditorKind Editor { get; set; } = EditorKind.None;

    /// <summary>
    /// When true (the default), the column never enters edit mode even if it declares an
    /// editor. The typed editor factories (<see cref="Text{T}"/>, <see cref="Number{T}"/>,
    /// <see cref="Checkbox{T}"/>, <see cref="Combo{T,TOpt}"/>, <see cref="Date{T}"/>) flip
    /// this to <c>false</c>; set it back to <c>true</c> to lock an otherwise-editable column.
    /// </summary>
    public bool IsReadOnly { get; set; } = true;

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

    /// <summary>Lower bound for a <see cref="EditorKind.Date"/> column (used by the Date editor plan).</summary>
    public DateTime? MinDate { get; set; }

    /// <summary>Upper bound for a <see cref="EditorKind.Date"/> column (used by the Date editor plan).</summary>
    public DateTime? MaxDate { get; set; }

    /// <summary>
    /// A column accepts inline edits only when it opts in (<see cref="IsReadOnly"/> is
    /// <c>false</c>), declares an editor kind, can write the value back, and is not a
    /// custom-template column.
    /// </summary>
    public bool Editable => !IsReadOnly && Editor != EditorKind.None && SetValue is not null && TemplateFactory is null;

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
        where T : class =>
        new()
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
            GetEditValue = o => o is T t ? (object?)get(t) : null,
            SetValue = (o, v) =>
            {
                if (o is T t && v is double d)
                    set(t, d);
            },
        };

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
            GetEditValue = o => o is T row ? (object?)get(row) : null,
            SetValue = (o, v) =>
            {
                if (o is T row && v is DateTime d)
                    set(row, d);
            },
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
        return new DataGridColumn
        {
            Header = header,
            Flex = flex,
            Editor = EditorKind.Combo,
            IsReadOnly = false,
            ComboOptions = options.Cast<object>().ToList(),
            ComboLabel = o => o is TOpt t ? LabelOf(t) : o?.ToString() ?? "",
            ValueGetter = o => o is T row ? LabelOf(get(row)) : "",
            GetEditValue = o => o is T row ? (object?)get(row) : null,
            SetValue = (o, v) =>
            {
                if (o is T row && v is TOpt sel)
                    set(row, sel);
            },
        };
    }
}

public enum SortDirection
{
    Ascending,
    Descending,
}
