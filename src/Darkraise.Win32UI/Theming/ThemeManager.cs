namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

public static class ThemeManager
{
    private static ThemeTokens? _current;

    /// <summary>The active token set. Throws until <see cref="Initialize"/> (or <see cref="Apply"/>)
    /// has run once — reading it any earlier is a caller bug, not a silent null.</summary>
    public static ThemeTokens Current
    {
        get => _current ?? throw new InvalidOperationException("ThemeManager.Initialize must be called first");
        private set => _current = value;
    }

    public static AppTheme Theme { get; private set; }

    /// <summary>
    /// User-facing theme-mode choice. When <see cref="ThemeMode.System"/>,
    /// the effective <see cref="Theme"/> is resolved from the OS preference.
    /// </summary>
    public static ThemeMode Mode { get; private set; } = ThemeMode.Dark;
    public static AccentPreset Accent { get; private set; }
    public static SurfacePalette Surface { get; private set; }

    /// <summary>Active visual preset (Default or Flat).</summary>
    public static ThemePreset Preset { get; private set; } = ThemePreset.Default;

    /// <summary>Active UI density — scales spacing, control heights, paddings and font sizes.</summary>
    public static Density Density { get; private set; } = Density.Comfortable;

    /// <summary>
    /// Active surface recipe. Driven by the <see cref="Preset"/>, but can be
    /// overridden independently via <see cref="SetSurfaceStyle"/>.
    /// </summary>
    public static SurfaceStyleRecipe Style { get; private set; } = SurfaceStyles.Default;

    // ── Axes ──
    public static Radius RadiusAxis { get; private set; } = Radius.Rounded;
    public static BackgroundStyle BackgroundStyle { get; private set; } = BackgroundStyle.Solid;
    public static int WindowBorderIntensity { get; private set; } = 2;
    public static bool AccentTitleBar { get; private set; }

    /// <summary>UI font family override. Null means the active preset's family, which itself falls back
    /// to Segoe UI. Set from Settings and persisted through <see cref="ThemeState.FontFamily"/>.</summary>
    public static string? FontFamilyOverride { get; private set; }

    /// <summary>The hue of <see cref="ThemeTokens.SelectionFill"/>: the accent (the default) or a neutral grey.
    /// Persisted through <see cref="ThemeState.SelectionTint"/>.</summary>
    public static SelectionTint SelectionTint { get; private set; } = SelectionTint.Accent;

    /// <summary>How a disabled Primary button looks: dimmed like every other control (the default) or neutral grey.
    /// Persisted through <see cref="ThemeState.DisabledPrimaryLook"/>.</summary>
    public static DisabledPrimaryLook DisabledPrimaryLook { get; private set; } = DisabledPrimaryLook.Dimmed;

    /// <summary>The contrast of <see cref="ThemeTokens.ControlBorder"/> and <see cref="ThemeTokens.ControlBorderHover"/>,
    /// the input controls' outlines: the structural borders (the default), or 3:1 and 4:1 at least. Persisted through
    /// <see cref="ThemeState.ControlBorderContrast"/>.</summary>
    public static ControlBorderContrast ControlBorderContrast { get; private set; } = ControlBorderContrast.Standard;

    private static Color? _customAccentBase;
    private static Color? _customAccentForeground;
    private static SurfaceTokens? _customSurface;

    public static event Action? TokensChanged;

    /// <summary>Live <see cref="TokensChanged"/> subscriber count — a leak-detection hook for tests.</summary>
    internal static int TokensChangedHandlerCount => TokensChanged?.GetInvocationList().Length ?? 0;

    /// <summary>
    /// Monotonically increasing counter bumped every time <see cref="RebuildTokens"/> applies
    /// (i.e. on every axis setter, <see cref="Apply"/>, and <see cref="Initialize"/> — the same
    /// call that precedes <see cref="TokensChanged"/>). <see cref="Darkraise.Win32UI.Controls.Control"/>
    /// stamps the generation it last synced to whenever it attaches to a live visual tree; a
    /// mismatch there means the control missed <see cref="TokensChanged"/> while detached (e.g. a
    /// cached, reattached NavigationHost/TabControl subtree) and must resync before it repaints.
    /// </summary>
    public static int Generation { get; private set; }

