namespace Darkraise.Win32UI.Controls;

public class TabItem
{
    public string Header { get; set; } = "";
    public Control? Content { get; set; }
    public Func<Control>? ContentFactory { get; set; }

    public TabItem() { }
    public TabItem(string header, Control content) { Header = header; Content = content; }
    public TabItem(string header, Func<Control> factory) { Header = header; ContentFactory = factory; }

    internal Control GetOrCreateContent()
    {
        Content ??= ContentFactory?.Invoke();
        return Content!;
    }
}
