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

    [ThemeExempt("the stroke width the marker constants were drawn for; markers scale relative to it")]
    private const float MarkerReferenceWidth = 2f;

    [ThemeExempt("marker proportions relative to the base arrowhead - edge geometry, not themed chrome")]
    private void PaintMarker(IDrawingContext ctx, GraphEdge edge, bool atEnd, Color color, float thickness)
    {
        if (MarkerPlacement(edge, atEnd) is not { } placement)
            return;

        var (tip, angle) = placement;
        float cos = MathF.Cos(angle);
        float sin = MathF.Sin(angle);

        // Every dimension scales with the stroke, so a heavier line gets a proportionally larger
        // head instead of a thin tip on a fat line. The reference width keeps the default size.
        float scale = thickness / MarkerReferenceWidth;
        float length = MarkerLength * scale;
        float half = MarkerHalfWidth * scale;

        GraphPoint Back(float distance) => new(tip.X - cos * distance, tip.Y - sin * distance);
        GraphPoint Across(GraphPoint at, float offset) => new(at.X - sin * offset, at.Y + cos * offset);

        var marker = atEnd ? edge.MarkerEnd : edge.MarkerStart;
        var baseCentre = Back(length);
        var left = Across(baseCentre, half);
        var right = Across(baseCentre, -half);

        switch (marker)
        {
            case GraphMarker.Arrow:
                ctx.DrawLine(left.X, left.Y, tip.X, tip.Y, color, thickness);
                ctx.DrawLine(right.X, right.Y, tip.X, tip.Y, color, thickness);
                return;

            case GraphMarker.ArrowOpen:
            {
                var farBase = Back(length * 1.4f);
                var l = Across(farBase, half);
                var r = Across(farBase, -half);
                ctx.DrawLine(l.X, l.Y, tip.X, tip.Y, color, thickness);
                ctx.DrawLine(r.X, r.Y, tip.X, tip.Y, color, thickness);
                return;
            }

            case GraphMarker.ArrowClosed:
                FillPolygon(ctx, color, tip, left, right);
                return;

            case GraphMarker.TriangleHollow:
                FillPolygon(ctx, Tokens.SurfaceSunken, tip, left, right);
                StrokePolygon(ctx, color, thickness, tip, left, right);
                return;

            case GraphMarker.DiamondFilled:
            case GraphMarker.DiamondHollow:
            {
                var back = Back(length * 2f);
                if (marker == GraphMarker.DiamondFilled)
                {
                    FillPolygon(ctx, color, tip, left, back, right);
                }
                else
                {
                    FillPolygon(ctx, Tokens.SurfaceSunken, tip, left, back, right);
                    StrokePolygon(ctx, color, thickness, tip, left, back, right);
                }
                return;
            }

            case GraphMarker.Circle:
            case GraphMarker.CircleHollow:
            {
                var centre = Back(half);
                if (marker == GraphMarker.Circle)
                {
                    ctx.FillEllipse(centre.X - half, centre.Y - half, half * 2f, half * 2f, color);
                }
                else
                {
                    ctx.FillEllipse(centre.X - half, centre.Y - half, half * 2f, half * 2f, Tokens.SurfaceSunken);
                    ctx.DrawEllipse(centre.X - half, centre.Y - half, half * 2f, half * 2f, color, thickness);
                }
                return;
            }

            case GraphMarker.Bar:
            {
                var at = Back(thickness);
                var l = Across(at, half);
                var r = Across(at, -half);
                ctx.DrawLine(l.X, l.Y, r.X, r.Y, color, thickness);
                return;
            }

            case GraphMarker.CrowsFoot:
            {
                var l = Across(tip, half);
                var r = Across(tip, -half);
                ctx.DrawLine(baseCentre.X, baseCentre.Y, l.X, l.Y, color, thickness);
                ctx.DrawLine(baseCentre.X, baseCentre.Y, r.X, r.Y, color, thickness);
                ctx.DrawLine(baseCentre.X, baseCentre.Y, tip.X, tip.Y, color, thickness);
                return;
            }

            case GraphMarker.Square:
            {
                var near = Back(0f);
                var far = Back(half * 2f);
                FillPolygon(ctx, color, Across(near, half), Across(near, -half), Across(far, -half), Across(far, half));
                return;
            }
        }
    }

    private static void FillPolygon(IDrawingContext ctx, Color color, params GraphPoint[] points)
    {
        using var path = ctx.CreatePath();
        path.MoveTo(points[0].X, points[0].Y);
        for (int i = 1; i < points.Length; i++)
            path.LineTo(points[i].X, points[i].Y);
        path.CloseFigure();
        ctx.FillPath(path, color);
    }

    private static void StrokePolygon(IDrawingContext ctx, Color color, float thickness, params GraphPoint[] points)
    {
        using var path = ctx.CreatePath();
        path.MoveTo(points[0].X, points[0].Y);
        for (int i = 1; i < points.Length; i++)
            path.LineTo(points[i].X, points[i].Y);
        path.CloseFigure();
        ctx.StrokePath(path, color, thickness);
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
