namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// A recipe that maps the raw surface scale (Background, Surface1/2/3) to
/// role-named tokens for a particular visual style. Each role is a function
/// over (scale, mode) so that the same recipe can produce mode-asymmetric
/// values without renderer-side branching.
/// </summary>
public sealed record SurfaceStyleRecipe
{
    public required string Name { get; init; }
    public string Description { get; init; } = "";

    public required Func<SurfaceTokens, AppTheme, Color> SurfaceBase { get; init; }
    public required Func<SurfaceTokens, AppTheme, Color> SurfaceRaised { get; init; }
    public required Func<SurfaceTokens, AppTheme, Color> SurfaceOverlay { get; init; }
    public required Func<SurfaceTokens, AppTheme, Color> SurfaceSunken { get; init; }
    public required Func<SurfaceTokens, AppTheme, Color> SurfaceSidebar { get; init; }
    public required Func<SurfaceTokens, AppTheme, Color> SurfaceHeader { get; init; }

    public required Func<SurfaceTokens, AppTheme, Color> BorderSubtle { get; init; }
    public required Func<SurfaceTokens, AppTheme, Color> BorderDefault { get; init; }
}
