using System.Collections.ObjectModel;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.AutomationHelper.Models;

public class ElementTreeItem
{
    public string? Name { get; init; }
    public ElementRole Role { get; init; }
    public string RoleText { get; init; } = "";
    public string? Value { get; init; }
    public string? Description { get; init; }
    public ElementState State { get; init; }
    public string? DefaultAction { get; init; }
    public AutoRect Rect { get; init; }
    public ObservableCollection<ElementTreeItem> Children { get; } = [];

    public string Display
    {
        get
        {
            var name = string.IsNullOrEmpty(Name) ? "" : $" \"{TruncateText(Name, 40)}\"";
            return $"{RoleText}{name}";
        }
    }

    static string TruncateText(string text, int maxLength) => text.Length <= maxLength ? text : text[..maxLength] + "...";
}
