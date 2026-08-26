namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Theming;

/// <summary>
/// An orthogonal edge with rounded corners. Ports xyflow's <c>getSmoothStepPath</c>: each
/// endpoint steps away from its node, the two runs meet on a shared mid-axis, and the corners
/// are filleted.
/// </summary>
public sealed class SmoothStepEdgeRouter : IEdgeRouter
{
    public static SmoothStepEdgeRouter Instance { get; } = new();

    public EdgePath Route(in EdgeRouteContext context) => Build(context, context.BorderRadius);

    internal static EdgePath Build(in EdgeRouteContext context, float radius)
    {
        var points = Polyline(context);
        return Emit(points, radius);
    }

    internal static List<GraphPoint> Polyline(in EdgeRouteContext context)
    {
        var s = context.Source;
        var t = context.Target;
        var sOff = Step(s, context.SourceSide, context.Offset);
        var tOff = Step(t, context.TargetSide, context.Offset);

        List<GraphPoint> points = [s, sOff];

        if (context.Waypoints is { Count: > 0 } waypoints)
        {
            // Each leg between consecutive control points is an L: horizontal first, then vertical,
            // so every waypoint is reached by axis-aligned runs and the fillet pass can round it.
            var previous = sOff;
            bool first = true;
            foreach (var waypoint in waypoints)
            {
                // The first leg must not run back through the source: when the waypoint lies
                // behind a Left/Right exit, go vertical first so the offset run survives Simplify.
                bool behind =
                    first
                    && context.SourceSide switch
                    {
                        HandleSide.Right => waypoint.X < previous.X,
                        HandleSide.Left => waypoint.X > previous.X,
                        _ => false,
                    };
                points.Add(behind ? new GraphPoint(previous.X, waypoint.Y) : new GraphPoint(waypoint.X, previous.Y));
                points.Add(waypoint);
                previous = waypoint;
                first = false;
            }

            points.Add(new GraphPoint(tOff.X, previous.Y));
            points.Add(tOff);
            points.Add(t);
            return Simplify(points);
        }

        bool horizontal = context.SourceSide is HandleSide.Left or HandleSide.Right;

        // A channelled edge turns where the graph put its channel, which lies in the gap between
        // the two nodes; the step-away offsets are then implied by the channel and dropped, so a
        // gap narrower than two offsets still routes forwards instead of looping back.
        if (context.StepAt is { } step)
        {
            if (horizontal && Between(step, s.X, t.X))
                return Simplify([s, new GraphPoint(step, s.Y), new GraphPoint(step, t.Y), t]);
            if (!horizontal && Between(step, s.Y, t.Y))
                return Simplify([s, new GraphPoint(s.X, step), new GraphPoint(t.X, step), t]);
        }

        if (horizontal)
        {
            bool forwards = context.SourceSide == HandleSide.Right ? sOff.X <= tOff.X : sOff.X >= tOff.X;
            if (forwards)
            {
                float midX = (sOff.X + tOff.X) / 2f;
                points.Add(new GraphPoint(midX, sOff.Y));
                points.Add(new GraphPoint(midX, tOff.Y));
            }
            else
            {
                float midY = (sOff.Y + tOff.Y) / 2f;
                points.Add(new GraphPoint(sOff.X, midY));
                points.Add(new GraphPoint(tOff.X, midY));
            }
        }
        else
        {
            bool forwards = context.SourceSide == HandleSide.Bottom ? sOff.Y <= tOff.Y : sOff.Y >= tOff.Y;
            if (forwards)
            {
                float midY = (sOff.Y + tOff.Y) / 2f;
                points.Add(new GraphPoint(sOff.X, midY));
                points.Add(new GraphPoint(tOff.X, midY));
            }
            else
            {
                float midX = (sOff.X + tOff.X) / 2f;
                points.Add(new GraphPoint(midX, sOff.Y));
                points.Add(new GraphPoint(midX, tOff.Y));
            }
        }

        points.Add(tOff);
        points.Add(t);
        return Simplify(points);
    }

    private static bool Between(float value, float a, float b) => value > MathF.Min(a, b) && value < MathF.Max(a, b);