    public static void Initialize(
        AppTheme theme = AppTheme.Dark,
        AccentPreset accent = AccentPreset.Default,
        SurfacePalette surface = SurfacePalette.Neutral,
        Radius radius = Radius.Rounded,
        BackgroundStyle backgroundStyle = BackgroundStyle.Solid,
        ThemePreset preset = ThemePreset.Default,
        int windowBorderIntensity = 2,
        bool accentTitleBar = false,
        Density density = Density.Comfortable,
        SelectionTint selectionTint = SelectionTint.Accent,
        DisabledPrimaryLook disabledPrimaryLook = DisabledPrimaryLook.Dimmed,
        ControlBorderContrast controlBorderContrast = ControlBorderContrast.Standard
    )
    {
        Theme = theme;
        Mode = theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light;
        Accent = accent;
        Surface = surface;
        RadiusAxis = radius;
        BackgroundStyle = backgroundStyle;
        Preset = preset;
        Density = density;
        Style = Presets.For(preset).Surface;
        WindowBorderIntensity = Math.Clamp(windowBorderIntensity, 1, 4);
        AccentTitleBar = accentTitleBar;
        SelectionTint = selectionTint;
        DisabledPrimaryLook = disabledPrimaryLook;
        ControlBorderContrast = controlBorderContrast;
        FontFamilyOverride = null;
        _customAccentBase = null;
        _customAccentForeground = null;
        _customSurface = null;
        RebuildTokens();
    }

    /// <summary>Read the eight persistable axes, the selection tint, the disabled Primary look, the control border
    /// contrast and the font family override into a fresh <see cref="ThemeState"/>. Clamps a Custom surface to Neutral
    /// (custom surface tokens are not persistable).</summary>
    public static ThemeState CaptureState() =>
        new()
        {
            Mode = Mode,
            Preset = Preset,
            Accent = Accent,
            Surface = Surface == SurfacePalette.Custom ? SurfacePalette.Neutral : Surface,
            Radius = RadiusAxis,
            BackgroundStyle = BackgroundStyle,
            WindowBorderIntensity = WindowBorderIntensity,
            AccentTitleBar = AccentTitleBar,
            Density = Density,
            FontFamily = FontFamilyOverride,
            SelectionTint = SelectionTint,
            DisabledPrimaryLook = DisabledPrimaryLook,
            ControlBorderContrast = ControlBorderContrast,
        };

    /// <summary>Apply a persisted <see cref="ThemeState"/> to all eight axes, the selection tint, the disabled Primary
    /// look, the control border contrast and the font family override in one shot. Mirrors
    /// <see cref="Initialize"/> (sets Style from the preset, clears custom overrides, clamps intensity),
    /// resolves <see cref="ThemeMode.System"/> to the OS theme, and rebuilds tokens. Raises
    /// <see cref="TokensChanged"/> unless <paramref name="notify"/> is explicitly false — a runtime
    /// caller applying persisted state over a live UI wants that UI to repaint by default; pass
    /// <c>notify: false</c> for a pre-subscription bootstrap call where nothing is listening yet.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void Apply(ThemeState state, bool notify = true)
    {
        ArgumentNullException.ThrowIfNull(state);
        Mode = state.Mode;
        Theme = state.Mode switch
        {
            ThemeMode.Light => AppTheme.Light,
            ThemeMode.Dark => AppTheme.Dark,
            _ => DetectSystemTheme(),
        };
        Preset = state.Preset;
        Style = Presets.For(state.Preset).Surface;
        Accent = state.Accent;
        Surface = state.Surface;
        RadiusAxis = state.Radius;
        BackgroundStyle = state.BackgroundStyle;
        WindowBorderIntensity = Math.Clamp(state.WindowBorderIntensity, 1, 4);
        AccentTitleBar = state.AccentTitleBar;
        Density = state.Density;
        SelectionTint = state.SelectionTint;
        DisabledPrimaryLook = state.DisabledPrimaryLook;
        ControlBorderContrast = state.ControlBorderContrast;
        // Persisted, unlike the custom accent and surface nulled below: clearing it here would drop the
        // user's font on every restart.
        FontFamilyOverride = string.IsNullOrWhiteSpace(state.FontFamily) ? null : state.FontFamily.Trim();
        _customAccentBase = null;
        _customAccentForeground = null;
        _customSurface = null;
        RebuildTokens();
        if (notify)
        {
            TokensChanged?.Invoke();
        }
    }

