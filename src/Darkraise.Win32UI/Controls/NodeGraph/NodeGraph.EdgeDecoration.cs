namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    [ThemeExempt("arrowhead length in graph units - edge geometry, not themed chrome")]
    private const float MarkerLength = 10f;

    [ThemeExempt("arrowhead half-width in graph units - edge geometry")]
    private const float MarkerHalfWidth = 5f;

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
        var inward = atEnd ? polyline[^2] : polyline[1];
        return (tip, MathF.Atan2(tip.Y - inward.Y, tip.X - inward.X));
    }

    private void PaintMarker(IDrawingContext ctx, GraphEdge edge, bool atEnd, Color color)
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
            ctx.DrawLine(left.X, left.Y, tip.X, tip.Y, color, edge.StrokeWidth);
            ctx.DrawLine(right.X, right.Y, tip.X, tip.Y, color, edge.StrokeWidth);
            return;
        }

        using var path = ctx.CreatePath();
        path.MoveTo(tip.X, tip.Y);
        path.LineTo(left.X, left.Y);
        path.LineTo(right.X, right.Y);
        path.CloseFigure();
        ctx.FillPath(path, color);
    }
}
