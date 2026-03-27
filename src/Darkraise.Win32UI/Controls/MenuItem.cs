namespace Darkraise.Win32UI.Controls;

using System.Windows.Input;

public class MenuItem
{
    public string Text { get; set; } = "";
    public IconKind? Icon { get; set; }
    public string? ShortcutText { get; set; }
    public ICommand? Command { get; set; }
    public object? CommandParameter { get; set; }
    public List<MenuItem> Children { get; } = [];
    public bool IsSeparator { get; set; }
    public bool IsEnabled { get; set; } = true;

    public bool HasChildren => Children.Count > 0;

    public static MenuItem Separator() => new() { IsSeparator = true };
}