    /// <summary>
    /// Switch the active visual preset. Resets any custom surface-style
    /// override back to the preset's own recipe.
    /// </summary>
    public static void SetPreset(ThemePreset preset)
    {
        Preset = preset;
        Style = Presets.For(preset).Surface;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    /// <summary>Switch the active UI density. Rescales spacing, control heights, paddings and fonts.</summary>
    public static void SetDensity(Density density)
    {
        Density = density;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    public static void SetTheme(AppTheme theme)
    {
        Theme = theme;
        Mode = theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    /// <summary>
    /// Update the user's theme-mode choice. <see cref="ThemeMode.System"/>
    /// resolves to the OS's current Light/Dark preference and follows it
    /// across subsequent broadcast updates.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void SetMode(ThemeMode mode)
    {
        Mode = mode;
        Theme = mode switch
        {
            ThemeMode.Light => AppTheme.Light,
            ThemeMode.Dark => AppTheme.Dark,
            _ => DetectSystemTheme(),
        };
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    /// <summary>
    /// Re-read the OS Light/Dark preference for the OS theme-change broadcast. Does nothing and
    /// returns false unless <see cref="Mode"/> is <see cref="ThemeMode.System"/> and the OS theme
    /// differs from <see cref="Theme"/>; otherwise adopts it, raises <see cref="TokensChanged"/>
    /// once and returns true.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static bool RefreshSystemTheme()
    {
        if (Mode != ThemeMode.System)
            return false;
        var detected = DetectSystemTheme();
        if (detected == Theme)
            return false;
        Theme = detected;
        RebuildTokens();
        TokensChanged?.Invoke();
        return true;
    }

    /// <summary>Test seam: when set, stands in for the registry read everywhere
    /// <see cref="DetectSystemTheme"/> would otherwise query the OS. Always null in production.</summary>
    internal static AppTheme? SystemThemeForTests { get; set; }

    /// <summary>
    /// Query the OS for the current "Apps use light theme" preference.
    /// Returns <see cref="AppTheme.Light"/> when the registry value is
    /// missing or unreadable so unsupported Windows builds default to a
    /// known-good state.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static AppTheme DetectSystemTheme()
    {
        if (SystemThemeForTests is { } test)
            return test;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"
            );
            if (key?.GetValue("AppsUseLightTheme") is int i)
                return i == 0 ? AppTheme.Dark : AppTheme.Light;
        }
        catch { }
        return AppTheme.Light;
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

    public static void SetSurfaceStyle(SurfaceStyleRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        Style = recipe;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    public static void SetRadius(Radius radius)
    {
        RadiusAxis = radius;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    /// <summary>Set the UI font family, or clear it with null or blank. Mirrors <see cref="SetRadius"/>:
    /// assign, rebuild, notify.</summary>
    public static void SetFontFamily(string? family)
    {
        string? trimmed = string.IsNullOrWhiteSpace(family) ? null : family.Trim();
        // An uninstalled family renders in whatever DirectWrite substitutes, which is worse than the
        // preset default: treat it as unset rather than showing the user a font they did not pick.
        if (trimmed is not null && !Graphics.Direct2D.FontRegistry.IsFamilyInstalled(trimmed))
            trimmed = null;
        FontFamilyOverride = trimmed;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    public static void SetBackgroundStyle(BackgroundStyle backgroundStyle)
    {
        BackgroundStyle = backgroundStyle;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    public static void SetWindowBorderIntensity(int intensity)
    {
        WindowBorderIntensity = Math.Clamp(intensity, 1, 4);
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    public static void SetAccentTitleBar(bool enabled)
    {
        AccentTitleBar = enabled;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    /// <summary>Set the hue of <see cref="ThemeTokens.SelectionFill"/>. Mirrors <see cref="SetRadius"/>: assign,
    /// rebuild, notify.</summary>
    public static void SetSelectionTint(SelectionTint tint)
    {
        SelectionTint = tint;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    /// <summary>Set how a disabled Primary button looks. Mirrors <see cref="SetRadius"/>: assign, rebuild,
    /// notify.</summary>
    public static void SetDisabledPrimaryLook(DisabledPrimaryLook look)
    {
        DisabledPrimaryLook = look;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    /// <summary>Set the contrast of the input controls' outlines. Mirrors <see cref="SetRadius"/>: assign, rebuild,
    /// notify.</summary>
    public static void SetControlBorderContrast(ControlBorderContrast contrast)
    {
        ControlBorderContrast = contrast;
        RebuildTokens();
        TokensChanged?.Invoke();
    }

    /// <summary>Maps the 1–4 intensity level to an accent-blend ratio: 0, 1/3, 2/3, 1 (0/33/66/100%).</summary>
    private static float IntensityRatio(int level) => (level - 1) / 3f;

    /// <summary>
    /// design-system.md §3.4: the text selection band starts at 60% of the accent. A bright accent is
    /// too faint at that weight over a light well and swallows the light text over a dark one, so the
    /// alpha walks up until the band reads (2:1 against the editor well), then down while the text on
    /// it would miss the 4.5:1 body floor.
    /// </summary>
    private static Color TextSelectionFillFor(Color accent, Color well, Color foreground)
    {
        const int StartAlpha = 153;
        const int MaxAlpha = 204;
        const int MinAlpha = 72;

        double Contrast(Color a, Color b) =>
            ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(a), ColorHelper.GetLuminance(b));
        Color Band(int alpha)
        {
            double a = alpha / 255.0;
            return new Color(
                (byte)Math.Round(accent.R * a + well.R * (1 - a)),
                (byte)Math.Round(accent.G * a + well.G * (1 - a)),
                (byte)Math.Round(accent.B * a + well.B * (1 - a))
            );
        }

        int alpha = StartAlpha;
        while (alpha < MaxAlpha && Contrast(Band(alpha), well) < 2.0 && Contrast(foreground, Band(alpha + 1)) >= 4.5)
            alpha++;
        while (alpha > MinAlpha && Contrast(foreground, Band(alpha)) < 4.5)
            alpha--;
        return accent.WithAlpha((byte)alpha);
    }

    private static void RebuildTokens()
    {
        var def = Presets.For(Preset);
        var surface = _customSurface ?? GetSurfaceTokens(Theme, Surface);
        var style = Style;

        var accentBase = _customAccentBase ?? AccentColor.GetBaseColor(Accent, Theme);
        var primary = AccentColor.BuildColorSet(accentBase, _customAccentForeground);

        // Semantic hues are the fixed design-system.md §3.4 bases — independent of the active primary
        // accent, so Destructive stays red even when the primary is itself a red/rose/pink accent (the
        // window close button follows Destructive). Only the base is authored; hover/pressed derive off
        // it and the on-color foreground resolves via the ColorHelper 4.5:1 rule.
        var destructive = AccentColor.BuildColorSet(
            Theme == AppTheme.Dark ? new Color(0xF0, 0x56, 0x4A) : new Color(0xDC, 0x26, 0x26)
        );
        var success = AccentColor.BuildColorSet(
            Theme == AppTheme.Dark ? new Color(0x3F, 0xB9, 0x50) : new Color(0x15, 0x80, 0x3D)
        );
        var warning = AccentColor.BuildColorSet(
            Theme == AppTheme.Dark ? new Color(0xF5, 0xA6, 0x23) : new Color(0xA4, 0x4C, 0x08)
        );
        var info = AccentColor.BuildColorSet(Theme == AppTheme.Dark ? new Color(0x4C, 0x9A, 0xFF) : new Color(0x25, 0x63, 0xEB));

        var borderDefault = style.BorderDefault(surface, Theme);
        var windowBorderColor = Color.Lerp(borderDefault, primary.Base, IntensityRatio(WindowBorderIntensity));

        var radii = RadiusTokens.Get(def.RadiusOverride ?? RadiusAxis);
        var ramps = ElevationRamps.Get(Theme);
        var effectiveBackground = def.BackgroundOverride ?? BackgroundStyle;
        var metrics = DensityMetrics.For(Density);

        Current = new ThemeTokens
        {
            RadiusAxis = RadiusAxis,
            BackgroundStyle = effectiveBackground,
            DisabledPrimaryLook = DisabledPrimaryLook,
            WindowBorderIntensity = WindowBorderIntensity,
            WindowBorderColor = windowBorderColor,
            AccentTitleBar = AccentTitleBar,

            Background = surface.Background,
            Surface1 = surface.Surface1,
            Surface2 = surface.Surface2,
            Surface3 = surface.Surface3,

            SurfaceBase = style.SurfaceBase(surface, Theme),
            SurfaceRaised = style.SurfaceRaised(surface, Theme),
            SurfaceOverlay = style.SurfaceOverlay(surface, Theme),
            SurfaceSunken = style.SurfaceSunken(surface, Theme),
            SurfaceSidebar = style.SurfaceSidebar(surface, Theme),
            SurfaceHeader = style.SurfaceHeader(surface, Theme),

            Foreground = surface.Foreground,
            ForegroundMuted = surface.ForegroundMuted,
            ForegroundSubtle = surface.ForegroundSubtle,
            Border = borderDefault,
            BorderSubtle = style.BorderSubtle(surface, Theme),
            BorderHover = surface.BorderHover,
            BorderFocus = primary.Base,

            Primary = primary,
            Destructive = destructive,
            Success = success,
            Warning = warning,
            Info = info,
            ChartColors = ChartColors.Get(primary.Base),
            SyntaxTokens = SyntaxColors.Get(Theme, surface.Foreground),

            // Derived state tokens (design-system.md §3.6) — computed once here from the
            // primary/surface locals already built above.
            SelectionFill =
                SelectionTint == SelectionTint.Neutral ? surface.Foreground.WithAlpha(48) : primary.Base.WithAlpha(36),
            TextSelectionFill = TextSelectionFillFor(primary.Base, style.SurfaceSunken(surface, Theme), surface.Foreground),
            SubtleHoverFill = surface.Foreground.WithAlpha(26),
            OnColorHoverOverlay = surface.Foreground.WithAlpha(48),
            OnColorPressedOverlay = surface.Foreground.WithAlpha(72),
            HighlightFill = primary.Base.WithAlpha(36),

            // Radii follow the Radius axis. Win32UI preserves the original
            // Sm < Md < Lg < Xl progression (rather than Tailwind's
            // decreasing-from-base scheme) so existing controls keep their
            // visual proportions at the Rounded default.
            RadiusSm = radii.Sm,
            RadiusMd = radii.Md,
            RadiusLg = radii.Lg,
            RadiusXl = radii.Xl,
            RadiusButton = radii.Button,

            // Spacing / sizing / fonts follow the Density axis. Comfortable reproduces the
            // historical literals exactly; Compact and Spacious scale from that base.
            SpacingXs = metrics.SpacingXs,
            SpacingSm = metrics.SpacingSm,
            SpacingMd = metrics.SpacingMd,
            SpacingLg = metrics.SpacingLg,
            SpacingXl = metrics.SpacingXl,

            ButtonPaddingX = metrics.ButtonPaddingX,
            ButtonPaddingY = metrics.ButtonPaddingY,
            ButtonPaddingXSm = metrics.ButtonPaddingXSm,
            ButtonPaddingYSm = metrics.ButtonPaddingYSm,
            ButtonPaddingXLg = metrics.ButtonPaddingXLg,
            ButtonPaddingYLg = metrics.ButtonPaddingYLg,
            InputPaddingX = metrics.InputPaddingX,
            InputPaddingY = metrics.InputPaddingY,
            Cell = metrics.Cell,
            CellSm = metrics.CellSm,
            CellLg = metrics.CellLg,
            ContainerPadding = metrics.ContainerPadding,
            RowPaddingY = metrics.RowPaddingY,
            StackGap = metrics.StackGap,

            Raise1 = ramps.Raise1,
            Raise2 = ramps.Raise2,
            Raise3 = ramps.Raise3,

            FontFamily = FontFamilyOverride ?? def.FontFamily ?? "Segoe UI",
            FontSizeCaption = metrics.FontSizeCaption,
            FontSizeSmall = metrics.FontSizeSmall,
            FontSizeBody = metrics.FontSizeBody,
            FontSizeEmphasis = metrics.FontSizeEmphasis,
            FontSizeTitle = metrics.FontSizeTitle,
            FontSizeHeading = metrics.FontSizeHeading,
            FontSizeDisplay = metrics.FontSizeDisplay,
            FontSizeSm = metrics.FontSizeSm,
            FontSizeMd = metrics.FontSizeMd,
            FontSizeLg = metrics.FontSizeLg,
            FontSizeXl = metrics.FontSizeXl,
            FontWeightNormal = 400,
            FontWeightBold = 600,
            FontWeightDisplay = 700,

            // ControlHeight aliases of Cell/CellSm/CellLg.
            ControlHeight = metrics.Cell,
            ControlHeightSm = metrics.CellSm,
            ControlHeightLg = metrics.CellLg,
            ListRowHeight = 22,
        };

        if (def.PostProcess is { } postProcess)
            Current = postProcess(Current, Theme);

        // Last, because the ratios hold against the surfaces the recipe and the preset ended on. Unset, the two tokens
        // are the structural borders.
        if (ControlBorderContrast == ControlBorderContrast.High)
        {
            var (rest, hover) = SurfaceStyles.HighContrastControlBorders(surface, Current);
            Current = Current with { ControlBorder = rest, ControlBorderHover = hover };
        }

        Generation++;
    }

    /// <summary>Get the SurfaceTokens for a given theme + palette combination.</summary>
    public static SurfaceTokens GetSurfaceTokens(AppTheme theme, SurfacePalette palette) =>
        theme == AppTheme.Dark ? BuildDarkSurface(palette) : BuildLightSurface(palette);

    private static SurfaceTokens BuildDarkSurface(SurfacePalette palette) =>
        palette switch
        {
            // Neutral is the reference palette: it authors the §3.1–§3.3 Raise values byte-exact (hex
            // literals mirror the doc's tables 1:1). The six role steps are its own finer ladder, so
            // they are authored rather than reused from Surface1/2/3.
            SurfacePalette.Neutral => new SurfaceTokens
            {
                Background = new(0x14, 0x15, 0x18), // SurfaceBase — page / window background
                Surface1 = new(0x1F, 0x21, 0x26),
                Surface2 = new(0x26, 0x28, 0x2E),
                Surface3 = new(0x2D, 0x30, 0x37),
                Foreground = new(0xE8, 0xEA, 0xED),
                ForegroundMuted = new(0xA5, 0xAB, 0xB5),
                ForegroundSubtle = new(0x6B, 0x72, 0x80),
                Border = new(0x2E, 0x31, 0x38),
                BorderHover = new(0x3D, 0x41, 0x49),
                ControlBorder = new(0x6B, 0x72, 0x80), // 3.22:1 on SurfaceOverlay to 3.97:1 on SurfaceSunken
                SurfaceSunken = new(0x0E, 0x0F, 0x11),
                SurfaceSidebar = new(0x10, 0x11, 0x14),
                SurfaceHeader = new(0x17, 0x18, 0x1C),
                SurfaceRaised = new(0x1B, 0x1D, 0x21),
                SurfaceOverlay = new(0x21, 0x24, 0x29),
                BorderSubtle = new(0x23, 0x25, 0x2B),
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
            SurfacePalette.Zinc => BuildDarkFromHslScale(ZincScale),
            SurfacePalette.Gray => BuildDarkFromHslScale(GrayScale),
            SurfacePalette.Iron => BuildDarkFromHslScale(IronScale),
            SurfacePalette.Graphite => BuildDarkFromHslScale(GraphiteScale),
            SurfacePalette.Sepia => BuildDarkFromHslScale(SepiaScale),
            _ => BuildDarkSurface(SurfacePalette.Neutral),
        };

    private static SurfaceTokens BuildLightSurface(SurfacePalette palette) =>
        palette switch
        {
            SurfacePalette.Neutral => new SurfaceTokens
            {
                Background = new(0xF7, 0xF8, 0xFA), // SurfaceBase
                Surface1 = new(0xEC, 0xEE, 0xF2),
                Surface2 = new(0xE3, 0xE6, 0xEB),
                Surface3 = new(0xD9, 0xDD, 0xE3),
                Foreground = new(0x1A, 0x1D, 0x21),
                // §10 floor: #5B6470 cleared only 4.40:1 against Surface3 (#D9DDE3) — under the 4.5:1
                // body-text floor. Darkened minimally (same hue/saturation, ~1pt HSL lightness) to
                // #565F6A, which clears 4.75:1.
                ForegroundMuted = new(0x56, 0x5F, 0x6A),
                ForegroundSubtle = new(0x8B, 0x93, 0xA0),
                Border = new(0xD8, 0xDC, 0xE2),
                BorderHover = new(0xC2, 0xC8, 0xD1),
                ControlBorder = new(0x7D, 0x85, 0x93), // 3.20:1 on Surface1 to 3.72:1 on white
                SurfaceSunken = new(0xEE, 0xF0, 0xF3),
                SurfaceSidebar = new(0xF2, 0xF3, 0xF6),
                SurfaceHeader = new(0xFA, 0xFB, 0xFC),
                SurfaceRaised = new(0xFF, 0xFF, 0xFF),
                SurfaceOverlay = new(0xFF, 0xFF, 0xFF),
                BorderSubtle = new(0xE6, 0xE9, 0xEE),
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
            SurfacePalette.Zinc => BuildLightFromHslScale(ZincScale),
            SurfacePalette.Gray => BuildLightFromHslScale(GrayScale),
            SurfacePalette.Iron => BuildLightFromHslScale(IronScale),
            SurfacePalette.Graphite => BuildLightFromHslScale(GraphiteScale),
            SurfacePalette.Sepia => BuildLightFromHslScale(SepiaScale),
            _ => BuildLightSurface(SurfacePalette.Neutral),
        };

    // ── HSL palette data (sourced from darkraise-web-template) ─────────────────
    // Each scale is the canonical 11-step lightness ramp (50,100,200,…,900,950).
    // Light mode picks the lower indices; dark mode picks the higher indices.
    // BuildLight/DarkFromHslScale below maps scale steps onto SurfaceTokens.

    private static readonly (int H, float S, float L)[] ZincScale =
    [
        (0, 0.00f, 0.98f),
        (240, 0.05f, 0.96f),
        (240, 0.06f, 0.90f),
        (240, 0.05f, 0.84f),
        (240, 0.05f, 0.65f),
        (240, 0.04f, 0.46f),
        (240, 0.05f, 0.34f),
        (240, 0.05f, 0.26f),
        (240, 0.04f, 0.16f),
        (240, 0.06f, 0.10f),
        (240, 0.10f, 0.04f),
    ];

    private static readonly (int H, float S, float L)[] GrayScale =
    [
        (210, 0.20f, 0.98f),
        (220, 0.14f, 0.96f),
        (220, 0.13f, 0.91f),
        (216, 0.12f, 0.84f),
        (218, 0.11f, 0.65f),
        (220, 0.09f, 0.46f),
        (215, 0.14f, 0.34f),
        (217, 0.19f, 0.27f),
        (215, 0.28f, 0.17f),
        (221, 0.39f, 0.11f),
        (224, 0.71f, 0.04f),
    ];

    private static readonly (int H, float S, float L)[] IronScale =
    [
        (30, 0.10f, 0.98f),
        (30, 0.08f, 0.96f),
        (28, 0.07f, 0.90f),
        (26, 0.06f, 0.83f),
        (24, 0.05f, 0.64f),
        (22, 0.04f, 0.46f),
        (20, 0.06f, 0.34f),
        (18, 0.08f, 0.26f),
        (16, 0.10f, 0.16f),
        (14, 0.12f, 0.10f),
        (12, 0.16f, 0.05f),
    ];

    private static readonly (int H, float S, float L)[] GraphiteScale =
    [
        (210, 0.06f, 0.97f),
        (210, 0.05f, 0.94f),
        (210, 0.04f, 0.86f),
        (210, 0.04f, 0.76f),
        (210, 0.03f, 0.56f),
        (210, 0.03f, 0.40f),
        (210, 0.05f, 0.30f),
        (210, 0.07f, 0.23f),
        (210, 0.10f, 0.15f),
        (210, 0.14f, 0.09f),
        (210, 0.20f, 0.04f),
    ];

    private static readonly (int H, float S, float L)[] SepiaScale =
    [
        (36, 0.35f, 0.97f),
        (34, 0.28f, 0.93f),
        (32, 0.22f, 0.85f),
        (30, 0.18f, 0.75f),
        (28, 0.14f, 0.58f),
        (26, 0.12f, 0.42f),
        (24, 0.14f, 0.32f),
        (22, 0.16f, 0.25f),
        (20, 0.18f, 0.16f),
        (18, 0.20f, 0.10f),
        (16, 0.26f, 0.05f),
    ];

    // Step indices: 0=50, 1=100, 2=200, 3=300, 4=400, 5=500, 6=600, 7=700, 8=800, 9=900, 10=950.
    private static SurfaceTokens BuildLightFromHslScale((int H, float S, float L)[] scale)
    {
        Color At(int idx) => ColorHelper.FromHsl(scale[idx].H, scale[idx].S, scale[idx].L);
        return new SurfaceTokens
        {
            Background = At(0), // [50]
            Surface1 = At(1), // [100]
            Surface2 = At(2), // [200]
            Surface3 = At(3), // [300]
            Foreground = At(9), // [900]
            // §10 floor: [600] cleared Sepia's Surface3 at only 4.36:1 (under the 4.5:1 floor); [700]
            // clears every ramp with margin (5.79-7.07:1) without inverting the Foreground/Muted/Subtle
            // brightness order.
            ForegroundMuted = At(7), // [700]
            ForegroundSubtle = At(4), // [400]
            Border = At(2), // [200]
            BorderHover = At(3), // [300]
        };
    }

    private static SurfaceTokens BuildDarkFromHslScale((int H, float S, float L)[] scale)
    {
        Color At(int idx) => ColorHelper.FromHsl(scale[idx].H, scale[idx].S, scale[idx].L);
        return new SurfaceTokens
        {
            Background = At(10), // [950]
            Surface1 = At(9), // [900]
            Surface2 = At(8), // [800]
            Surface3 = At(7), // [700]
            Foreground = At(0), // [50]
            // §10 floor: [400] cleared Surface3 at only 3.46-4.07:1 across the 5 HSL ramps (under the
            // 4.5:1 floor); [300] clears every ramp with margin (5.79-7.07:1).
            ForegroundMuted = At(3), // [300]
            ForegroundSubtle = At(5), // [500]
            // Structural border sits between [700] and [600] so it stays distinct from Surface3 (=[700])
            // — previously Border == Surface3 collided (prior-audit #37). The per-role steps and
            // BorderSubtle are left unauthored here and derived from the scale by SurfaceStyles.
            Border = Color.Lerp(At(7), At(6), 0.5f),
            BorderHover = At(6), // [600]
        };
    }
}
