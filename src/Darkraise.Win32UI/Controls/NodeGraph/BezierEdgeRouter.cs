namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The default curved edge. Ports xyflow's <c>getBezierPath</c>: control points extend from each
/// handle along its own axis, by half the distance when the edge runs forwards and by a
/// square-root falloff when it doubles back.
/// </summary>
public sealed class BezierEdgeRouter : IEdgeRouter
{
    public static BezierEdgeRouter Instance { get; } = new();

    public EdgePath Route(in EdgeRouteContext context)
    {
        var c1 = ControlPoint(context.Source, context.SourceSide, context.Target, context.Curvature);
        var c2 = ControlPoint(context.Target, context.TargetSide, context.Source, context.Curvature);
        return BuildCubic(context.Source, c1, c2, context.Target);
    }

    private static GraphPoint ControlPoint(GraphPoint from, HandleSide side, GraphPoint towards, float curvature) =>
        side switch
        {
            HandleSide.Left => new GraphPoint(from.X - Offset(from.X - towards.X, curvature), from.Y),
            HandleSide.Right => new GraphPoint(from.X + Offset(towards.X - from.X, curvature), from.Y),
            HandleSide.Top => new GraphPoint(from.X, from.Y - Offset(from.Y - towards.Y, curvature)),
            _ => new GraphPoint(from.X, from.Y + Offset(towards.Y - from.Y, curvature)),
        };

    private static float Offset(float distance, float curvature) =>
        distance >= 0f ? 0.5f * distance : curvature * 25f * MathF.Sqrt(-distance);

    internal static EdgePath BuildCubic(GraphPoint source, GraphPoint c1, GraphPoint c2, GraphPoint target)
    {
        var path = new EdgePath
        {
            LabelAnchor = new GraphPoint(
                source.X * 0.125f + c1.X * 0.375f + c2.X * 0.375f + target.X * 0.125f,
                source.Y * 0.125f + c1.Y * 0.375f + c2.Y * 0.375f + target.Y * 0.125f
            ),
        };
        path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, source));
        path.Add(new EdgeSegment(EdgeSegmentKind.CubicTo, target, c1, c2));
        return path;
    }
}

/// <summary>
/// A gentler curve whose control points sit on the axis midway between the handles. Ports
/// xyflow's <c>getSimpleBezierPath</c>.
/// </summary>
public sealed class SimpleBezierEdgeRouter : IEdgeRouter
{
    public static SimpleBezierEdgeRouter Instance { get; } = new();

    public EdgePath Route(in EdgeRouteContext context)
    {
        bool horizontal = context.SourceSide is HandleSide.Left or HandleSide.Right;
        GraphPoint c1,
            c2;

        if (horizontal)
        {
            float midX = (context.Source.X + context.Target.X) / 2f;
            c1 = new GraphPoint(midX, context.Source.Y);
            c2 = new GraphPoint(midX, context.Target.Y);
        }
        else
        {
            float midY = (context.Source.Y + context.Target.Y) / 2f;
            c1 = new GraphPoint(context.Source.X, midY);
            c2 = new GraphPoint(context.Target.X, midY);
        }

        return BezierEdgeRouter.BuildCubic(context.Source, c1, c2, context.Target);
    }
}
