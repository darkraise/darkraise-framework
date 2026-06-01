namespace Darkraise.Win32UI.Theming;

/// <summary>
/// A coordinated visual preset. Drives the surface/border recipe plus
/// cross-cutting overrides (typography, corner language, background canvas)
/// and a final token post-processor for glow/translucency recipes that the
/// per-role <see cref="SurfaceStyleRecipe"/> alone can't express.
/// </summary>
public sealed record PresetDefinition
{
    public required ThemePreset Preset { get; init; }
    public required string Name { get; init; }

    /// <summary>Surface and border role mapping for this preset.</summary>
    public required SurfaceStyleRecipe Surface { get; init; }

    /// <summary>Font family override (e.g. mono for Sci-fi). Null keeps Segoe UI.</summary>
    public string? FontFamily { get; init; }

    /// <summary>Force a corner language (e.g. Sharp for Sci-fi). Null follows the Radius axis.</summary>
    public Radius? RadiusOverride { get; init; }

    /// <summary>Force a canvas style (e.g. Gradient for Glass). Null follows the user's choice.</summary>
    public BackgroundStyle? BackgroundOverride { get; init; }

    /// <summary>
    /// Final pass over the fully-built tokens — applies glow ramps, surface
    /// translucency, border tints, etc. Receives the active theme mode.
    /// </summary>
    public Func<ThemeTokens, AppTheme, ThemeTokens>? PostProcess { get; init; }
}
