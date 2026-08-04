namespace Darkraise.Win32UI.Controls;

/// <summary>A direct line between the two handles. Ports xyflow's <c>getStraightPath</c>.</summary>
public sealed class StraightEdgeRouter : IEdgeRouter
{
    public static StraightEdgeRouter Instance { get; } = new();

    public EdgePath Route(in EdgeRouteContext context)
    {
        var path = new EdgePath
        {
            LabelAnchor = new GraphPoint((context.Source.X + context.Target.X) / 2f, (context.Source.Y + context.Target.Y) / 2f),
        };
        path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, context.Source));
        path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, context.Target));
        return path;
    }
}
