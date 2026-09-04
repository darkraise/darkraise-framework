namespace Darkraise.Win32UI.Controls.Tabs;

using Darkraise.Win32UI.Controls;

public sealed class TabItem
{
    public string Header { get; set; } = "";
    public IconKind? Icon { get; init; }

    /// <summary>Settable, like <see cref="Header"/>: a badge usually counts or classifies something
    /// that changes while the tab is open, and an init-only one could only ever show its opening
    /// value.</summary>
    public string? Badge { get; set; }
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
