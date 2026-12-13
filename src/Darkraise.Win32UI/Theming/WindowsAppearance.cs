namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

/// <summary>Windows-specific choices resolved when rebuilding the theme, outside the paint loop.</summary>
internal static class WindowsAppearance
{
    internal static Color? AccentForTests { get; set; }

    internal static Color IndicatorStroke(ThemeTokens tokens, bool hot) =>
        ThemeManager.Preset == ThemePreset.Windows
            ? (hot ? tokens.Foreground : tokens.ForegroundMuted)
            : (hot ? tokens.BorderHover : tokens.Border);

    internal static FieldEdge Edge(bool enabled, bool focused, bool error) =>
        ThemeManager.Preset != ThemePreset.Windows || !enabled ? FieldEdge.None
        : error ? FieldEdge.Error
        : focused ? FieldEdge.Focus
        : FieldEdge.Rest;

    internal static readonly PresetDefinition Definition = new()
    {
        Preset = ThemePreset.Windows,
        Name = "Windows",
        Surface = SurfaceStyles.Default,
        FontFamily = "Segoe UI Variable",
        PostProcess = static (t, _) =>
            t with
            {
                RadiusMd = t.RadiusAxis == Radius.Rounded ? 4 : t.RadiusMd,
                RadiusButton = t.RadiusAxis == Radius.Rounded ? 4 : t.RadiusButton,
                RadiusXl = t.RadiusAxis == Radius.Rounded ? 8 : t.RadiusXl,
                Raise1 = ReadOnlyMemory<BoxShadow>.Empty,
                ListRowHeight = t.Cell,
                FontSizeBody = t.FontSizeBody + 1,
                FontSizeMd = t.FontSizeMd + 1,
                FontSizeEmphasis = t.FontSizeEmphasis + 1,
                FontSizeSmall = t.FontSizeSmall + 1,
                FontSizeSm = t.FontSizeSm + 1,
            },
    };

    private static Color Gray(byte value) => new(value, value, value);

    internal static SurfaceTokens Neutral(AppTheme mode) =>
        mode == AppTheme.Dark
            ? new SurfaceTokens
            {
                Background = Gray(32),
                SurfaceSidebar = Gray(32),
                SurfaceHeader = Gray(32),
                SurfaceRaised = Gray(43),
                SurfaceOverlay = Gray(50),
                SurfaceSunken = Gray(48),
                Surface1 = Gray(49),
                Surface2 = Gray(56),
                Surface3 = Gray(63),
                Foreground = Gray(255),
                ForegroundMuted = Gray(205),
                ForegroundSubtle = Gray(158),
                BorderSubtle = Gray(57),
                Border = Gray(71),
                BorderHover = Gray(99),
            }
            : new SurfaceTokens
            {
                Background = Gray(243),
                SurfaceSidebar = Gray(243),
                SurfaceHeader = Gray(243),
                SurfaceRaised = Gray(251),
                SurfaceOverlay = Gray(255),
                SurfaceSunken = Gray(255),
                Surface1 = Gray(235),
                Surface2 = Gray(229),
                Surface3 = Gray(219),
                Foreground = Gray(26),
                ForegroundMuted = Gray(92),
                ForegroundSubtle = Gray(119),
                BorderSubtle = Gray(231),
                Border = Gray(214),
                BorderHover = Gray(178),
            };

    // DWM supplies AARRGGBB. The window tint's alpha is unrelated to a solid control fill.
    private static Color ReadColorization()
    {
        if (AccentForTests is { } sample)
            return sample;
        if (OperatingSystem.IsWindows() && NativeMethods.DwmGetColorizationColor(out uint argb, out _) >= 0)
            return new Color((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        return new Color(0, 103, 192);
    }

    internal static Color Accent(AppTheme theme)
    {
        var (hue, saturation, _) = ColorHelper.ToHsl(ReadColorization());
        // Preserve the user's hue and saturation. Choose lightness for the destination
        // mode so even a white, black or yellow window tint yields a legible command.
        double target = theme == AppTheme.Dark ? 0.49 : 0.115;
        float lo = 0,
            hi = 1;
        for (int i = 0; i < 10; i++)
        {
            float mid = (lo + hi) / 2;
            if (ColorHelper.GetLuminance(ColorHelper.FromHsl(hue, saturation, mid)) < target)
                lo = mid;
            else
                hi = mid;
        }
        return ColorHelper.FromHsl(hue, saturation, (lo + hi) / 2);
    }

    internal static ColorSet Commands(Color accent)
    {
        var foreground = ColorHelper.GetContrastForeground(accent);
        return new ColorSet(accent, Color.Lerp(accent, foreground, 0.05f), Color.Lerp(accent, foreground, 0.10f), foreground);
    }
}
