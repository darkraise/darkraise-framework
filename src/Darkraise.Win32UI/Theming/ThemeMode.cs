namespace Darkraise.Win32UI.Theming;

/// <summary>
/// User-facing theme-mode choice that may follow the OS preference. Pairs
/// with <see cref="ThemeManager.Mode"/>. The effective light-or-dark
/// resolution always lives on <see cref="ThemeManager.Theme"/> — when
/// <see cref="System"/> is selected the manager queries the OS once and
/// re-queries on broadcast theme changes.
/// </summary>
public enum ThemeMode
{
    Light,
    Dark,
    System,
}
