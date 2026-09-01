namespace Darkraise.Win32UI.Controls;

/// <summary>A direct line between the two handles, through any waypoints. Ports xyflow's <c>getStraightPath</c>.</summary>
public sealed class StraightEdgeRouter : IEdgeRouter
{
    public static StraightEdgeRouter Instance { get; } = new();

    public EdgePath Route(in EdgeRouteContext context)
    {
        List<GraphPoint> points = [context.Source];
        if (context.Waypoints is { Count: > 0 } waypoints)
            points.AddRange(waypoints);
        points.Add(context.Target);

        var path = new EdgePath { LabelAnchor = Midpoint(points) };
        path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, points[0]));
        for (int i = 1; i < points.Count; i++)
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, points[i]));
        return path;
    }

    /// <summary>The point halfway along the polyline's length, so a label sits on the line even when the bends are uneven.</summary>
    private static GraphPoint Midpoint(List<GraphPoint> points)
    {
        float total = 0f;
        for (int i = 1; i < points.Count; i++)
            total += Distance(points[i - 1], points[i]);

        float half = total / 2f;
        float walked = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            float segment = Distance(points[i - 1], points[i]);
            if (walked + segment >= half && segment > 0f)
            {
                float t = (half - walked) / segment;
                return new GraphPoint(
                    points[i - 1].X + (points[i].X - points[i - 1].X) * t,
                    points[i - 1].Y + (points[i].Y - points[i - 1].Y) * t
                );
            }

            walked += segment;
        }

        return points[^1];
    }

    private static float Distance(GraphPoint a, GraphPoint b) =>
        MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
