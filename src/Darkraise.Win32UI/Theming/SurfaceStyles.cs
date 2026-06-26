namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Built-in surface style recipes. The active recipe is selected via
/// <see cref="ThemeManager.SetSurfaceStyle(SurfaceStyleRecipe)"/>.
/// </summary>
public static class SurfaceStyles
{
    /// <summary>
    /// Default recipe: subtle elevation through background color shifts only,
    /// no glass/translucency. Mirrors the manual mapping that ThemeManager
    /// previously inlined.
    /// </summary>
    /// <remarks>
    /// Mode asymmetry is intentional. In light mode the existing scale steps
    /// downward (sunken) from a near-white base, so roles whose intent is
    /// "elevated" use the base itself and rely on shadow + border for
    /// separation. In dark mode the scale steps upward (raised) from a
    /// near-black base, so elevated roles step up.
    /// </remarks>
    public static readonly SurfaceStyleRecipe Default = new()
    {
        Name = "default",
        Description = "Subtle elevation via background color shifts. No translucency.",

        SurfaceBase = (s, _) => s.Background,
        SurfaceRaised = (s, m) => m == AppTheme.Dark ? s.Surface1 : s.Background,
        SurfaceOverlay = (s, m) => m == AppTheme.Dark ? s.Surface2 : s.Background,
        SurfaceSunken = (s, _) => s.Surface1,
        // One step off the page in BOTH modes — a sidebar that shares the
        // content background is indistinguishable from it (web template keeps
        // a distinct --sidebar-background for the same reason).
        SurfaceSidebar = (s, _) => s.Surface1,
        SurfaceHeader = (s, m) => m == AppTheme.Dark ? s.Surface1 : s.Background,

        // Subtle: less prominent than the structural Border. Asymmetric per
        // mode because the scale moves in opposite directions: in light, one
        // step "down" from page (Surface2 - barely off-white); in dark, one
        // step "up" from page (Surface1 - just visible against the base).
        BorderSubtle = (s, m) => m == AppTheme.Dark ? s.Surface1 : s.Surface2,
        BorderDefault = (s, _) => s.Border,
    };
}
