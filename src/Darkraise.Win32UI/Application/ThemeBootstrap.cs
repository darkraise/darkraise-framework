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

    /// <summary>Resolve and apply the startup theme. Windows-only because it resolves System mode via the OS.
    /// Explicit <c>notify: false</c>: this runs before <see cref="ThemeManager.TokensChanged"/> gains any
    /// subscribers and before the root window exists, so there is nothing to notify yet.</summary>
    [SupportedOSPlatform("windows")]
    public static void ApplyStartupTheme(
        SettingsStore store,
        IApplicationSettings<ThemeState> themeSection,
        ApplicationConfiguration config
    ) => ThemeManager.Apply(ResolveStartupTheme(store, themeSection, config), notify: false);

    /// <summary>Seed the theme from configuration alone, the start path of an app that does not persist its
    /// theme. Raises no <see cref="ThemeManager.TokensChanged"/>, like the persisted path.</summary>
    public static void InitializeFromConfiguration(ApplicationConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        ThemeManager.Initialize(
            config.Theme,
            config.Accent,
            config.Surface,
            config.Radius,
            config.BackgroundStyle,
            preset: config.Preset,
            windowBorderIntensity: config.WindowBorderIntensity,
            accentTitleBar: config.AccentTitleBar,
            density: config.Density,
            selectionTint: config.SelectionTint,
            disabledPrimaryLook: config.DisabledPrimaryLook,
            controlBorderContrast: config.ControlBorderContrast
        );
    }

    /// <summary>Copy the live theme into the section instance IN PLACE (its <c>Settings</c> is get-only).</summary>
    public static void CaptureInto(IApplicationSettings<ThemeState> themeSection) =>
        themeSection.Settings.CopyFrom(ThemeManager.CaptureState());
}
