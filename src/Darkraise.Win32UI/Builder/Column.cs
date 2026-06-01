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
}
