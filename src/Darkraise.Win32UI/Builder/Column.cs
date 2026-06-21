namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static class Column
{
    public static DataGridColumn Text(string header, Func<object, string> getter) =>
        new() { Header = header, ValueGetter = getter };

    public static DataGridColumn Text(string header, Func<object, string> getter, int width) =>
        new()
        {
            Header = header,
            ValueGetter = getter,
            Width = width,
        };

    public static DataGridColumn Flex(string header, Func<object, string> getter, int flex = 1) =>
        new()
        {
            Header = header,
            ValueGetter = getter,
            Flex = flex,
        };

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
