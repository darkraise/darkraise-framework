namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("arrowhead length in graph units - edge geometry, not themed chrome")]
    private const float MarkerLength = 10f;

    [ThemeExempt("arrowhead half-width in graph units - edge geometry")]
    private const float MarkerHalfWidth = 5f;

    [ThemeExempt("padding around edge-label text in graph units - label geometry")]
    private const float LabelPadding = 4f;

    internal (GraphPoint Tip, float AngleRadians)? MarkerPlacementForTests(GraphEdge edge, bool atEnd) =>
        MarkerPlacement(edge, atEnd);

    /// <summary>
    /// Where an arrowhead sits and which way it points. The direction is the tangent at the
    /// endpoint, read off the last (or first) pair of flattened polyline points, so it is correct
    /// for every router including the filleted smooth-step without any per-router branch.
    /// </summary>
    private (GraphPoint Tip, float AngleRadians)? MarkerPlacement(GraphEdge edge, bool atEnd)
    {
        if ((atEnd ? edge.MarkerEnd : edge.MarkerStart) == GraphMarker.None)
            return null;

        var polyline = PolylineFor(edge);
        if (polyline.Count < 2)
            return null;

        var tip = atEnd ? polyline[^1] : polyline[0];
        if (DistinctInwardPoint(polyline, atEnd, tip) is not { } inward)
            return null;

        return (tip, MathF.Atan2(tip.Y - inward.Y, tip.X - inward.X));
    }

    /// <summary>
    /// Walks inward from the tip until a point differs from it by more than a small epsilon. A
    /// flattened polyline can repeat the tip's coordinates — a zero-length edge (source and target
    /// handle landing on the same graph point), or a fully collapsed Bezier control hull — so the
    /// immediately adjacent point is not guaranteed distinct, for any router. Null when the whole
    /// polyline has collapsed to one location: there is then no direction for the arrow to point in,
    /// and painting one anyway would be worse than painting nothing.
    /// </summary>
    private static GraphPoint? DistinctInwardPoint(IReadOnlyList<GraphPoint> polyline, bool atEnd, GraphPoint tip)
    {
        // 0.001f is the same point-coincidence tolerance ArcCorner already uses in this file;
        // comparing squared distance instead of taking a sqrt matches how DistanceToSegment avoids
        // one for its own zero-length guard.
        const float epsilon = 0.001f;
        const float epsilonSquared = epsilon * epsilon;

        if (atEnd)
        {
            for (int i = polyline.Count - 2; i >= 0; i--)
                if (DistanceSquared(polyline[i], tip) > epsilonSquared)
                    return polyline[i];
        }
        else
        {
            for (int i = 1; i < polyline.Count; i++)
                if (DistanceSquared(polyline[i], tip) > epsilonSquared)
                    return polyline[i];
        }

        return null;
    }

    private static float DistanceSquared(GraphPoint a, GraphPoint b)
    {
        float dx = a.X - b.X;
        float dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    private void PaintMarker(IDrawingContext ctx, GraphEdge edge, bool atEnd, Color color, float thickness)
    {
        if (MarkerPlacement(edge, atEnd) is not { } placement)
            return;

        var (tip, angle) = placement;
        float cos = MathF.Cos(angle);
        float sin = MathF.Sin(angle);

        // Base centre sits MarkerLength back along the tangent; the two wings straddle it.
        float baseX = tip.X - cos * MarkerLength;
        float baseY = tip.Y - sin * MarkerLength;
        var left = new GraphPoint(baseX - sin * MarkerHalfWidth, baseY + cos * MarkerHalfWidth);
        var right = new GraphPoint(baseX + sin * MarkerHalfWidth, baseY - cos * MarkerHalfWidth);

        var marker = atEnd ? edge.MarkerEnd : edge.MarkerStart;
        if (marker == GraphMarker.Arrow)
        {
            ctx.DrawLine(left.X, left.Y, tip.X, tip.Y, color, thickness);
            ctx.DrawLine(right.X, right.Y, tip.X, tip.Y, color, thickness);
            return;
        }

        using var path = ctx.CreatePath();
        path.MoveTo(tip.X, tip.Y);
        path.LineTo(left.X, left.Y);
        path.LineTo(right.X, right.Y);
        path.CloseFigure();
        ctx.FillPath(path, color);
    }

    /// <summary>Paint an edge's label text centred on its router-computed anchor, over an optional
    /// filled chip so it stays legible where the label crosses its own line.</summary>
    private void PaintEdgeLabel(IDrawingContext ctx, GraphEdge edge)
    {
        if (string.IsNullOrEmpty(edge.Label) || PathFor(edge) is not { } path)
            return;

        float fontSize = Tokens.FontSizeCaption;
        var (textW, textH) = ctx.MeasureText(edge.Label, Tokens.FontFamily, fontSize, 0);
        var anchor = path.LabelAnchor;
        float x = anchor.X - textW / 2f;
        float y = anchor.Y - textH / 2f;

        // Spec 2 6.3 asks for a rounded chip, and a square one reads as a different component
        // beside every other rounded surface in the theme.
        if (edge.LabelBackground)
            ctx.FillRoundedRect(
                x - LabelPadding,
                y - LabelPadding,
                textW + LabelPadding * 2f,
                textH + LabelPadding * 2f,
                Tokens.RadiusSm,
                Tokens.SurfaceRaised
            );

        ctx.DrawText(edge.Label ?? "", Tokens.FontFamily, fontSize, 0, Tokens.ForegroundMuted, x, y, textW, textH);
    }
}
