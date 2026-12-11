namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Switches and geometry for partial repainting: an invalidation repaints only the dirty rectangle
/// of what changed instead of the whole window. Each switch is read once from the environment.
/// </summary>
internal static class PartialRepaint
{
    private const int MinOverscan = 32;

    /// <summary>False when <c>DRUI_PARTIAL_REPAINT=0</c>: every invalidation repaints the whole window.</summary>
    internal static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("DRUI_PARTIAL_REPAINT") is not "0";

    /// <summary>False when <c>DRUI_PAINT_CULLING=0</c>: every node is painted, inside the dirty rectangle or not.</summary>
    internal static bool CullingEnabled { get; set; } = Environment.GetEnvironmentVariable("DRUI_PAINT_CULLING") is not "0";

    /// <summary>True when <c>DRUI_OUTLINE_DIRTY=1</c>: each partial paint outlines its dirty rectangle.</summary>
    internal static bool OutlineDirty { get; set; } = Environment.GetEnvironmentVariable("DRUI_OUTLINE_DIRTY") is "1";

    /// <summary>How far a node's painting can reach past its box on each side, in logical pixels.</summary>
    internal readonly record struct Overscan(int Left, int Top, int Right, int Bottom)
    {
        internal static Overscan Max(Overscan a, Overscan b) =>
            new(Math.Max(a.Left, b.Left), Math.Max(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));
    }

    /// <summary>
    /// The overscan of <paramref name="style"/>: per side the larger of 32 and the reach of its outer
    /// shadows plus its focus ring.
    /// </summary>
    internal static Overscan OverscanOf(BoxStyle style)
    {
        float left = 0f,
            top = 0f,
            right = 0f,
            bottom = 0f;
        foreach (var shadow in style.Shadows.Span)
        {
            if (shadow.Inset)
                continue;
            float spread = shadow.BlurRadius + shadow.SpreadRadius;
            left = MathF.Max(left, spread - shadow.OffsetX);
            right = MathF.Max(right, spread + shadow.OffsetX);
            top = MathF.Max(top, spread - shadow.OffsetY);
            bottom = MathF.Max(bottom, spread + shadow.OffsetY);
        }

        float ring = style.FocusRing is { } focusRing ? style.EffectiveFocusRingWidth + focusRing.Offset : 0f;
        return new(Side(left, ring), Side(top, ring), Side(right, ring), Side(bottom, ring));
    }

    private static int Side(float shadowReach, float ringReach) =>
        Math.Max(MinOverscan, (int)MathF.Ceiling(shadowReach + ringReach));
}
