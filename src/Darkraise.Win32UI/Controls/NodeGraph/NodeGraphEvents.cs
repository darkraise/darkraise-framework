namespace Darkraise.Win32UI.Controls;

/// <summary>Raised before and after a connection is made. Cancel the "creating" phase to veto it.</summary>
public sealed class GraphConnectionEventArgs(GraphConnection connection) : EventArgs
{
    public GraphConnection Connection { get; } = connection;

    /// <summary>The edge that was created. Null during the cancelable phase.</summary>
    public GraphEdge? Edge { get; init; }

    public bool Cancel { get; set; }
}

/// <summary>
/// A drag-to-connect from a source end released with no snap target. <see cref="CanvasPoint"/> is in graph space,
/// like <see cref="GraphContextEventArgs.Position"/>, so a node added there lands under the pointer at any pan or zoom.
/// </summary>
public sealed class GraphConnectionDroppedEventArgs(GraphNode source, string? sourceHandleId, GraphPoint canvasPoint) : EventArgs
{
    public GraphNode Source { get; } = source;

    /// <summary>The handle an edge from this end would record; null for a perimeter-attached node, which records none.</summary>
    public string? SourceHandleId { get; } = sourceHandleId;

    public GraphPoint CanvasPoint { get; } = canvasPoint;
}

/// <summary>Raised before and after nodes, edges and annotations are deleted. Cancel the "deleting"
/// phase to veto it. The annotation list is a third parameter with a default so every existing
/// two-argument construction keeps compiling.</summary>
public sealed class GraphDeletionEventArgs(
    IReadOnlyList<GraphNode> nodes,
    IReadOnlyList<GraphEdge> edges,
    IReadOnlyList<GraphAnnotation>? annotations = null
) : EventArgs
{
    public IReadOnlyList<GraphNode> Nodes { get; } = nodes;

    public IReadOnlyList<GraphEdge> Edges { get; } = edges;

    public IReadOnlyList<GraphAnnotation> Annotations { get; } = annotations ?? [];

    public bool Cancel { get; set; }
}

/// <summary>
/// Raised once a move settles — a completed pointer drag or a keyboard nudge — carrying enough to
/// support an undo stack later. A drag that ended where it started raises nothing.
/// </summary>
public sealed class GraphNodeDragEventArgs(
    IReadOnlyList<GraphNode> nodes,
    IReadOnlyList<GraphPoint> from,
    IReadOnlyList<GraphPoint> to
) : EventArgs
{
    public IReadOnlyList<GraphNode> Nodes { get; } = nodes;

    public IReadOnlyList<GraphPoint> From { get; } = from;

    public IReadOnlyList<GraphPoint> To { get; } = to;
}

/// <summary>Raised before and after an edge is repointed. Cancel the "reconnecting" phase to veto it.</summary>
public sealed class GraphEdgeReconnectEventArgs(GraphEdge edge, GraphConnection from, GraphConnection to) : EventArgs
{
    public GraphEdge Edge { get; } = edge;

    public GraphConnection From { get; } = from;

    public GraphConnection To { get; } = to;

    public bool Cancel { get; set; }
}

/// <summary>
/// Raised once an interactive resize settles, carrying enough for an undo stack. Position travels
/// with the size because a top or left grip writes X/Y as well: replaying the dimensions alone
/// would restore the size and leave the node displaced.
/// </summary>
public sealed class GraphNodeResizeEventArgs(
    GraphNode node,
    GraphPoint fromPosition,
    float fromWidth,
    float fromHeight,
    GraphPoint toPosition,
    float toWidth,
    float toHeight
) : EventArgs
{
    public GraphNode Node { get; } = node;

    public GraphPoint FromPosition { get; } = fromPosition;

    public float FromWidth { get; } = fromWidth;

    public float FromHeight { get; } = fromHeight;

    public GraphPoint ToPosition { get; } = toPosition;

    public float ToWidth { get; } = toWidth;

    public float ToHeight { get; } = toHeight;
}

/// <summary>A node the user acted on directly, rather than one the graph moved or selected itself.</summary>
public sealed class GraphNodeEventArgs(GraphNode node) : EventArgs
{
    public GraphNode Node { get; } = node;
}

