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

    /// <summary>Default enter/leave duration (ms) for popups and overlays.</summary>
    public const float DefaultDurationMs = 150f;

    /// <summary>Cubic ease-out — matches the Tailwind/Material standard curve used elsewhere.</summary>
    public static float EaseOut(float p)
    {
        p = System.Math.Clamp(p, 0f, 1f);
        float inv = 1f - p;
        return 1f - inv * inv * inv;
    }

    /// <summary>Opacity for the given linear progress.</summary>
    public static float Opacity(float progress) => EaseOut(progress);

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
        float pivotX,
        float pivotY,
        float startOffsetX,
        float startOffsetY,
        float startScale = 0.95f
    )
    {
        float e = EaseOut(progress);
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
}
