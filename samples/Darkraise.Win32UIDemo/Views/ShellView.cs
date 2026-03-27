using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class ShellView : ViewBase<ShellViewModel>
{
    protected override Control BuildView(ShellViewModel vm)
    {
        var pages = new[]
        {
            "Theming", "Typography", "Buttons", "Inputs", "Selection",
            "Data", "Navigation", "Icons", "Animation", "Dialogs", "Misc",
        };

        var sidebar = View.ListBox()
            .Items(pages)
            .SelectedIndex(0)
            .OnSelectionChanged(idx => _ = vm.NavigateTo(idx))
            .Width(180)
            .Build();
        DockLayout.SetDockPosition(sidebar, DockPosition.Left);

        var contentHost = new Panel
        {
            Name = "ContentHost",
            Layout = new StackLayout(Orientation.Vertical),
        };
        DockLayout.SetDockPosition(contentHost, DockPosition.Fill);

        return View.Dock(sidebar, contentHost);
    }
}
