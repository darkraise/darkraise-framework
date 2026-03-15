using System.Collections.ObjectModel;
using Darkraise.Automation.Windows;

namespace Darkraise.AutomationHelper.Models;

public class WindowTreeItem
{
    public WindowHandle Window { get; init; }
    public string Title { get; init; } = "";
    public string ClassName { get; init; } = "";
    public string ProgramName { get; init; } = "";
    public uint ProcessId { get; init; }
    public bool IsVisible { get; init; }
    public ObservableCollection<WindowTreeItem> Children { get; } = [];

    public string Display => string.IsNullOrEmpty(Title)
        ? $"[{ClassName}] ({ProgramName})"
        : $"\"{TruncateText(Title, 50)}\" [{ClassName}]";

    static string TruncateText(string text, int maxLength)
        => text.Length <= maxLength ? text : text[..maxLength] + "...";
}
