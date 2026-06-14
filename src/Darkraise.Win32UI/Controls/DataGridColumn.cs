namespace Darkraise.Win32UI.Controls;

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

    /// <summary>Lower bound for a <see cref="EditorKind.Date"/> column (used by the Date editor plan).</summary>
    public DateTime? MinDate { get; set; }

    /// <summary>Upper bound for a <see cref="EditorKind.Date"/> column (used by the Date editor plan).</summary>
    public DateTime? MaxDate { get; set; }

    /// <summary>
    /// A column accepts inline edits only when it declares an editor kind, can write the
    /// value back, and is not a custom-template column.
    /// </summary>
    public bool Editable => Editor != EditorKind.None && SetValue is not null && TemplateFactory is null;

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
            ValueGetter = o => o is T t ? get(t) : "",
            GetEditValue = o => o is T t ? get(t) : "",
            SetValue = (o, v) =>
            {
                if (o is T t)
                    set(t, v as string ?? "");
            },
        };
}

public enum SortDirection
{
    Ascending,
    Descending,
}
