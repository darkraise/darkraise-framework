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
    /// Resolve an accent's primary brand color — shade <b>500 in dark, 600 in light</b>
    /// (design-system.md §3.4: the default Teal preset yields <c>#14B8A6</c> dark / <c>#0D9488</c> light).
    /// The theme defaults to Dark so swatch/preview call sites that want the vivid brand shade need not
    /// pass a mode. <see cref="AccentPreset.Default"/> resolves to Teal (the §1 semantic-leakage default).
    /// </summary>
    public static Color GetBaseColor(AccentPreset preset, AppTheme theme = AppTheme.Dark)
    {
        if (preset == AccentPreset.Default)
            preset = AccentPreset.Teal;
        return AccentPalette.Shade(preset, theme == AppTheme.Dark ? 500 : 600);
    }

    /// <summary>Build a complete ColorSet from an accent color (auto-computes hover, pressed, foreground)</summary>
    public static ColorSet BuildColorSet(Color baseColor, Color? foregroundOverride = null)
    {
        var fg = foregroundOverride ?? ColorHelper.GetContrastForeground(baseColor);
        var hover = ColorHelper.ShiftLightness(baseColor, 0.08f);
        var pressed = ColorHelper.ShiftLightness(baseColor, -0.15f);
        return new ColorSet(baseColor, hover, pressed, fg);
    }
}
