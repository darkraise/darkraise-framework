namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

public static class ThemeManager
{
    public static ThemeTokens Current { get; private set; } = null!;
    public static AppTheme Theme { get; private set; }
    public static AccentPreset Accent { get; private set; }
    public static SurfacePalette Surface { get; private set; }

    private static Color? _customAccentBase;
    private static Color? _customAccentForeground;
    private static SurfaceTokens? _customSurface;

    public static event Action? TokensChanged;

    public static void Initialize(
        AppTheme theme = AppTheme.Dark,
        AccentPreset accent = AccentPreset.Blue,
        SurfacePalette surface = SurfacePalette.Neutral)
    {
        Theme = theme;
        Accent = accent;
        Surface = surface;
        _customAccentBase = null;
        _customAccentForeground = null;
        _customSurface = null;
        RebuildTokens();
    }

    public static void SetTheme(AppTheme theme)
    {
        Theme = theme;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    public static void SetAccent(AccentPreset accent)
    {
        Accent = accent;
        _customAccentBase = null;
        _customAccentForeground = null;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    public static void SetAccent(Color custom, Color? foreground = null)
    {
        _customAccentBase = custom;
        _customAccentForeground = foreground;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    public static void SetSurface(SurfacePalette palette)
    {
        Surface = palette;
        _customSurface = null;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    public static void SetSurface(SurfaceTokens custom)
    {
        Surface = SurfacePalette.Custom;
        _customSurface = custom;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    private static void RebuildTokens()
    {
        var surface = _customSurface ?? GetSurfaceTokens(Theme, Surface);

        var accentBase = _customAccentBase ?? AccentColor.GetBaseColor(Accent);
        var primary = AccentColor.BuildColorSet(accentBase, _customAccentForeground);

        var destructive = AccentColor.BuildColorSet(new Color(239, 68, 68));
        var success = AccentColor.BuildColorSet(new Color(34, 197, 94));
        var warning = AccentColor.BuildColorSet(new Color(245, 158, 11));

        Current = new ThemeTokens
        {
            Background = surface.Background,
            Surface1 = surface.Surface1,
            Surface2 = surface.Surface2,
            Surface3 = surface.Surface3,
            Foreground = surface.Foreground,
            ForegroundMuted = surface.ForegroundMuted,
            ForegroundSubtle = surface.ForegroundSubtle,
            Border = surface.Border,
            BorderHover = surface.BorderHover,
            BorderFocus = primary.Base,

            Primary = primary,
            Destructive = destructive,
            Success = success,
            Warning = warning,

            RadiusSm = 6,
            RadiusMd = 8,
            RadiusLg = 10,
            RadiusXl = 14,

            SpacingXs = 4,
            SpacingSm = 8,
            SpacingMd = 12,
            SpacingLg = 16,
            SpacingXl = 24,

            FontFamily = "Segoe UI",
            FontSizeSm = 12f,
            FontSizeMd = 14f,
            FontSizeLg = 18f,
            FontSizeXl = 24f,
            FontWeightNormal = 400,
            FontWeightMedium = 500,
            FontWeightBold = 600,

            ControlHeight = 36,
            ControlHeightSm = 28,
            ControlHeightLg = 44,
        };
    }

    /// <summary>Get the SurfaceTokens for a given theme + palette combination.</summary>
    public static SurfaceTokens GetSurfaceTokens(AppTheme theme, SurfacePalette palette) =>
        theme == AppTheme.Dark
            ? BuildDarkSurface(palette)
            : BuildLightSurface(palette);

    private static SurfaceTokens BuildDarkSurface(SurfacePalette palette) => palette switch
    {
        SurfacePalette.Neutral => new SurfaceTokens
        {
            Background = new(24, 24, 27),
            Surface1 = new(39, 39, 42),
            Surface2 = new(52, 52, 56),
            Surface3 = new(63, 63, 70),
            Foreground = new(250, 250, 250),
            ForegroundMuted = new(161, 161, 170),
            ForegroundSubtle = new(113, 113, 122),
            Border = new(55, 55, 60),
            BorderHover = new(75, 75, 82),
        },
        SurfacePalette.Slate => new SurfaceTokens
        {
            Background = new(8, 12, 18),
            Surface1 = new(18, 24, 33),
            Surface2 = new(30, 38, 50),
            Surface3 = new(42, 52, 66),
            Foreground = new(226, 232, 240),
            ForegroundMuted = new(148, 163, 184),
            ForegroundSubtle = new(100, 116, 139),
            Border = new(46, 56, 72),
            BorderHover = new(62, 74, 94),
        },
        SurfacePalette.Stone => new SurfaceTokens
        {
            Background = new(12, 10, 9),
            Surface1 = new(28, 25, 23),
            Surface2 = new(41, 37, 36),
            Surface3 = new(57, 53, 50),
            Foreground = new(231, 229, 228),
            ForegroundMuted = new(168, 162, 158),
            ForegroundSubtle = new(120, 113, 108),
            Border = new(60, 56, 52),
            BorderHover = new(78, 72, 68),
        },
        SurfacePalette.Sand => new SurfaceTokens
        {
            Background = new(14, 12, 8),
            Surface1 = new(28, 26, 20),
            Surface2 = new(42, 39, 32),
            Surface3 = new(56, 52, 44),
            Foreground = new(232, 230, 224),
            ForegroundMuted = new(170, 166, 156),
            ForegroundSubtle = new(122, 118, 108),
            Border = new(58, 54, 46),
            BorderHover = new(76, 72, 62),
        },
        SurfacePalette.Olive => new SurfaceTokens
        {
            Background = new(10, 12, 8),
            Surface1 = new(22, 26, 18),
            Surface2 = new(35, 40, 30),
            Surface3 = new(48, 54, 42),
            Foreground = new(228, 232, 224),
            ForegroundMuted = new(160, 168, 152),
            ForegroundSubtle = new(112, 120, 104),
            Border = new(50, 56, 44),
            BorderHover = new(66, 74, 56),
        },
        SurfacePalette.Mauve => new SurfaceTokens
        {
            Background = new(12, 8, 14),
            Surface1 = new(26, 20, 30),
            Surface2 = new(40, 33, 46),
            Surface3 = new(54, 46, 60),
            Foreground = new(232, 226, 236),
            ForegroundMuted = new(168, 156, 176),
            ForegroundSubtle = new(120, 108, 130),
            Border = new(56, 48, 64),
            BorderHover = new(74, 64, 82),
        },
        SurfacePalette.Ocean => new SurfaceTokens
        {
            Background = new(6, 10, 16),
            Surface1 = new(14, 22, 32),
            Surface2 = new(24, 36, 50),
            Surface3 = new(34, 48, 66),
            Foreground = new(224, 232, 240),
            ForegroundMuted = new(144, 164, 186),
            ForegroundSubtle = new(96, 118, 142),
            Border = new(40, 54, 72),
            BorderHover = new(56, 72, 92),
        },
        _ => BuildDarkSurface(SurfacePalette.Neutral),
    };

    private static SurfaceTokens BuildLightSurface(SurfacePalette palette) => palette switch
    {
        SurfacePalette.Neutral => new SurfaceTokens
        {
            Background = new(255, 255, 255),
            Surface1 = new(250, 250, 250),
            Surface2 = new(245, 245, 245),
            Surface3 = new(229, 229, 229),
            Foreground = new(10, 10, 10),
            ForegroundMuted = new(115, 115, 115),
            ForegroundSubtle = new(163, 163, 163),
            Border = new(229, 229, 229),
            BorderHover = new(212, 212, 212),
        },
        SurfacePalette.Slate => new SurfaceTokens
        {
            Background = new(248, 250, 252),
            Surface1 = new(241, 245, 249),
            Surface2 = new(226, 232, 240),
            Surface3 = new(203, 213, 225),
            Foreground = new(15, 23, 42),
            ForegroundMuted = new(71, 85, 105),
            ForegroundSubtle = new(148, 163, 184),
            Border = new(226, 232, 240),
            BorderHover = new(203, 213, 225),
        },
        SurfacePalette.Stone => new SurfaceTokens
        {
            Background = new(252, 250, 249),
            Surface1 = new(245, 244, 242),
            Surface2 = new(231, 229, 228),
            Surface3 = new(214, 211, 209),
            Foreground = new(28, 25, 23),
            ForegroundMuted = new(87, 83, 78),
            ForegroundSubtle = new(168, 162, 158),
            Border = new(231, 229, 228),
            BorderHover = new(214, 211, 209),
        },
        SurfacePalette.Sand => new SurfaceTokens
        {
            Background = new(253, 252, 248),
            Surface1 = new(248, 246, 240),
            Surface2 = new(238, 235, 226),
            Surface3 = new(222, 218, 206),
            Foreground = new(24, 22, 16),
            ForegroundMuted = new(92, 88, 76),
            ForegroundSubtle = new(170, 166, 156),
            Border = new(238, 235, 226),
            BorderHover = new(222, 218, 206),
        },
        SurfacePalette.Olive => new SurfaceTokens
        {
            Background = new(250, 252, 248),
            Surface1 = new(244, 248, 240),
            Surface2 = new(232, 238, 226),
            Surface3 = new(214, 222, 206),
            Foreground = new(18, 22, 14),
            ForegroundMuted = new(80, 90, 70),
            ForegroundSubtle = new(160, 168, 152),
            Border = new(232, 238, 226),
            BorderHover = new(214, 222, 206),
        },
        SurfacePalette.Mauve => new SurfaceTokens
        {
            Background = new(252, 248, 254),
            Surface1 = new(248, 242, 252),
            Surface2 = new(238, 228, 244),
            Surface3 = new(222, 210, 230),
            Foreground = new(24, 16, 28),
            ForegroundMuted = new(90, 76, 98),
            ForegroundSubtle = new(168, 156, 176),
            Border = new(238, 228, 244),
            BorderHover = new(222, 210, 230),
        },
        SurfacePalette.Ocean => new SurfaceTokens
        {
            Background = new(246, 250, 254),
            Surface1 = new(238, 245, 252),
            Surface2 = new(222, 234, 246),
            Surface3 = new(200, 218, 236),
            Foreground = new(10, 18, 30),
            ForegroundMuted = new(62, 86, 112),
            ForegroundSubtle = new(144, 164, 186),
            Border = new(222, 234, 246),
            BorderHover = new(200, 218, 236),
        },
        _ => BuildLightSurface(SurfacePalette.Neutral),
    };
}
