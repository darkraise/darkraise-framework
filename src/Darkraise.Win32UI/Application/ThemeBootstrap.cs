using System.Runtime.Versioning;
using Darkraise.Settings;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Application;

/// <summary>
/// Pure helpers for theme persistence bootstrap, factored out of <see cref="DarkraiseApplication"/>
/// so the load/capture logic is unit-testable without a message loop.
/// </summary>
public static class ThemeBootstrap
{
    /// <summary>The persisted theme if the file has one; otherwise a state projected from configuration.</summary>
    public static ThemeState ResolveStartupTheme(
        SettingsStore store,
        IApplicationSettings<ThemeState> themeSection,
        ApplicationConfiguration config
    ) => store.Contains("theme") ? themeSection.Settings : ThemeState.FromConfiguration(config);

    /// <summary>Resolve and apply the startup theme. Windows-only because it resolves System mode via the OS.</summary>
    [SupportedOSPlatform("windows")]
    public static void ApplyStartupTheme(
        SettingsStore store,
        IApplicationSettings<ThemeState> themeSection,
        ApplicationConfiguration config
    ) => ThemeManager.Apply(ResolveStartupTheme(store, themeSection, config));

    /// <summary>Copy the live theme into the section instance IN PLACE (its <c>Settings</c> is get-only).</summary>
    public static void CaptureInto(IApplicationSettings<ThemeState> themeSection) =>
        themeSection.Settings.CopyFrom(ThemeManager.CaptureState());
}
