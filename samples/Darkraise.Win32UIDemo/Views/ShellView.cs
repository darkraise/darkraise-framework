using System.ComponentModel;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class ShellView : ViewBase<ShellViewModel>
{
    private Panel? _contentHost;

    protected override Control BuildView(ShellViewModel vm)
    {
        var pages = new[]
        {
            "Theming", "Typography", "Buttons", "Inputs", "Selection",
            "Data", "Navigation", "Tabs", "Icons", "Animation", "Dialogs", "Popover", "Cards", "ScrollViewer", "Misc",
        };

        var sidebar = View.ListBox()
            .Items(pages)
            .SelectedIndex(0)
            .OnSelectionChanged(idx => _ = vm.NavigateTo(idx))
            .Width(180)
            .Build();
        sidebar.ShowBorder = false;

        _contentHost = new Panel
        {
            Name = "ContentHost",
        };

        // When ActiveItem changes on the conductor, swap the content view
        vm.PropertyChanged += OnViewModelPropertyChanged;

        var dockLayout = new DockLayout();
        dockLayout.SetDockPosition(sidebar, DockPosition.Left);
        dockLayout.SetDockPosition(_contentHost, DockPosition.Fill);
        var root = View.Dock(dockLayout, sidebar, _contentHost);

        // Trigger initial content load after a short delay (after handle creation)
        if (vm.ActiveItem is not null)
            OnViewModelPropertyChanged(vm, new PropertyChangedEventArgs(nameof(vm.ActiveItem)));

        return root;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShellViewModel.ActiveItem) || _contentHost is null)
            return;

        // Clear old content
        while (_contentHost.Children.Count > 0)
            _contentHost.Remove(_contentHost.Children[0]);

        // Create view for the new active ViewModel
        if (ViewModel.ActiveItem is { } activeVm)
        {
            var childView = DataTemplateBinder.CreateViewForModel(activeVm);
            if (childView is null)
            {
                // Fallback: show a label with the ViewModel name
                childView = new Label
                {
                    Text = $"{activeVm.GetType().Name} — view not found",
                };
            }

            // Add to content host — ContainerControl auto-fills when no Layout is set
            _contentHost.Add(childView);

            // Force repaint of entire content area to prevent border artifacts
            InvalidateTree(_contentHost);
        }
    }

    private static void InvalidateTree(Control control)
    {
        control.Invalidate();
        if (control is ContainerControl container)
        {
            foreach (var child in container.Children)
                InvalidateTree(child);
        }
    }
}