/// <summary>
/// Where a context request landed and what was under it. The position is in GRAPH space, not
/// screen space, so a consumer placing something at the point the user asked for does not have to
/// undo the viewport transform itself — and the placement stays correct at any pan or zoom.
/// </summary>
public sealed class GraphContextEventArgs(GraphPoint position, GraphNode? node, GraphEdge? edge) : EventArgs
{
    public GraphPoint Position { get; } = position;

    /// <summary>The node under the pointer, or null over an edge or blank canvas.</summary>
    public GraphNode? Node { get; } = node;

    /// <summary>The edge under the pointer, or null when a node claimed the point or it was blank.</summary>
    public GraphEdge? Edge { get; } = edge;
}

/// <summary>
/// One node object swapped for another carrying the same id. Distinct from an add and a remove
/// because identity in this model is the id string: the replaced node's incident edges and its
/// selection both survive, so a consumer rebuilding state from a remove-then-add pair would tear
/// down and restore things that never left the graph.
/// </summary>
public sealed class GraphNodeReplacedEventArgs(GraphNode previous, GraphNode current) : EventArgs
{
    public GraphNode Previous { get; } = previous;

    public GraphNode Current { get; } = current;
}

/// <summary>An edge the graph reports on. Mirrors <see cref="GraphNodeEventArgs"/>.</summary>
public sealed class GraphEdgeEventArgs(GraphEdge edge) : EventArgs
{
    public GraphEdge Edge { get; } = edge;
}

/// <summary>
/// One edge object swapped for another carrying the same id. See
/// <see cref="GraphNodeReplacedEventArgs"/> for why this is not a remove followed by an add.
/// </summary>
public sealed class GraphEdgeReplacedEventArgs(GraphEdge previous, GraphEdge current) : EventArgs
{
    public GraphEdge Previous { get; } = previous;

    public GraphEdge Current { get; } = current;
}

/// <summary>An annotation the graph reports on. Mirrors <see cref="GraphNodeEventArgs"/>.</summary>
public sealed class GraphAnnotationEventArgs(GraphAnnotation annotation) : EventArgs
{
    public GraphAnnotation Annotation { get; } = annotation;
}

/// <summary>An annotation was moved or resized by a gesture. Both rectangles travel so a command stack can restore the first.</summary>
public sealed class GraphAnnotationBoundsEventArgs(GraphAnnotation annotation, GraphBounds from, GraphBounds to) : EventArgs
{
    public GraphAnnotation Annotation { get; } = annotation;

    public GraphBounds From { get; } = from;

    public GraphBounds To { get; } = to;
}

/// <summary>The rectangle a draw-annotation gesture swept out. The host creates the annotation; the canvas only reports the shape.</summary>
public sealed class GraphAnnotationDrawnEventArgs(GraphBounds bounds) : EventArgs
{
    public GraphBounds Bounds { get; } = bounds;
}

/// <summary>An inline label edit committed a different string. Exactly one of Node / Edge / Annotation is set.</summary>
public sealed class GraphLabelEditedEventArgs(
    GraphNode? node,
    GraphEdge? edge,
    string? previous,
    string? current,
    GraphAnnotation? annotation = null
) : EventArgs
{
    public GraphNode? Node { get; } = node;

    public GraphEdge? Edge { get; } = edge;

    public string? Previous { get; } = previous;

    public string? Current { get; } = current;

    /// <summary>Set only when an annotation's caption was edited; <see cref="Node"/> and <see cref="Edge"/> are then null.</summary>
    public GraphAnnotation? Annotation { get; } = annotation;
}

/// <summary>A z-order command changed the ZIndex of the selection. Both lists align with <see cref="Nodes"/>.</summary>
public sealed class GraphZOrderEventArgs(IReadOnlyList<GraphNode> nodes, IReadOnlyList<int> from, IReadOnlyList<int> to)
    : EventArgs
{
    public IReadOnlyList<GraphNode> Nodes { get; } = nodes;

    public IReadOnlyList<int> From { get; } = from;

    public IReadOnlyList<int> To { get; } = to;
}

/// <summary>An edge's waypoints were edited by a gesture. Carries both lists so a command stack can restore the previous one.</summary>
public sealed class GraphEdgeWaypointsEventArgs(GraphEdge edge, IReadOnlyList<GraphPoint> from, IReadOnlyList<GraphPoint> to)
    : EventArgs
{
    public GraphEdge Edge { get; } = edge;

    public IReadOnlyList<GraphPoint> From { get; } = from;

    public IReadOnlyList<GraphPoint> To { get; } = to;
}
