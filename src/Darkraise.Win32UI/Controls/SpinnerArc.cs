namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Shared renderer for the indeterminate "spinner" look — a faint full-circle track with a 270°
/// foreground arc starting at <c>startDegrees</c>. Used by both <see cref="Spinner"/> and
/// the indeterminate mode of <see cref="CircularProgressBar"/> so the two stay visually identical and
/// the arc-drawing isn't duplicated.
/// </summary>
internal static class SpinnerArc
{
    private const float SweepDeg = 270f;
    private const byte TrackAlpha = 48;

    public static void Draw(IDrawingContext ctx, float x, float y, float diameter, float stroke, float startDegrees, Color color)
    {
        if (diameter <= 0f)
            return;

        // Faint full-circle base track so the indicator reads as a ring even on a static frame.
        ShapePath.Ellipse(x, y, diameter, diameter).Stroke(ctx, color.WithAlpha(TrackAlpha), stroke, lineCap: 2);

        // Foreground 270° arc. Open the figure at the arc's start so the geometry sink never bridges
        // from a stale (0,0) point — the stray-spoke gotcha.
        // Built per draw and never cached: a spinning arc starts at a new angle on every frame, so a
        // cached copy would never be drawn twice.
        float r = diameter / 2f;
        float startRad = startDegrees * MathF.PI / 180f;
        using var arc = ctx.CreatePath();
        arc.MoveTo(x + r + r * MathF.Cos(startRad), y + r + r * MathF.Sin(startRad));
        arc.AddArc(x, y, diameter, diameter, startDegrees, SweepDeg);
        ctx.StrokePath(arc, color, stroke, lineCap: 2);
    }
}
