namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Bows an edge sideways so several connections between the same pair of handles stay
/// distinguishable. Without it they route identically, paint on top of each other, and every one
/// but the first is unpickable — <see cref="NodeGraph.EdgeAt"/> returns the first hit.
/// <para/>
/// A non-zero <see cref="Separation"/> replaces the inner router's shape with a cubic bow between
/// the same two endpoints; a zero separation returns the inner path untouched. That is why an inner
/// router is taken at all: the first edge of a parallel set keeps whatever shape the graph's
/// routing mode gives it, and only its neighbours are bowed away from it.
/// <para/>
/// The consequence, which a caller on a step or straight routing mode should expect: within one
/// parallel set the unbowed member keeps that mode's shape while every bowed sibling is a curve. On
/// a graph routing with beziers the two families coincide and it never shows.
/// </summary>
public sealed class ParallelEdgeRouter(IEdgeRouter inner, float separation) : IEdgeRouter
{
    /// <summary>
    /// Displacing both control points of a cubic by d moves its midpoint by 3/4 d, so the controls
    /// travel 4/3 of the requested separation and the visible gap is the number the caller asked
    /// for. Geometry, not a themed value.
    /// </summary>
    private const float ControlPointToMidpoint = 4f / 3f;

    /// <summary>Below this the chord is degenerate and its perpendicular is not computable.</summary>
    private const float MinimumChordLength = 1e-4f;

    public IEdgeRouter Inner { get; } = inner ?? throw new ArgumentNullException(nameof(inner));

    /// <summary>
    /// How far the middle of the edge is pushed off the straight line between its endpoints, in
    /// graph units. Signed: opposite signs bow to opposite sides, so a caller fanning N parallel
    /// edges alternates the sign to keep them centred on the original route.
    /// </summary>
    public float Separation { get; } = separation;

    public EdgePath Route(in EdgeRouteContext context)
    {
        var path = Inner.Route(context);
        if (Separation == 0f)
            return path;

        var source = context.Source;
        var target = context.Target;
        float dx = target.X - source.X;
        float dy = target.Y - source.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);

        // A self-link arrives here with both endpoints at the same point. Dividing by that length
        // would put NaN into every control point, and a NaN path paints nothing and hit-tests as a
        // miss — a silent disappearance rather than an error.
        if (length < MinimumChordLength)
            return path;

        float normalX = -dy / length;
        float normalY = dx / length;
        float offset = Separation * ControlPointToMidpoint;

        var control1 = new GraphPoint(source.X + dx / 3f + normalX * offset, source.Y + dy / 3f + normalY * offset);
        var control2 = new GraphPoint(source.X + dx * 2f / 3f + normalX * offset, source.Y + dy * 2f / 3f + normalY * offset);

        return BezierEdgeRouter.BuildCubic(source, control1, control2, target);
    }
}
