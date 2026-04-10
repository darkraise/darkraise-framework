namespace Darkraise.Win32UI.Controls.Tabs;

using Darkraise.Win32UI.Controls;

public sealed class TabItem
{
    public string Header { get; init; } = "";
    public IconKind? Icon { get; init; }
    public string? Badge { get; init; }
    public string? Tooltip { get; init; }
    public bool IsClosable { get; init; }
    public bool IsEnabled { get; init; } = true;

    public Control? Content { get; init; }
    public Func<Control>? ContentFactory { get; init; }

    public Func<TabItem, Control>? HeaderTemplate { get; init; }

    public TabItem() { }

    public TabItem(string header)
    {
        Header = header;
    }

    public TabItem(string header, Control content)
    {
        Header = header;
        Content = content;
    }

    public TabItem(string header, Func<Control> contentFactory)
    {
        Header = header;
        ContentFactory = contentFactory;
    }
}
