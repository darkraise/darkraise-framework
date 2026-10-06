using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>
/// Several framework controls read <see cref="ThemeManager.Current"/> from their constructor, and it throws
/// until the theme is initialized; a headless suite never runs an application's bootstrap, so it calls this.
/// </summary>
public static class EditorTestTheme
{
    /// <summary>The density darkfoto ships with; the editor's layout facts were written against it.</summary>
    public const Density Density = Darkraise.Win32UI.Theming.Density.Compact;

    public static void Initialize() => ThemeManager.Initialize(AppTheme.Dark, density: Density);
}
