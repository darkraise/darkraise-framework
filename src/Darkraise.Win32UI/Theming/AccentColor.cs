namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

public enum AccentPreset
{
    Default, Red, Orange, Amber, Yellow, Lime, Green, Teal, Cyan,
    Blue, Indigo, Violet, Purple, Pink, Rose
}

public static class AccentColor
{
    public static Color GetBaseColor(AccentPreset preset) => preset switch
    {
        AccentPreset.Red => new(239, 68, 68),
        AccentPreset.Orange => new(249, 115, 22),
        AccentPreset.Amber => new(245, 158, 11),
        AccentPreset.Yellow => new(234, 179, 8),
        AccentPreset.Lime => new(132, 204, 22),
        AccentPreset.Green => new(34, 197, 94),
        AccentPreset.Teal => new(20, 184, 166),
        AccentPreset.Cyan => new(6, 182, 212),
        AccentPreset.Blue => new(59, 130, 246),
        AccentPreset.Indigo => new(99, 102, 241),
        AccentPreset.Violet => new(139, 92, 246),
        AccentPreset.Purple => new(168, 85, 247),
        AccentPreset.Pink => new(236, 72, 153),
        AccentPreset.Rose => new(244, 63, 94),
        _ => new(59, 130, 246), // Default = Blue
    };

    /// <summary>Build a complete ColorSet from an accent color (auto-computes hover, pressed, foreground)</summary>
    public static ColorSet BuildColorSet(Color baseColor, Color? foregroundOverride = null)
    {
        var fg = foregroundOverride ?? ColorHelper.GetContrastForeground(baseColor);
        var hover = ColorHelper.ShiftLightness(baseColor, 0.08f);
        var pressed = ColorHelper.ShiftLightness(baseColor, -0.15f);
        return new ColorSet(baseColor, hover, pressed, fg);
    }
}
