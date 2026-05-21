using System.ComponentModel;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class ShellView : ViewBase<ShellViewModel>, ITitleBarProvider
{
    private Panel? _contentHost;
    private Panel? _titleBar;
    private readonly List<NavRow> _rows = [];
    private int _activeIndex;

    Control? ITitleBarProvider.GetTitleBar() => _titleBar;
    int ITitleBarProvider.GetTitleBarHeight() => 40;

    protected override Control BuildView(ShellViewModel vm)
    {
        // ── Custom title bar (mounted into Window.TitleBar by the bootstrapper) ──
        // BrandLogo + window title on the left, ThemeSwitcher on the right.
        _titleBar = new Panel
        {
            Surface = SurfaceLevel.Header,
            Padding = new Padding(12, 4),
        };
        var titlebarLayout = new DockLayout();
        var brand = new BrandLogo { Name = "Darkraise Win32UI", Initial = "D", Width = 220 };
        var themeSwitcher = new ThemeSwitcher();
        titlebarLayout.SetDockPosition(brand, DockPosition.Left);
        titlebarLayout.SetDockPosition(themeSwitcher, DockPosition.Right);
        _titleBar.Layout = titlebarLayout;
        _titleBar.Add(brand);
        _titleBar.Add(themeSwitcher);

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

        // ── Body dock: sidebar Left, content Fill (titlebar lives in Window.TitleBar) ──
        var bodyLayout = new DockLayout();
        bodyLayout.SetDockPosition(sidebarScroll, DockPosition.Left);
        bodyLayout.SetDockPosition(_contentHost, DockPosition.Fill);
        var body = View.Dock(bodyLayout, sidebarScroll, _contentHost);

        if (vm.ActiveItem is not null)
            OnViewModelPropertyChanged(vm, new PropertyChangedEventArgs(nameof(vm.ActiveItem)));

        return body;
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
