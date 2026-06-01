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
}

public enum SortDirection
{
    Ascending,
    Descending,
}
