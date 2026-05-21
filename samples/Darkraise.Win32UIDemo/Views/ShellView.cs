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
        // ── In-client titlebar (top strip below the native caption) ──
        // BrandLogo on the left, ThemeSwitcher button on the right.
        var titlebar = new Panel
        {
            Surface = SurfaceLevel.Header,
            Padding = new Padding(12, 4),
            Height = 48,
        };
        var titlebarLayout = new DockLayout();
        var brand = new BrandLogo { Name = "Darkraise Win32UI", Initial = "D", Width = 220 };
        var themeSwitcher = new ThemeSwitcher();
        titlebarLayout.SetDockPosition(brand, DockPosition.Left);
        titlebarLayout.SetDockPosition(themeSwitcher, DockPosition.Right);
        titlebar.Layout = titlebarLayout;
        titlebar.Add(brand);
        titlebar.Add(themeSwitcher);

        // ── Sidebar (icon + label rows, scrollable) ──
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

        var sidebarScroll = new ScrollViewer { Width = 220 };
        sidebarScroll.Add(sidebarStack);

        // ── Content host (active page goes here) ──
        _contentHost = new Panel { Name = "ContentHost" };

        vm.PropertyChanged += OnViewModelPropertyChanged;

        // ── Outer dock: titlebar Top, sidebar Left, content Fill ──
        var rootLayout = new DockLayout();
        rootLayout.SetDockPosition(titlebar, DockPosition.Top);
        rootLayout.SetDockPosition(sidebarScroll, DockPosition.Left);
        rootLayout.SetDockPosition(_contentHost, DockPosition.Fill);
        var root = View.Dock(rootLayout, titlebar, sidebarScroll, _contentHost);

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
                childView = new Label { Text = $"{activeVm.GetType().Name} — view not found" };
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
