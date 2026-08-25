namespace Darkraise.Win32UI.Controls;

/// <summary>The kind of a single step in an <see cref="EdgePath"/>.</summary>
public enum EdgeSegmentKind
{
    MoveTo,
    LineTo,
    CubicTo,
    ArcTo,
}

/// <summary>
/// One step of a routed edge. <see cref="Control1"/> and <see cref="Control2"/> apply to
/// <see cref="EdgeSegmentKind.CubicTo"/>; <see cref="Radius"/> and <see cref="Clockwise"/>
/// apply to <see cref="EdgeSegmentKind.ArcTo"/>.
/// </summary>
// DRUI020's [ThemeExempt] walk recognizes ClassDeclarationSyntax/StructDeclarationSyntax, not the
// RecordDeclarationSyntax a `record struct` actually parses to, so the attribute cannot reach a
// primary-constructor default here — the pragma is the documented fallback (ThemeExemptAttribute
// remarks). Radius 0f is not a theme value; it is "no arc for this segment".
#pragma warning disable DRUI020
public readonly record struct EdgeSegment(
    EdgeSegmentKind Kind,
    GraphPoint To,
    GraphPoint Control1 = default,
    GraphPoint Control2 = default,
    float Radius = 0f,
    bool Clockwise = true
);
#pragma warning restore DRUI020

/// <summary>
/// A routed edge in graph space, replayable into an <see cref="Graphics.IPathBuilder"/> for
/// painting and into a flattened polyline for hit-testing.
/// </summary>
public sealed class EdgePath
{
    private readonly List<EdgeSegment> _segments = [];

    public IReadOnlyList<EdgeSegment> Segments => _segments;

    /// <summary>Where an edge label would sit along the routed path.</summary>
    public GraphPoint LabelAnchor { get; set; }

    public void Add(EdgeSegment segment) => _segments.Add(segment);
}

/// <summary>
/// Everything a router needs: the two endpoints, the sides they leave from, and the shape options.
/// <see cref="StepAt"/> is where a step edge's crossing run sits — the x of the vertical run for a
/// horizontal edge, the y of the horizontal run for a vertical one — when the graph has assigned it
/// a channel; null leaves the run on the midpoint.
/// </summary>
// See the EdgeSegment pragma above: the same RecordDeclarationSyntax gap applies here. Curvature
// 0.25 / BorderRadius 5 / Offset 20 are xyflow's edge-routing constants, not themed UI chrome.
#pragma warning disable DRUI020
public readonly record struct EdgeRouteContext(
    GraphPoint Source,
    HandleSide SourceSide,
    GraphPoint Target,
    HandleSide TargetSide,
    float Curvature = 0.25f,
    float BorderRadius = 5f,
    float Offset = 20f,
    IReadOnlyList<GraphPoint>? Waypoints = null,
    float? StepAt = null
);
#pragma warning restore DRUI020

/// <summary>Computes the path an edge takes between two handles.</summary>
public interface IEdgeRouter
{
    EdgePath Route(in EdgeRouteContext context);
}
