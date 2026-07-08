namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Static factory for <see cref="DataGridColumn"/> definitions used with DataGridBuilder.Columns.</summary>
public static class Column
{
    /// <summary>Creates an auto-width text column; the getter extracts the cell text from a row item.</summary>
    public static DataGridColumn Text(string header, Func<object, string> getter) =>
        new() { Header = header, ValueGetter = getter };

    /// <summary>Creates a fixed-width text column.</summary>
    public static DataGridColumn Text(string header, Func<object, string> getter, int width) =>
        new()
        {
            Header = header,
            ValueGetter = getter,
            Width = width,
        };

    /// <summary>Creates a column that shares leftover width proportionally to its flex weight.</summary>
    public static DataGridColumn Flex(string header, Func<object, string> getter, int flex = 1) =>
        new()
        {
            Header = header,
            ValueGetter = getter,
            Flex = flex,
        };

    /// <summary>Creates a custom-painted column; <paramref name="text"/> enables sorting and
    /// <paramref name="onClick"/> receives cell mouse clicks.</summary>
    public static DataGridColumn Custom(
        string header,
        Action<DataGridCellPaintContext> paint,
        Func<object, string>? text = null,
        Action<DataGridCellMouseContext>? onClick = null,
        int width = 100,
        int flex = 0
    ) =>
        new()
        {
            Header = header,
            Width = width,
            Flex = flex,
            Sortable = text is not null,
            ValueGetter = text,
            CustomPaint = paint,
            CustomClick = onClick,
        };
}
