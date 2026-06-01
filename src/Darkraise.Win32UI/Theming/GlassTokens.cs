namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Layered alpha values driving the glassmorphism preset. Mirrors the
/// web template's <c>--fog-05..--fog-50</c> CSS variables — six escalating
/// white-tint alphas plus the inset-highlight intensities for the "liquid
/// glass" top-edge ridge.
/// </summary>
internal readonly record struct GlassValues(
    float Fog05,
    float Fog10,
    float Fog15,
    float Fog20,
    float Fog30,
    float Fog50,
    float InsetHighlightAlpha
);

internal static class GlassTokens
{
    /// <summary>Glass intensity dial. Higher = more transparent surface = stronger glass effect.</summary>
    public enum Intensity
    {
        Subtle,
        Medium,
        Strong,
    }

    public static GlassValues Get(Intensity intensity, AppTheme mode)
    {
        // Values mirror glassmorphism.ts:21-41. Light mode tints are high
        // (more white = subtler glass); dark mode tints are low (frosted edge).
        // Medium row matches today's surface look byte-for-byte so a "default
        // glass" feels familiar.
        return (intensity, mode) switch
        {
            (Intensity.Subtle, AppTheme.Light) => new(0.70f, 0.80f, 0.85f, 0.90f, 0.94f, 0.98f, 0.75f),
            (Intensity.Medium, AppTheme.Light) => new(0.55f, 0.65f, 0.72f, 0.82f, 0.90f, 0.96f, 0.60f),
            (Intensity.Strong, AppTheme.Light) => new(0.30f, 0.40f, 0.48f, 0.58f, 0.70f, 0.82f, 0.40f),
            (Intensity.Subtle, AppTheme.Dark) => new(0.07f, 0.12f, 0.17f, 0.24f, 0.32f, 0.50f, 0.18f),
            (Intensity.Medium, AppTheme.Dark) => new(0.04f, 0.07f, 0.10f, 0.14f, 0.20f, 0.38f, 0.14f),
            (Intensity.Strong, AppTheme.Dark) => new(0.02f, 0.04f, 0.06f, 0.09f, 0.13f, 0.24f, 0.08f),
            _ => Get(Intensity.Medium, mode),
        };
    }

    /// <summary>
    /// Build a vertical glass gradient using the active fog alphas. The
    /// gradient steps from <c>Fog15</c> at the top to <c>Fog05</c> at the
    /// bottom — matching the web template's <c>linear-gradient(180deg, var(--fog-15), var(--fog-05))</c>.
    /// </summary>
    public static LinearGradient BuildFogGradient(GlassValues values)
    {
        var top = new Color(255, 255, 255, (byte)(values.Fog15 * 255));
        var bot = new Color(255, 255, 255, (byte)(values.Fog05 * 255));
        return LinearGradient.Vertical(top, bot);
    }
}
