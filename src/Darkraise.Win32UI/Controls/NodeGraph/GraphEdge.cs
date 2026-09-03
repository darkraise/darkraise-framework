namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A directed link between two nodes. Edges are not controls — the canvas paints them beneath
/// the node children under the viewport transform.
/// </summary>
public sealed class GraphEdge
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    private string _sourceId = "";
    private string _targetId = "";

    /// <summary>
    /// The source node's id. Settable so edge reconnection can repoint an edge in place; `required`
    /// still guarantees it is supplied at construction, which is what this property was protecting.
    /// An empty id is never valid — ids key <see cref="GraphNodeCollection"/>/<see cref="GraphEdgeCollection"/>
    /// lookups — so it is rejected here rather than left to silently resolve to nothing.
    /// </summary>
    public required string SourceId
    {
        get => _sourceId;
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            if (_sourceId == value)
                return;

            string previous = _sourceId;
            _sourceId = value;
            Owner?.ReindexEdgeEndpoint(this, previous);
            Owner?.OnEdgeChanged(this);
        }
    }

    /// <summary>The target node's id. See <see cref="SourceId"/> for why this is settable and guarded.</summary>
    public required string TargetId
    {
        get => _targetId;
        set
        {
            ArgumentException.ThrowIfNullOrEmpty(value);
            if (_targetId == value)
                return;

            string previous = _targetId;
            _targetId = value;
            Owner?.ReindexEdgeEndpoint(this, previous);
            Owner?.OnEdgeChanged(this);
        }
    }

    private string? _sourceHandleId;
    private string? _targetHandleId;

    /// <summary>
    /// Null means "the node's first handle of the right kind"; empty means nothing at all. An empty
    /// id matches no handle, so the edge silently disappears from both render and hit-test — the
    /// same "silently resolve to nothing" failure the endpoint id guards exist to prevent.
    /// </summary>
    private static void RejectEmptyHandleId(string? value)
    {
        if (value is { Length: 0 })
            throw new ArgumentException("A handle id must be null or non-empty.", nameof(value));
    }

    /// <summary>
    /// Which source handle to leave from; null uses the node's first source handle. Settable for
    /// the same reason <see cref="SourceId"/> is: reconnection can snap onto a different handle on
    /// the same node, which changes only this, not <see cref="SourceId"/>.
    /// </summary>
    public string? SourceHandleId
    {
        get => _sourceHandleId;
        set
        {
            RejectEmptyHandleId(value);
            if (_sourceHandleId == value)
                return;
            _sourceHandleId = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    /// <summary>Which target handle to arrive at; null uses the node's first target handle. See
    /// <see cref="SourceHandleId"/> for why this is settable.</summary>
    public string? TargetHandleId
    {
        get => _targetHandleId;
        set
        {
            RejectEmptyHandleId(value);
            if (_targetHandleId == value)
                return;
            _targetHandleId = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private EdgeAttachmentOverride _sourceAttachment;
    private EdgeAttachmentOverride _targetAttachment;

    /// <summary>
    /// How this edge meets its source node, overriding <see cref="GraphNode.EdgeAttachment"/> for
    /// this edge alone; <see cref="EdgeAttachmentOverride.Inherit"/> follows the node. Moves the
    /// endpoint, so it reroutes rather than restyles.
    /// </summary>
    public EdgeAttachmentOverride SourceAttachment
    {
        get => _sourceAttachment;
        set
        {
            if (_sourceAttachment == value)
                return;
            _sourceAttachment = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    /// <summary>How this edge meets its target node. See <see cref="SourceAttachment"/>.</summary>
    public EdgeAttachmentOverride TargetAttachment
    {
        get => _targetAttachment;
        set
        {
            if (_targetAttachment == value)
                return;
            _targetAttachment = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private GraphEdgeRouting _routing = GraphEdgeRouting.Bezier;

    /// <summary>The requested path policy. <see cref="GraphEdgeRouting.Auto"/> may resolve to a
    /// straight or smooth-step rendered path without mutating this authored value.</summary>
    public GraphEdgeRouting Routing
    {
        get => _routing;
        set
        {
            if (_routing == value)
                return;
            _routing = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private IEdgeRouter? _customRouter;

    /// <summary>Overrides <see cref="Routing"/> when set.</summary>
    public IEdgeRouter? CustomRouter
    {
        get => _customRouter;
        set
        {
            if (ReferenceEquals(_customRouter, value))
                return;
            _customRouter = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private bool _selected;

    /// <summary>
    /// Whether this edge is in <see cref="NodeGraph.SelectedEdges"/>. Set only through
    /// <see cref="NodeGraph.SelectEdge"/> and its siblings — see <see cref="GraphNode.Selected"/>
    /// for why an externally set flag would strand itself. A selected edge paints 1.25x wider, and
    /// the stroke geometry is trimmed for that width, so the flip evicts it.
    /// </summary>
    public bool Selected
    {
        get => _selected;
        internal set
        {
            if (_selected == value)
                return;
            _selected = value;
            Owner?.OnEdgeStrokeWidthChanged(this);
        }
    }

    public bool Deletable { get; set; } = true;

    /// <summary>Whether either end of this edge can be dragged onto a different handle.</summary>
    public bool Reconnectable { get; set; } = true;

    /// <summary>Not yet honoured: edges paint identically whether this is set or not. Reserved
    /// for a future marching-dash animation.</summary>
    public bool Animated { get; set; }

    private Color? _stroke;

    /// <summary>
    /// Overrides the themed stroke colour when set. Notifies like every other visual property:
    /// nothing repaints on its own in a retained tree, so a restyle that stayed silent would only
    /// appear when some unrelated interaction happened to invalidate the canvas.
    /// </summary>
    public Color? Stroke
    {
        get => _stroke;
        set
        {
            if (Nullable.Equals(_stroke, value))
                return;
            _stroke = value;
            Owner?.OnEdgeRestyled();
        }
    }

    private float _strokeWidth = 2f;

    /// <summary>
    /// Stroke thickness in graph units. Must be positive — it also drives the pick tolerance, so a
    /// zero or negative width would paint nothing and leave the edge unselectable.
    /// </summary>
    public float StrokeWidth
    {
        get => _strokeWidth;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            if (_strokeWidth == value)
                return;
            _strokeWidth = value;
            Owner?.OnEdgeStrokeWidthChanged(this);
            Owner?.OnEdgeRestyled();
        }
    }

    private GraphDash _dash;

    /// <summary>Dash pattern for the stroke. Paint-only, like <see cref="Stroke"/>.</summary>
    public GraphDash Dash
    {
        get => _dash;
        set
        {
            if (_dash == value)
                return;
            _dash = value;
            Owner?.OnEdgeRestyled();
        }
    }

    private DashStyle? _customDash;

    /// <summary>Read only when <see cref="Dash"/> is <see cref="GraphDash.Custom"/>.</summary>
    public DashStyle? CustomDash
    {
        get => _customDash;
        set
        {
            if (Nullable.Equals(_customDash, value))
                return;
            _customDash = value;
            Owner?.OnEdgeRestyled();
        }
    }

    [ThemeExempt("xyflow's default smooth-step fillet radius in graph units - routing geometry, not themed chrome")]
    private float _cornerRadius = 5f;

    /// <summary>
    /// Fillet radius for <see cref="GraphEdgeRouting.SmoothStep"/> and its waypoint bends, in graph
    /// units; 0 gives square corners. Moves points of the route, so it reroutes rather than restyles.
    /// </summary>
    public float CornerRadius
    {
        get => _cornerRadius;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (_cornerRadius == value)
                return;
            _cornerRadius = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private GraphPointCollection? _waypoints;

    /// <summary>
    /// Bend points the polyline routers pass through, in graph coordinates. Absolute - they do not
    /// follow either node - which is the choice draw.io makes. Bezier routing ignores them.
    /// </summary>
    public GraphPointCollection Waypoints => _waypoints ??= new GraphPointCollection(this);

    private GraphMarker _markerStart;
    private GraphMarker _markerEnd;

    /// <summary>Arrowhead at the source end. Painting only; routing is unaffected.</summary>
    public GraphMarker MarkerStart
    {
        get => _markerStart;
        set
        {
            if (_markerStart == value)
                return;
            _markerStart = value;
            Owner?.OnEdgeDecorated(this);
        }
    }

    /// <summary>Arrowhead at the target end.</summary>
    public GraphMarker MarkerEnd
    {
        get => _markerEnd;
        set
        {
            if (_markerEnd == value)
                return;
            _markerEnd = value;
            Owner?.OnEdgeDecorated(this);
        }
    }

    private string? _label;

    /// <summary>Text drawn at the router's label anchor. Null paints nothing.</summary>
    public string? Label
    {
        get => _label;
        set
        {
            if (_label == value)
                return;
            _label = value;
            Owner?.OnEdgeDecorated(this);
        }
    }

    /// <summary>Whether a double-click on the edge opens an inline editor for its label. Default false.</summary>
    public bool LabelEditable { get; set; }

    private bool _labelBackground = true;

    /// <summary>Draw a filled chip behind the label so it stays legible over its own edge.</summary>
    public bool LabelBackground
    {
        get => _labelBackground;
        set
        {
            if (_labelBackground == value)
                return;
            _labelBackground = value;
            Owner?.OnEdgeRestyled();
        }
    }

    /// <summary>
    /// Items for the toolbar shown while this edge is selected or hovered. The graph supplies this
    /// edge as each command's parameter, so a single shared array can serve every edge.
    /// </summary>
    public IReadOnlyList<MenuItem>? Toolbar { get; set; }

    /// <summary>
    /// Consumer state hung off this edge, mirroring <see cref="GraphNode.Tag"/>. Deliberately not
    /// serialized: it holds a live object with no textual form, so a consumer re-attaches it after
    /// a load, keyed by id. Assigning it moves no point of the route and repaints nothing, so
    /// unlike every visual property here it does not notify.
    /// </summary>
    public object? Tag { get; set; }

    internal NodeGraph? Owner { get; set; }

    // Organic layout metadata is deliberately internal: it feeds deterministic route ordering
    // without expanding the serialized/public edge model before that metadata has a document form.
    private bool _isResidualRoute;

    internal bool IsResidualRoute
    {
        get => _isResidualRoute;
        set
        {
            if (_isResidualRoute == value)
                return;
            _isResidualRoute = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private bool _isPlanarAcceptedRoute;

    internal bool IsPlanarAcceptedRoute
    {
        get => _isPlanarAcceptedRoute;
        set
        {
            if (_isPlanarAcceptedRoute == value)
                return;
            _isPlanarAcceptedRoute = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private int _sourceRotationIndex = -1;

    internal int SourceRotationIndex
    {
        get => _sourceRotationIndex;
        set
        {
            if (_sourceRotationIndex == value)
                return;
            _sourceRotationIndex = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private int _sourceRotationCount;

    internal int SourceRotationCount
    {
        get => _sourceRotationCount;
        set
        {
            if (_sourceRotationCount == value)
                return;
            _sourceRotationCount = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private int _targetRotationIndex = -1;

    internal int TargetRotationIndex
    {
        get => _targetRotationIndex;
        set
        {
            if (_targetRotationIndex == value)
                return;
            _targetRotationIndex = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private int _targetRotationCount;

    internal int TargetRotationCount
    {
        get => _targetRotationCount;
        set
        {
            if (_targetRotationCount == value)
                return;
            _targetRotationCount = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private int _semanticRoutingPriority;

    internal int SemanticRoutingPriority
    {
        get => _semanticRoutingPriority;
        set
        {
            if (_semanticRoutingPriority == value)
                return;
            _semanticRoutingPriority = value;
            Owner?.OnEdgeChanged(this);
        }
    }

    private IReadOnlyList<GraphBridge> _bridgeMarks = [];

    /// <summary>
    /// Authored or layout-supplied crossing marks. Internal until bridge persistence has a document
    /// shape; changing it is geometric state and therefore drops route, render, and validation caches.
    /// </summary>
    internal IReadOnlyList<GraphBridge> BridgeMarks
    {
        get => _bridgeMarks;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_bridgeMarks.SequenceEqual(value))
                return;
            _bridgeMarks = value.ToArray();
            Owner?.OnEdgeChanged(this);
        }
    }

    private IReadOnlyList<string> _parallelRouteIds = [];

    internal IReadOnlyList<string> ParallelRouteIds
    {
        get => _parallelRouteIds;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            var stable = value.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (_parallelRouteIds.SequenceEqual(stable, StringComparer.Ordinal))
                return;
            _parallelRouteIds = stable;
            Owner?.OnEdgeChanged(this);
        }
    }

    private bool _isSelfLoopRoute;

    internal bool IsSelfLoopRoute
    {
        get => _isSelfLoopRoute;
        set
        {
            if (_isSelfLoopRoute == value)
                return;
            _isSelfLoopRoute = value;
            Owner?.OnEdgeChanged(this);
        }
    }
}
