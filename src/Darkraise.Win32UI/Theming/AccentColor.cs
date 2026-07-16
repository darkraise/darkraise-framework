namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

public enum AccentPreset
{
    Default,
    Red,
    Orange,
    Amber,
    Yellow,
    Lime,
    Green,
    Emerald,
    Teal,
    Cyan,
    Sky,
    Blue,
    Indigo,
    Violet,
    Purple,
    Fuchsia,
    Pink,
    Rose,
}

public static class AccentColor
{
    /// <summary>
    /// Resolve <see cref="AccentPreset.Default"/> to the concrete preset it represents — Teal (the §1
    /// semantic-leakage fix). Every other preset passes through unchanged. Shared by
    /// <see cref="GetBaseColor"/> and any UI (e.g. the accent swatch grid) that needs to compare against
    /// the live accent without hardcoding the Default→Teal mapping a second time.
    /// </summary>
    public static AccentPreset Resolve(AccentPreset preset) => preset == AccentPreset.Default ? AccentPreset.Teal : preset;

    /// <summary>
    /// Resolve an accent's primary brand color — shade <b>500 in dark, 600 in light</b>
    /// (design-system.md §3.4: presets are stored as HSL ramps and resolve through HSL→RGB, so a channel
    /// may differ from the printed reference by ±1/255 — the default Teal's nominal <c>#14B8A6</c> dark /
    /// <c>#0D9488</c> light resolves <c>#14B8A5</c> in dark; verify against the resolved token, not the hex).
    /// The theme defaults to Dark so swatch/preview call sites that want the vivid brand shade need not
    /// pass a mode. <see cref="AccentPreset.Default"/> resolves to Teal (the §1 semantic-leakage default).
    /// </summary>
    public static Color GetBaseColor(AccentPreset preset, AppTheme theme = AppTheme.Dark) =>
        AccentPalette.Shade(Resolve(preset), theme == AppTheme.Dark ? 500 : 600);

    /// <summary>Build a complete ColorSet from an accent color (auto-computes hover, pressed, foreground)</summary>
    public static ColorSet BuildColorSet(Color baseColor, Color? foregroundOverride = null)
    {
        var fg = foregroundOverride ?? ColorHelper.GetContrastForeground(baseColor);
        var hover = ColorHelper.ShiftLightness(baseColor, 0.08f);
        var pressed = ColorHelper.ShiftLightness(baseColor, -0.15f);
        return new ColorSet(baseColor, hover, pressed, fg);
    }
}
