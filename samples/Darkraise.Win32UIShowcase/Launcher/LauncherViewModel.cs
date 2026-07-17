namespace Darkraise.Win32UIShowcase.Launcher;

using Darkraise.Mvvm;
using Darkraise.Mvvm.Attributes;
using Darkraise.Win32UI.Theming;

[RootViewModel]
public sealed class LauncherViewModel : DarkraiseScreen
{
    public IReadOnlyList<ShowcaseAppDescriptor> Apps => ShowcaseApps.All;

    public void Open(ShowcaseAppDescriptor app) => app.Open();

    public void ToggleTheme() => ThemeManager.SetTheme(ThemeManager.Theme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark);
}
