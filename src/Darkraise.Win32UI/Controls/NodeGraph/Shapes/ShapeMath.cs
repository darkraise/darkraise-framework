namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

internal static class ShapeMath
{
    [ThemeExempt("label geometry in graph units, not themed chrome")]
    internal const float LabelPad = 6f;

    [ThemeExempt("label geometry in graph units, not themed chrome")]
    internal const float LabelStripHeight = 18f;

    [ThemeExempt("label geometry in graph units, not themed chrome")]
    internal const float LabelStripGap = 4f;

    /// <summary>A strip narrower than this elides almost any label; small shapes (events, actors)
    /// borrow width from the space beside them, centred on the node.</summary>
    [ThemeExempt("label geometry in graph units, not themed chrome")]
    internal const float MinLabelStripWidth = 120f;

    /// <summary>
    /// The farthest point where the ray from <paramref name="centre"/> toward <paramref name="target"/>
    /// crosses the closed polygon. Farthest, not nearest, so a concave outline (a cloud's lobes)
    /// attaches on its outer skin. A ray that crosses nothing — a degenerate polygon — returns the
    /// centre itself.
    /// </summary>
    [ThemeExempt("ray intersection epsilons and a unit fallback direction — geometry, not themed chrome")]
    internal static GraphPoint RayToPolygon(GraphPoint centre, GraphPoint target, ReadOnlySpan<GraphPoint> vertices)
    {
        float dx = target.X - centre.X;
        float dy = target.Y - centre.Y;
        if (dx * dx + dy * dy < 0.0001f)
        {
            dx = 1f;
            dy = 0f;
        }

        float bestT = -1f;
        for (int i = 0; i < vertices.Length; i++)
        {
            var a = vertices[i];
            var b = vertices[(i + 1) % vertices.Length];
            float ex = b.X - a.X;
            float ey = b.Y - a.Y;
            float denominator = dx * ey - dy * ex;
            if (MathF.Abs(denominator) < 1e-6f)
                continue;

            float t = ((a.X - centre.X) * ey - (a.Y - centre.Y) * ex) / denominator;
            float u = ((a.X - centre.X) * dy - (a.Y - centre.Y) * dx) / denominator;
            if (t >= 0f && u >= 0f && u <= 1f && t > bestT)
                bestT = t;
        }

        return bestT < 0f ? centre : new GraphPoint(centre.X + dx * bestT, centre.Y + dy * bestT);
    }

    internal static ShapeRect LabelInset(float w, float h, float insetX, float insetY) =>
        new(insetX, insetY, MathF.Max(0f, w - insetX * 2f), MathF.Max(0f, h - insetY * 2f));

    internal static ShapeRect LabelStrip(float w, float h, LabelPlacement placement)
    {
        float width = MathF.Max(w, MinLabelStripWidth);
        float x = (w - width) / 2f;
        return placement == LabelPlacement.Above
            ? new ShapeRect(x, -LabelStripGap - LabelStripHeight, width, LabelStripHeight)
            : new ShapeRect(x, h + LabelStripGap, width, LabelStripHeight);
    }

    /// <summary>
    /// Shrinks <paramref name="text"/> one character at a time, appending an ellipsis, until it
    /// measures within <paramref name="room"/>. Shared by every caption painter — a shape's own
    /// label and the host's outside caption alike — so a name too wide for its strip degrades the
    /// same way everywhere rather than one path clipping past the strip it was measured against.
    /// </summary>
    internal static string Elide(IDrawingContext ctx, string text, float room, float fontSize)
    {
        var family = ThemeManager.Current.FontFamily;
        for (int len = text.Length - 1; len > 0; len--)
        {
            string candidate = string.Concat(text.AsSpan(0, len), "…");
            var (cw, _) = ctx.MeasureText(candidate, family, fontSize, 0);
            if (cw <= room)
                return candidate;
        }

        return "…";
    }
}
