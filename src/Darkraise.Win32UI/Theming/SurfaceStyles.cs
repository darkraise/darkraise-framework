namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Built-in surface style recipes. The active recipe is selected via
/// <see cref="ThemeManager.SetSurfaceStyle(SurfaceStyleRecipe)"/>.
/// </summary>
public static class SurfaceStyles
{
    /// <summary>
    /// Default recipe: the design-system.md §3.1 raise ladder expressed through solid background color
    /// shifts, no glass/translucency. Each role reads the palette's authored per-role step when present
    /// and otherwise derives it from the raw scale (see the Derive* helpers), so every palette lands a
    /// distinct, correctly-ordered ladder — sunken/sidebar below base, raised/overlay/header above it.
    /// </summary>
    public static readonly SurfaceStyleRecipe Default = new()
    {
        Name = "default",
        Description = "Authored §3.1 raise ladder; roles a palette leaves unauthored derive from its raw scale. No translucency.",

        SurfaceBase = (s, _) => s.Background,
        SurfaceRaised = (s, m) => s.SurfaceRaised ?? DeriveRaised(s, m),
        SurfaceOverlay = (s, m) => s.SurfaceOverlay ?? DeriveOverlay(s, m),
        SurfaceSunken = (s, m) => s.SurfaceSunken ?? DeriveSunken(s, m),
        SurfaceSidebar = (s, m) => s.SurfaceSidebar ?? DeriveSidebar(s, m),
        SurfaceHeader = (s, m) => s.SurfaceHeader ?? DeriveHeader(s, m),

        BorderSubtle = (s, m) => s.BorderSubtle ?? DeriveBorderSubtle(s, m),
        BorderDefault = (s, _) => s.Border,
    };

    // ── Role derivation for palettes that don't author §3.1 steps ──
    // Proportioned off the Neutral ladder. In DARK the base (Background) is near-black, so sunken/sidebar
    // step further toward black (recessed) while header/raised/overlay climb through the raw scale. In
    // LIGHT the base is near-white, so sunken/sidebar recede toward the first scale step and raised/overlay
    // resolve to pure white (the §3.1 table sets light raised == overlay == #FFFFFF).
    private static readonly Color Black = new(0, 0, 0);
    private static readonly Color White = new(255, 255, 255);

    private static Color DeriveSunken(SurfaceTokens s, AppTheme m) =>
        m == AppTheme.Dark ? Color.Lerp(s.Background, Black, 0.35f) : Color.Lerp(s.Background, s.Surface1, 0.75f);

    private static Color DeriveSidebar(SurfaceTokens s, AppTheme m) =>
        m == AppTheme.Dark ? Color.Lerp(s.Background, Black, 0.18f) : Color.Lerp(s.Background, s.Surface1, 0.40f);

    private static Color DeriveHeader(SurfaceTokens s, AppTheme m) =>
        m == AppTheme.Dark ? Color.Lerp(s.Background, s.Surface1, 0.35f) : Color.Lerp(s.Background, White, 0.45f);

    private static Color DeriveRaised(SurfaceTokens s, AppTheme m) =>
        m == AppTheme.Dark ? Color.Lerp(s.Background, s.Surface1, 0.72f) : White;

    private static Color DeriveOverlay(SurfaceTokens s, AppTheme m) =>
        m == AppTheme.Dark ? Color.Lerp(s.Surface1, s.Surface2, 0.40f) : White;

    // Subtle separator sits between the surface and the structural Border in both modes — a "barely
    // there" line, distinct from Border (fixes the HSL-builder BorderSubtle==Border collision in light).
    private static Color DeriveBorderSubtle(SurfaceTokens s, AppTheme m) =>
        Color.Lerp(s.Background, s.Border, m == AppTheme.Dark ? 0.5f : 0.6f);

    // ── ControlBorderContrast.High ──
    private const double ControlBorderMinRatio = 3.0;
    private const double ControlBorderHoverMinRatio = 4.0;

    /// <summary>
    /// The input outlines of <see cref="ControlBorderContrast.High"/>, held against the surfaces in
    /// <paramref name="resolved"/>, which a recipe may have computed itself. A value <paramref name="authored"/> gives is
    /// kept while it clears its floor; a missing one is the structural border, mixed toward the foreground until it does.
    /// </summary>
    internal static (Color Border, Color Hover) HighContrastControlBorders(SurfaceTokens authored, ThemeTokens resolved)
    {
        // What a translucent colour lands as, so its ratio is the painted line's.
        Color Opaque(Color c) => Color.Lerp(resolved.Background, c.WithAlpha(255), c.A / 255f);

        double[] hosts =
        [
            ColorHelper.GetLuminance(resolved.Background),
            ColorHelper.GetLuminance(Opaque(resolved.Surface1)),
            ColorHelper.GetLuminance(Opaque(resolved.SurfaceSunken)),
            ColorHelper.GetLuminance(Opaque(resolved.SurfaceRaised)),
            ColorHelper.GetLuminance(Opaque(resolved.SurfaceOverlay)),
        ];
        bool Clears(Color c, double minRatio)
        {
            double luminance = ColorHelper.GetLuminance(c);
            return Array.TrueForAll(hosts, host => ColorHelper.GetContrastRatio(luminance, host) >= minRatio);
        }

        var foreground = Opaque(resolved.Foreground);
        Color Mix(Color from, double minRatio)
        {
            from = Opaque(from);
            // 255 steps move a channel by one at most, so the first that clears is the least mix that does.
            for (int step = 0; step < 255; step++)
            {
                var mixed = Color.Lerp(from, foreground, step / 255f);
                if (Clears(mixed, minRatio))
                    return mixed;
            }
            return foreground;
        }

        var rest = Mix(authored.ControlBorder ?? resolved.Border, ControlBorderMinRatio);
        // A BorderHover that already clears keeps its step over a Border that does too; mixing Border alone would lose it.
        bool hoverClears = Clears(Opaque(resolved.BorderHover), ControlBorderHoverMinRatio);
        var hover = Mix(
            authored.ControlBorderHover ?? (hoverClears ? resolved.BorderHover : resolved.Border),
            ControlBorderHoverMinRatio
        );
        return (rest, hover);
    }
}
