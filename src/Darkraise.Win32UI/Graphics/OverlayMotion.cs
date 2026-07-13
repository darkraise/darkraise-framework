namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Shared enter/leave motion math for overlay components (popover, menu, dialog,
/// drawer, toast). A single linear <c>progress</c> in [0,1] (1 = fully shown) is
/// eased and turned into an opacity plus a zoom-about-pivot + slide transform that
/// callers apply to their content's drawing context. Keeping it here means every
/// overlay animates with the same curve and feel.
/// </summary>
internal static class OverlayMotion
{
    /// <summary>Frame interval (ms) for the per-popup animation timers.</summary>
    public const int FrameIntervalMs = 8;

    /// <summary>
    /// §7 entrance curve for callers with no distinct exit treatment — the §6 ScrollbarPainter
    /// hover fade (an entrance-family curve in both directions) and the non-overlay Sidebar rail /
    /// DockPane resize tweens. Overlay hosts with a table-defined accelerating exit use
    /// <see cref="Ease"/> instead.
    /// </summary>
    public static float EaseOut(float progress) => Easing.Entrance(Clamp01(progress));

    /// <summary>
    /// Direction-aware overlay ease. Entrances decelerate via <see cref="Easing.Entrance"/>; exits
    /// accelerate via <see cref="Easing.Exit"/> run over a fresh 0..1 leave progress
    /// (<c>1 - progress</c>), then complemented back to a shown-ness fraction — so callers keep
    /// passing the same continuous shown-ness progress they already track (1 = shown, 0 = hidden,
    /// reversing direction in place rather than resetting) regardless of which way it is moving.
    /// <paramref name="entering"/> is numerically inert today (by the reflection identity, <c>Ease(p,
    /// false)</c> already equals <c>Entrance(p)</c>) — it stays on this signature and on
    /// <see cref="Opacity"/>/<see cref="Apply"/>, which forward it, purely so call sites keep carrying
    /// direction semantics, letting a future non-reflected exit curve slot in without touching any consumer.
    /// </summary>
    public static float Ease(float progress, bool entering)
    {
        progress = Clamp01(progress);
        return entering ? Easing.Entrance(progress) : 1f - Easing.Exit(1f - progress);
    }

    /// <summary>Opacity for the given shown-ness progress, eased per <paramref name="entering"/>.</summary>
    public static float Opacity(float progress, bool entering) => Ease(progress, entering);

    /// <summary>
    /// Apply a zoom (about <paramref name="pivotX"/>/<paramref name="pivotY"/> in the
    /// context's current local space) plus a slide that starts at
    /// (<paramref name="startOffsetX"/>, <paramref name="startOffsetY"/>) px and eases to
    /// zero. Zoom interpolates from <paramref name="startScale"/> to 1. The pivot is
    /// mapped through the live transform (Translate/Scale post-multiply, so a local
    /// pivot must be taken to world space first — same pattern as Animate/Transition).
    /// </summary>
    public static void Apply(
        IDrawingContext ctx,
        float progress,
        bool entering,
        float pivotX,
        float pivotY,
        float startOffsetX,
        float startOffsetY,
        float startScale = 0.95f
    )
    {
        float e = Ease(progress, entering);
        float scale = startScale + (1f - startScale) * e;
        if (scale != 1f)
        {
            var (wx, wy) = ctx.TransformPoint(pivotX, pivotY);
            ctx.Translate(-wx, -wy);
            ctx.Scale(scale, scale);
            ctx.Translate(wx, wy);
        }
        float ox = startOffsetX * (1f - e);
        float oy = startOffsetY * (1f - e);
        if (ox != 0f || oy != 0f)
            ctx.Translate(ox, oy);
    }

    private static float Clamp01(float p) => System.Math.Clamp(p, 0f, 1f);
}