    private static GraphPoint Step(GraphPoint from, HandleSide side, float offset) =>
        side switch
        {
            HandleSide.Left => new GraphPoint(from.X - offset, from.Y),
            HandleSide.Right => new GraphPoint(from.X + offset, from.Y),
            HandleSide.Top => new GraphPoint(from.X, from.Y - offset),
            _ => new GraphPoint(from.X, from.Y + offset),
        };

    /// <summary>Drop duplicate and collinear points so no zero-length corner survives.</summary>
    internal static List<GraphPoint> Simplify(List<GraphPoint> points)
    {
        const float epsilon = 0.001f;
        List<GraphPoint> result = [points[0]];

        for (int i = 1; i < points.Count; i++)
        {
            var candidate = points[i];
            var last = result[^1];
            if (MathF.Abs(candidate.X - last.X) < epsilon && MathF.Abs(candidate.Y - last.Y) < epsilon)
                continue;

            if (result.Count >= 2)
            {
                var prev = result[^2];
                bool collinearX = MathF.Abs(prev.X - last.X) < epsilon && MathF.Abs(last.X - candidate.X) < epsilon;
                bool collinearY = MathF.Abs(prev.Y - last.Y) < epsilon && MathF.Abs(last.Y - candidate.Y) < epsilon;
                if (collinearX || collinearY)
                    result[^1] = candidate;
                else
                    result.Add(candidate);
            }
            else
            {
                result.Add(candidate);
            }
        }

        return result;
    }

    internal static EdgePath Emit(List<GraphPoint> points, float radius)
    {
        var path = new EdgePath { LabelAnchor = MidpointAlong(points) };
        path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, points[0]));

        for (int i = 1; i < points.Count; i++)
        {
            bool isCorner = i < points.Count - 1;
            if (!isCorner || radius <= 0f)
            {
                path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, points[i]));
                continue;
            }

            var prev = points[i - 1];
            var corner = points[i];
            var next = points[i + 1];
            float inLength = Distance(prev, corner);
            float outLength = Distance(corner, next);
            float r = MathF.Min(radius, MathF.Min(inLength, outLength) / 2f);
            if (r <= 0f)
            {
                path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, corner));
                continue;
            }

            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, Along(corner, prev, r)));
            path.Add(
                new EdgeSegment(
                    EdgeSegmentKind.ArcTo,
                    Along(corner, next, r),
                    Radius: r,
                    Clockwise: IsClockwise(prev, corner, next)
                )
            );
        }

        return path;
    }

    // The standard 2D cross-product sign test for turn direction assumes a y-up axis, where a
    // positive cross product is a counter-clockwise turn. This framework's device space is
    // y-down, which mirrors the plane and flips that sense: here a positive cross product is the
    // clockwise turn (matching D2D1_SWEEP_DIRECTION_CLOCKWISE), and a negative one is
    // counter-clockwise.
    private static bool IsClockwise(GraphPoint a, GraphPoint b, GraphPoint c) =>
        (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X) > 0f;

    private static float Distance(GraphPoint a, GraphPoint b) =>
        MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>A point <paramref name="distance"/> from <paramref name="from"/> along the line to <paramref name="towards"/>.</summary>
    private static GraphPoint Along(GraphPoint from, GraphPoint towards, float distance)
    {
        float length = Distance(from, towards);
        if (length <= 0f)
            return from;
        float t = distance / length;
        return new GraphPoint(from.X + (towards.X - from.X) * t, from.Y + (towards.Y - from.Y) * t);
    }

    private static GraphPoint MidpointAlong(List<GraphPoint> points)
    {
        float total = 0f;
        for (int i = 1; i < points.Count; i++)
            total += Distance(points[i - 1], points[i]);

        float half = total / 2f;
        float walked = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            float segment = Distance(points[i - 1], points[i]);
            if (walked + segment >= half)
                return Along(points[i - 1], points[i], half - walked);
            walked += segment;
        }

        return points[^1];
    }
}

/// <summary>Orthogonal edges with square corners — smooth-step with a zero corner radius.</summary>
public sealed class StepEdgeRouter : IEdgeRouter
{
    public static StepEdgeRouter Instance { get; } = new();

    [ThemeExempt("0f here means \"no corner radius\" (square corners) — a routing parameter value, not themed UI chrome")]
    public EdgePath Route(in EdgeRouteContext context) => SmoothStepEdgeRouter.Build(context, 0f);
}
