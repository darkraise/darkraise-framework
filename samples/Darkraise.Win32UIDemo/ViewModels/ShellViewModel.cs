using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;

namespace Darkraise.Win32UIDemo.ViewModels;

[RootViewModel]
public class ShellViewModel : AppShellViewModel
{
    public ShellViewModel()
    {
        var ordered = ComponentDemos
            .All.OrderByDescending(e => e.Name == "Theme")
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in ordered)
        {
            var captured = entry;
            AddControlPage(captured.Name, captured.Name, captured.Icon, captured.Build, captured.Category);
        }

        BottomPanel = new DockPane
        {
            Edge = DockEdge.Bottom,
            Extent = 40,
            Content = new Label { Text = "  Persistent status bar — stays across page navigation.", Wrap = false },
        };
    }
}
