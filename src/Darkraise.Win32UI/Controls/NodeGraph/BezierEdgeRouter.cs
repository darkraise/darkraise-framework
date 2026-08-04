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
        var c1 = Control(context.SourceSide, context.Source, context.Target);
        var c2 = Control(context.TargetSide, context.Target, context.Source);
        return BezierEdgeRouter.BuildCubic(context.Source, c1, c2, context.Target);
    }

    // Each control's axis comes from its OWN handle's side, not the source's — for an
    // opposite-side pair (Right/Left, Bottom/Top) both handles agree and this collapses to a
    // single shared axis, but a mixed pair (e.g. Right/Top) needs each control on its own axis.
    private static GraphPoint Control(HandleSide side, GraphPoint from, GraphPoint to) =>
        side is HandleSide.Left or HandleSide.Right
            ? new GraphPoint((from.X + to.X) / 2f, from.Y)
            : new GraphPoint(from.X, (from.Y + to.Y) / 2f);
}
