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
}
