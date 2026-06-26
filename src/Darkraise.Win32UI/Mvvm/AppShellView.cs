namespace Darkraise.Win32UI.Mvvm;

using System.ComponentModel;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Framework-provided shell view. Builds the <see cref="AppShell"/> control tree and implements
/// <see cref="ITitleBarProvider"/> so the bootstrapper installs a custom title bar automatically.
/// Apps subclass <see cref="AppShellViewModel"/> and write no view code.
/// </summary>
public sealed class AppShellView : ViewBase<AppShellViewModel>, ITitleBarProvider
{
    private WindowTitleBar? _titleBar;
    private AppShellViewModel? _vm;

    protected override Control BuildView(AppShellViewModel vm)
    {
        _vm = vm;
        var shell = new AppShell();
        // Pass the logger DEFERRED: vm.ShellLogger resolves DarkraiseScreen.Logger via the DI
        // application context, which exists at runtime but NOT in unit tests. The shell only
        // invokes the factory when logging a navigation error, so BuildView never touches it.
        shell.Bind(vm, vm.Pages, () => vm.ShellLogger);
        vm.Navigator = shell.NavigateAsync;
        vm.PropertyChanged += OnVmPropertyChanged;
        return shell;
    }

    public WindowTitleBar CreateTitleBar()
    {
        var titleBar = new WindowTitleBar { Title = _vm?.ActiveItem?.DisplayName ?? string.Empty, TitleVisible = true };

        titleBar.Icon = new Icon
        {
            Kind = IconKind.Sparkles,
            IconSize = 18,
            Color = ThemeColor.Primary,
        };

        var rightContent = new Panel { Padding = new Padding(4, 0) };
        var rightLayout = new DockLayout();
        var themeSwitcher = new ThemeSwitcher();
        rightLayout.SetDockPosition(themeSwitcher, DockPosition.Right);
        rightContent.Layout = rightLayout;
        rightContent.Add(themeSwitcher);
        titleBar.Content = rightContent;

        _titleBar = titleBar;
        return titleBar;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppShellViewModel.ActiveItem) && _titleBar is not null && _vm is not null)
            _titleBar.Title = _vm.ActiveItem?.DisplayName ?? _titleBar.Title;
    }

    internal override void OnCleanup()
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnVmPropertyChanged;
    }
}
