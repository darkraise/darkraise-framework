using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo;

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

        RightPanel = DockPaneShowcases.BuildInspectorPane();
        BottomPanel = DockPaneShowcases.BuildOutputPane();
        TitleBarTrailing = BuildThemeSwap();
    }

    // A sun/moon Swap hosted in the title bar (beside the built-in switcher) — toggles the app theme.
    private static Swap BuildThemeSwap()
    {
        var swap = new Swap
        {
            Animation = SwapAnimation.Rotate,
            Width = 32,
            Height = 32,
            OffContent = new Icon
            {
                Kind = IconKind.Sun,
                IconSize = 18,
                Color = ThemeColor.Default,
            },
            OnContent = new Icon
            {
                Kind = IconKind.Moon,
                IconSize = 18,
                Color = ThemeColor.Default,
            },
            IsOn = ThemeManager.Theme == AppTheme.Dark,
            Variant = SwapVariant.Outlined,
        };
        swap.IsOnChanged += on =>
        {
            var want = on ? AppTheme.Dark : AppTheme.Light;
            if (ThemeManager.Theme != want)
                ThemeManager.SetTheme(want);
        };
        // Keep the icon in sync when the theme is changed elsewhere (e.g. the built-in switcher).
        ThemeManager.TokensChanged += () => swap.IsOn = ThemeManager.Theme == AppTheme.Dark;
        return swap;
    }
}
