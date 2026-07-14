namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// Shared arc-stroke renderer for determinate progress/sweep indicators (<see cref="CircularProgressBar"/>'s
/// ring/gauge progress arc, <see cref="AngleSlider"/>'s value sweep). A 360° sweep is degenerate in
/// Direct2D (the arc's start point equals its end point), so a full sweep draws as a complete ellipse;
/// partial sweeps open the figure at the arc's start point to avoid a stray spoke bridged in from a
/// stale (0,0) sink position.
/// </summary>
internal static class ArcPainter
{
    public static void DrawArc(
        IDrawingContext ctx,
        float x,
        float y,
        float dia,
        float thickness,
        float startDeg,
        float sweepDeg,
        Color color,
        int lineCap = 2
    )
    {
        using var path = ctx.CreatePath();
        if (sweepDeg >= 359.99f)
        {
            path.AddEllipse(x, y, dia, dia);
        }
        else
        {
            float r = dia / 2f;
            float startRad = startDeg * MathF.PI / 180f;
            path.MoveTo(x + r + r * MathF.Cos(startRad), y + r + r * MathF.Sin(startRad));
            path.AddArc(x, y, dia, dia, startDeg, sweepDeg);
        }
        ctx.StrokePath(path, color, thickness, lineCap: lineCap);
    }
}
