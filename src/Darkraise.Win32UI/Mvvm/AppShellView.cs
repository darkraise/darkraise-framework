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
        shell.RightPanel = vm.RightPanel;
        shell.BottomPanel = vm.BottomPanel;
        shell.StatusBar = vm.StatusBar;
        shell.TopBar = vm.AppBar;
        if (vm.SidebarFooter is { } footer)
            shell.Sidebar.Footer = footer;
        shell.Bind(vm, vm.Pages, () => vm.ShellLogger);
        vm.Navigator = shell.NavigateAsync;
        vm.PropertyChanged += OnVmPropertyChanged;
        return shell;
    }

    /// <summary>
    /// Compose the title-bar caption from the app name and current page per <paramref name="mode"/>.
    /// Falls back gracefully when either part is empty so a shell with no DisplayName still shows the page,
    /// and a page-less shell still shows the app name.
    /// </summary>
    internal static string ComposeTitle(string? appName, string? page, ShellTitleMode mode)
    {
        appName ??= string.Empty;
        page ??= string.Empty;
        if (mode == ShellTitleMode.AppOnly || page.Length == 0)
            return appName.Length > 0 ? appName : page;
        return appName.Length > 0 ? $"{appName} — {page}" : page;
    }

    private string CurrentTitle() =>
        ComposeTitle(_vm?.DisplayName, _vm?.ActiveItem?.DisplayName, _vm?.TitleMode ?? ShellTitleMode.AppAndPage);

    public WindowTitleBar CreateTitleBar()
    {
        var titleBar = new WindowTitleBar { Title = CurrentTitle(), TitleVisible = true };

        // App-supplied brand icon (any control — a different IconKind, or an ImageView logo), else default.
        titleBar.Icon =
            _vm?.TitleIcon
            ?? new Icon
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
        if (_vm?.TitleBarTrailing is { } trailing)
        {
            // Added after the switcher, so DockLayout places this Right child to the switcher's left.
            rightLayout.SetDockPosition(trailing, DockPosition.Right);
            rightContent.Add(trailing);
        }
        titleBar.Content = rightContent;

        _titleBar = titleBar;
        return titleBar;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppShellViewModel.ActiveItem) && _titleBar is not null && _vm is not null)
            _titleBar.Title = CurrentTitle();
    }

    protected internal override void OnCleanup()
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnVmPropertyChanged;
    }
}
