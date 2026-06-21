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
    private readonly List<SidebarItem> _items = [];
    private int _activeIndex;

    public WindowTitleBar CreateTitleBar()
    {
        var titleBar = new WindowTitleBar { Title = "Darkraise Win32UI", TitleVisible = true };

        // Brand icon on the left of the title text.
        titleBar.Icon = new Icon
        {
            Kind = IconKind.Sparkles,
            IconSize = 18,
            Color = ThemeColor.Primary,
        };

        // ThemeSwitcher anchored to the right of the free-form content slot.
        var rightContent = new Panel { Padding = new Padding(4, 0) };
        var rightLayout = new DockLayout();
        var themeSwitcher = new ThemeSwitcher();
        rightLayout.SetDockPosition(themeSwitcher, DockPosition.Right);
        rightContent.Layout = rightLayout;
        rightContent.Add(themeSwitcher);
        titleBar.Content = rightContent;

        return titleBar;
    }

    public void ConfigureChrome(WindowChrome chrome)
    {
        chrome.TitleBarHeight = 40;
        chrome.ResizeBorderThickness = 6;
    }

    protected override Control BuildView(ShellViewModel vm)
    {
        // ── Sidebar: dedicated framework control whose items are grouped into
        // labelled sections by category. Sections are created lazily in first-seen
        // order — "Components" first (the pinned Theme page leads the list), then
        // "Layout" for the primitives + panels. _items stays indexed by page index
        // so SelectIndex / active tracking are unaffected by the grouping.
        var sidebar = new Sidebar { ExpandedWidth = 240 };
        var sections = new Dictionary<string, SidebarSection>();
        for (int i = 0; i < vm.Pages.Count; i++)
        {
            var page = vm.Pages[i];
            if (!sections.TryGetValue(page.Category, out var section))
            {
                section = sidebar.AddSection(page.Category);
                sections[page.Category] = section;
            }
            var item = section.AddItem(page.Icon, page.Name);
            int captured = i;
            item.Click += () => SelectIndex(vm, captured);
            _items.Add(item);
        }
        if (_items.Count > 0)
            _items[0].IsActive = true;

        // Footer slot: a Settings item that collapses to a centered icon like
        // the section items above it.
        var settings = new SidebarItem(IconKind.Settings, "Settings");
        settings.Click += () => Toast.Show(settings, "Settings is just a demo item.", SemanticVariant.Info);
        sidebar.Footer = settings;

        // ── Content host (active page goes here) ──
        _contentHost = new Panel { Name = "ContentHost" };

        vm.PropertyChanged += OnViewModelPropertyChanged;

        // ── Outer dock: sidebar Left, content Fill. The custom titlebar
        // is installed by the bootstrapper directly on the Window, above
        // this view tree. ──
        var rootLayout = new DockLayout();
        rootLayout.SetDockPosition(sidebar, DockPosition.Left);
        rootLayout.SetDockPosition(_contentHost, DockPosition.Fill);
        var root = View.Dock(rootLayout, sidebar, _contentHost);

        if (vm.ActiveItem is not null)
            OnViewModelPropertyChanged(vm, new PropertyChangedEventArgs(nameof(vm.ActiveItem)));

        return root;
    }

    private void SelectIndex(ShellViewModel vm, int index)
    {
        if (index == _activeIndex)
            return;
        _items[_activeIndex].IsActive = false;
        _activeIndex = index;
        _items[_activeIndex].IsActive = true;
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
