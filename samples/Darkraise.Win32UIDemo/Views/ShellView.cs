using System.ComponentModel;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class ShellView : ViewBase<ShellViewModel>
{
    private Panel? _contentHost;
    private readonly List<NavRow> _rows = [];
    private int _activeIndex;

    protected override Control BuildView(ShellViewModel vm)
    {
        // Scrollable sidebar with icon + label rows — mirrors the web template's
        // SidebarNav. Selected row uses primary-tinted background; others fade
        // on hover.
        var sidebarStack = new Panel
        {
            Padding = new Padding(8, 12),
            Layout = new StackLayout(Orientation.Vertical, 2),
        };

        for (int i = 0; i < vm.Pages.Count; i++)
        {
            var page = vm.Pages[i];
            var row = new NavRow(page.Icon, page.Name);
            int captured = i;
            row.Click += () => SelectIndex(vm, captured);
            _rows.Add(row);
            sidebarStack.Add(row);
        }
        if (_rows.Count > 0) _rows[0].IsActive = true;

        var sidebarScroll = new ScrollViewer();
        sidebarScroll.Add(sidebarStack);

        // Sticky theme bar at the bottom of the sidebar — always visible so
        // reviewers can flip mode/accent without leaving the current page.
        var themeBar = new ShellThemeBar();

        // Sidebar column = scrollable nav rows + theme bar footer, stacked
        // vertically inside a 220-wide DockLayout strip.
        var sidebarColumn = new Panel { Width = 220, Padding = new Padding(0) };
        var sidebarDock = new DockLayout();
        sidebarDock.SetDockPosition(themeBar, DockPosition.Bottom);
        sidebarDock.SetDockPosition(sidebarScroll, DockPosition.Fill);
        sidebarColumn.Layout = sidebarDock;
        sidebarColumn.Add(themeBar);
        sidebarColumn.Add(sidebarScroll);

        _contentHost = new Panel
        {
            Name = "ContentHost",
        };

        vm.PropertyChanged += OnViewModelPropertyChanged;

        var dockLayout = new DockLayout();
        dockLayout.SetDockPosition(sidebarColumn, DockPosition.Left);
        dockLayout.SetDockPosition(_contentHost, DockPosition.Fill);
        var root = View.Dock(dockLayout, sidebarColumn, _contentHost);

        if (vm.ActiveItem is not null)
            OnViewModelPropertyChanged(vm, new PropertyChangedEventArgs(nameof(vm.ActiveItem)));

        return root;
    }

    private void SelectIndex(ShellViewModel vm, int index)
    {
        if (index == _activeIndex) return;
        _rows[_activeIndex].IsActive = false;
        _activeIndex = index;
        _rows[_activeIndex].IsActive = true;
        _ = vm.NavigateTo(index);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShellViewModel.ActiveItem) || _contentHost is null)
            return;

        while (_contentHost.Children.Count > 0)
            _contentHost.Remove(_contentHost.Children[0]);

        if (ViewModel.ActiveItem is { } activeVm)
        {
            var childView = DataTemplateBinder.CreateViewForModel(activeVm);
            if (childView is null)
            {
                childView = new Label { Text = $"{activeVm.GetType().Name} — view not found" };
            }
            _contentHost.Add(childView);
            InvalidateTree(_contentHost);
        }
    }

    private static void InvalidateTree(Control control)
    {
        control.Invalidate();
        if (control is ContainerControl container)
            foreach (var child in container.Children)
                InvalidateTree(child);
    }
}
