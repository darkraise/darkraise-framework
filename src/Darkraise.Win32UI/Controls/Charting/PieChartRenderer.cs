namespace Darkraise.Win32UI.Controls.Charting;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Stateless pie/donut painter + slice hit geometry. Slices arrive pre-filtered
/// (hidden slices removed) carrying their ORIGINAL index, so painting,
/// hit-testing, hover pop-out, and tooltips all agree on one index space.
/// </summary>
internal static class PieChartRenderer
{
    private const float StartAngle = -90f; // 12 o'clock, sweeping clockwise

    // Non-finite values are data gaps; treat as zero-sweep (matches ChartScale.Domain gap rule).
    internal static double Sanitize(double v) => double.IsFinite(v) ? Math.Max(v, 0) : 0;

    /// <summary>Center, outer radius, and inner (hole) radius — the single source of pie/donut geometry.</summary>
    public static (float Cx, float Cy, float Radius, float Inner) Geometry(Rectangle plot, float donutRatio)
    {
        float cx = plot.X + plot.Width / 2f;
        float cy = plot.Y + plot.Height / 2f;
        float radius = Math.Min(plot.Width, plot.Height) / 2f - 4f;
        float inner = radius * Math.Clamp(donutRatio, 0f, 0.9f);
        return (cx, cy, radius, inner);
    }

    public static void Render(
        IDrawingContext ctx,
        Rectangle plot,
        IReadOnlyList<(int Index, string Name, double Value, Color Color)> slices,
        float donutRatio,
        float progress,
        Func<int, float> hoverAmount,
        ThemeTokens tokens
    )
    {
        double total = 0;
        foreach (var s in slices)
            total += Sanitize(s.Value);
        if (total <= 0)
            return;

        var (cx, cy, radius, inner) = Geometry(plot, donutRatio);

        float angle = StartAngle;
        for (int i = 0; i < slices.Count; i++)
        {
            double v = Sanitize(slices[i].Value);
            float sweep = (float)(v / total * 360.0) * progress;
            if (sweep <= 0f)
                continue;

            // Hover amount (0..1, eased by the control) pops the slice out along
            // its bisector and fades in a highlight border — smooth on hover in
            // and out, and on a slice-to-slice handoff.
            float amt = Math.Clamp(hoverAmount(slices[i].Index), 0f, 1f);
            float ox = 0f,
                oy = 0f;
            if (amt > 0f)
            {
                float mid = (angle + sweep / 2f) * MathF.PI / 180f;
                ox = MathF.Cos(mid) * 6f * amt;
                oy = MathF.Sin(mid) * 6f * amt;
            }

            using var path = ctx.CreatePath();
            float scx = cx + ox,
                scy = cy + oy;
            if (inner <= 0.5f)
            {
                path.MoveTo(scx, scy);
                AddArc(path, scx, scy, radius, angle, sweep);
                path.CloseFigure();
            }
            else
            {
                // Donut segment: outer arc forward, inner arc back.
                float a0 = angle * MathF.PI / 180f;
                path.MoveTo(scx + inner * MathF.Cos(a0), scy + inner * MathF.Sin(a0));
                path.LineTo(scx + radius * MathF.Cos(a0), scy + radius * MathF.Sin(a0));
                AddArc(path, scx, scy, radius, angle, sweep);
                float a1 = (angle + sweep) * MathF.PI / 180f;
                path.LineTo(scx + inner * MathF.Cos(a1), scy + inner * MathF.Sin(a1));
                AddArc(path, scx, scy, inner, angle + sweep, -sweep);
                path.CloseFigure();
            }
            ctx.FillPath(path, slices[i].Color);
            // 2px Surface1 separator along the slice outline.
            ctx.StrokePath(path, tokens.Surface1, 2f);
            // Hovered slice: a 2px Foreground highlight border fading in over the
            // separator as the hover amount ramps up.
            if (amt > 0f)
                ctx.StrokePath(path, tokens.Foreground.WithAlpha((byte)(amt * 255f)), 2f);

            angle += sweep;
        }
    }

    // A single D2D arc with coincident endpoints (|sweep| ≈ 360°) renders
    // nothing — split into two half arcs (the D2DPathBuilder.AddEllipse rule).
    private static void AddArc(IPathBuilder path, float cx, float cy, float r, float angle, float sweep)
    {
        if (MathF.Abs(sweep) >= 359.9f)
        {
            float half = sweep / 2f;
            path.ArcTo(cx - r, cy - r, r * 2, r * 2, angle, half);
            path.ArcTo(cx - r, cy - r, r * 2, r * 2, angle + half, sweep - half);
        }
        else
        {
            path.ArcTo(cx - r, cy - r, r * 2, r * 2, angle, sweep);
        }
    }

    /// <summary>
    /// Original slice index at (x, y), or -1. Mirrors Render's start/sweep
    /// convention over the same filtered slice list the renderer received.
    /// </summary>
    public static int HitTestSlice(
        Rectangle plot,
        float donutRatio,
        IReadOnlyList<(int Index, double Value)> slices,
        int x,
        int y
    )
    {
        double total = 0;
        foreach (var (_, v) in slices)
            total += Sanitize(v);
        if (total <= 0)
            return -1;

        var (cx, cy, radius, inner) = Geometry(plot, donutRatio);

        float dx = x - cx,
            dy = y - cy;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist > radius || dist < inner)
            return -1;

        float deg = MathF.Atan2(dy, dx) * 180f / MathF.PI; // -180..180, 0 = 3 o'clock
        float rel = (deg - StartAngle + 360f) % 360f; // 0 at 12 o'clock, clockwise

        float angle = 0f;
        foreach (var (index, value) in slices)
        {
            float sweep = (float)(Sanitize(value) / total * 360.0);
            if (rel < angle + sweep)
                return index;
            angle += sweep;
        }
        return slices.Count > 0 ? slices[^1].Index : -1;
    }
}
