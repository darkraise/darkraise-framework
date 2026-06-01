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
    /// Resolve an accent's primary brand color — shade 500 of the palette
    /// (which matches the web template's <c>--primary</c> derivation in light
    /// mode and stays WCAG-legible against most surfaces in dark mode too).
    /// </summary>
    public static Color GetBaseColor(AccentPreset preset)
    {
        if (preset == AccentPreset.Default)
            preset = AccentPreset.Blue;
        return AccentPalette.Shade(preset, 500);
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
