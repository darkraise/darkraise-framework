namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// A node in a <see cref="NodeGraph"/>. Positions are floats in graph space and are the single
/// source of truth — the hosted control's integer bounds are derived from them, never the
/// other way round.
/// </summary>
public sealed class GraphNode
{
    public GraphNode()
    {
        Handles = new GraphHandleCollection(this);
        Style = new GraphNodeStyle
        {
            Changed = () => Owner?.OnNodeRestyled(this),
            MetricsChanged = () => Owner?.OnNodeMetricsChanged(this),
        };
    }

    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>Selects the registered template that builds this node's content.</summary>
    public string Type { get; init; } = "default";

    private float _x;
    private float _y;

    public float X
    {
        get => _x;
        set => SetPosition(value, _y);
    }

    public float Y
    {
        get => _y;
        set => SetPosition(_x, value);
    }

    /// <summary>Move both axes at once, so a diagonal move produces a single notification.</summary>
    public void SetPosition(float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y))
            throw new ArgumentOutOfRangeException(nameof(x), $"A node position must be finite, not ({x}, {y}).");
        if (_x == x && _y == y)
            return;

        float dx = x - _x;
        float dy = y - _y;
        _x = x;
        _y = y;

        // Before OnNodeMoved: a consumer reacting to this node's move then already sees the
        // descendants at their new positions rather than a frame behind.
        Owner?.ShiftDescendants(this, dx, dy);
        Owner?.OnNodeMoved(this);
    }

    /// <summary>
    /// Move by a delta WITHOUT cascading to descendants. Only <see cref="NodeGraph.ShiftDescendants"/>
    /// may call this: it already walks the whole subtree, so a nested cascade would move a
    /// grandchild once per level of depth between it and the node that actually moved.
    /// </summary>
    internal void OffsetWithoutCascade(float dx, float dy)
    {
        if (dx == 0f && dy == 0f)
            return;

        _x += dx;
        _y += dy;
        Owner?.OnNodeMoved(this);
    }

    /// <summary>
    /// Position relative to the attached parent. Reading with no resolvable parent returns the world
    /// position and writing sets it, so a caller that stores relative offsets can use these
    /// unconditionally instead of branching on whether the node happens to be attached.
    /// </summary>
    public float LocalX
    {
        get => Owner?.ParentOf(this) is { } parent ? _x - parent.X : _x;
        set => SetPosition((Owner?.ParentOf(this) is { } parent ? parent.X : 0f) + value, _y);
    }

    /// <summary>Position relative to the attached parent. See <see cref="LocalX"/>.</summary>
    public float LocalY
    {
        get => Owner?.ParentOf(this) is { } parent ? _y - parent.Y : _y;
        set => SetPosition(_x, (Owner?.ParentOf(this) is { } parent ? parent.Y : 0f) + value);
    }

    private string? _parentId;

    /// <summary>
    /// The node this one is visually attached to, or null. Attachment is NOT containment: an
    /// attached node keeps its own world position, is not clipped by its parent, is not deleted
    /// with it, and does not resize with it. Moving the parent moves it — that is the whole of the
    /// relationship.
    /// <para/>
    /// An id naming a node that is not in the graph resolves to no parent rather than throwing, and
    /// is deliberately left in place: re-adding that node restores the attachment, which is what
    /// undoing its removal needs. Validation only runs while this node is in a graph, because a
    /// detached node has nothing to validate against — the path a document load takes, where a
    /// parent legitimately arrives after its child.
    /// </summary>
    public string? ParentId
    {
        get => _parentId;
        set
        {
            if (_parentId == value)
                return;

            if (value is { Length: 0 })
                throw new ArgumentException("A parent id must be null or non-empty.", nameof(value));

            if (value is not null && Owner is { } owner && owner.WouldCycle(this, value))
                throw new InvalidOperationException(
                    $"Attaching node '{Id}' to '{value}' would form a cycle in the attachment chain."
                );

            string? previous = _parentId;
            _parentId = value;
            Owner?.OnNodeAttachmentChanged(this, previous);
        }
    }

    private float? _width;
    private float? _height;

    private static void RequireSize(float? value, string name)
    {
        if (value is { } size && (!float.IsFinite(size) || size < 0f))
            throw new ArgumentOutOfRangeException(name, $"{name} must be null or a non-negative finite number, not {size}.");
    }

    /// <summary>Explicit width in graph units; null measures the content instead.</summary>
    public float? Width
    {
        get => _width;
        set
        {
            RequireSize(value, nameof(Width));
            if (_width == value)
                return;
            _width = value;
            Owner?.OnNodeMoved(this);
        }
    }

    /// <summary>Explicit height in graph units; null measures the content instead.</summary>
    public float? Height
    {
        get => _height;
        set
        {
            RequireSize(value, nameof(Height));
            if (_height == value)
                return;
            _height = value;
            Owner?.OnNodeMoved(this);
        }
    }

    private string? _label;

    /// <summary>
    /// The node's display name. Notifies because the built-in node template renders it: content is
    /// built once per node and there is no re-templating path, so without this a rename would change
    /// the model while the node on screen kept its old name forever.
    /// </summary>
    public string? Label
    {
        get => _label;
        set
        {
            if (_label == value)
                return;
            _label = value;
            Owner?.OnNodeLabelChanged(this);
        }
    }

    private int _zIndex;

    /// <summary>
    /// Stacking order among nodes: higher paints later and hits first. Ties resolve parent before
    /// child, then list order. The graph re-sorts its hosts on every change, so paint order and hit
    /// order agree by construction — a sort key alone would change neither.
    /// </summary>
    public int ZIndex
    {
        get => _zIndex;
        set
        {
            if (_zIndex == value)
                return;
            _zIndex = value;
            Owner?.OnNodeZIndexChanged(this);
        }
    }

    /// <summary>Whether a double-click opens an inline editor over the label. Default false: a host that renders its own name decides.</summary>
    public bool LabelEditable { get; set; }

    private GraphShape? _shape;

    /// <summary>
    /// The outline a built-in <c>"shape"</c> node paints. Null on every other node type, which
    /// ignore it. A change moves the perimeter, so incident edge geometry is evicted as well as
    /// the host restyled.
    /// </summary>
    public GraphShape? Shape
    {
        get => _shape;
        set
        {
            if (_shape == value)
                return;
            _shape = value;
            Owner?.OnNodeShapeChanged(this);
        }
    }

    private IShapeGeometry? _geometry;

    /// <summary>
    /// Geometry the shape registry did not author. When set it wins over <see cref="Shape"/> for
    /// the outline, edge attachment, hover and routing, so a consumer can bring a shape vocabulary
    /// of its own without adding members to <see cref="GraphShape"/>. A change moves the perimeter,
    /// so incident edge geometry is evicted the same way a <see cref="Shape"/> change evicts it.
    /// </summary>
    public IShapeGeometry? Geometry
    {
        get => _geometry;
        set
        {
            if (ReferenceEquals(_geometry, value))
                return;
            _geometry = value;
            Owner?.OnNodeShapeChanged(this);
        }
    }

    /// <summary>
    /// The geometry every part of the graph must ask for: the custom one, else the shape's, else
    /// the rectangle. Resolving an outline any other way silently ignores <see cref="Geometry"/>,
    /// which shows up as edges attaching to a bounding box while the host paints something else.
    /// </summary>
    internal IShapeGeometry ResolvedGeometry => _geometry ?? ShapeGeometryRegistry.For(Shape ?? GraphShape.Rectangle);

    /// <summary>
    /// Whether this node carries an outline of its own — a registry shape or geometry the consumer
    /// brought. Everything that asks "does this node paint its own border" must ask it this way:
    /// <see cref="ResolvedGeometry"/> is never null, so testing that instead answers yes for every
    /// node, and testing <see cref="Shape"/> alone answers no for a custom-geometry node and hands
    /// it card chrome its own outline is already drawing.
    /// </summary>
    internal bool IsShaped => _geometry is not null || _shape is not null;

    /// <summary>Paint style for a <c>"shape"</c> node. Always present; every field nullable.</summary>
    public GraphNodeStyle Style { get; }

    private GraphShapeData? _shapeData;

    /// <summary>Compartments, stereotype and BPMN glyph data. Null means none.</summary>
    public GraphShapeData? ShapeData
    {
        get => _shapeData;
        set
        {
            if (ReferenceEquals(_shapeData, value))
                return;
            if (_shapeData is not null)
                _shapeData.Changed = null;
            _shapeData = value;
            if (_shapeData is not null)
                _shapeData.Changed = () => Owner?.OnNodeRestyled(this);
            Owner?.OnNodeRestyled(this);
        }
    }

    private EdgeAttachment _edgeAttachment;

    /// <summary>
    /// Whether edges meet this node at its handles or on its outline. A change moves every incident
    /// edge's endpoint, so it evicts their geometry the way a handle change does.
    /// </summary>
    public EdgeAttachment EdgeAttachment
    {
        get => _edgeAttachment;
        set
        {
            if (_edgeAttachment == value)
                return;
            _edgeAttachment = value;
            Owner?.OnNodeShapeChanged(this);
        }
    }

    private NodeChrome? _chrome;

    /// <summary>
    /// This node's box, or null to inherit <see cref="GraphNodeOptions.Chrome"/>. Chrome decides
    /// padding and the measurement floor as well as what is painted, so a change re-derives the
    /// footprint rather than merely repainting.
    /// </summary>
    public NodeChrome? Chrome
    {
        get => _chrome;
        set
        {
            if (_chrome == value)
                return;
            _chrome = value;
            Owner?.OnNodeMetricsChanged(this);
        }
    }

    private float? _padding;

    /// <summary>
    /// Space between this node's box and its content, in graph units. Null does not mean zero: it
    /// means "whatever the chrome implies" — the theme's container padding for a built-in box, and
    /// nothing for a node without one or for a consumer-registered template
    /// (<see cref="NodeGraph.RegisterNodeType"/>), whose content is laid out to fill the box it is
    /// given. A value written here reaches such a template all the same: it is that consumer asking
    /// for the inset rather than inheriting it by accident. A negative padding is not a smaller
    /// inset, it is content pushed outside its own box, so it is rejected.
    /// </summary>
    public float? Padding
    {
        get => _padding;
        set
        {
            if (value is { } padding && (!float.IsFinite(padding) || padding < 0f))
                throw new ArgumentOutOfRangeException(nameof(value), padding, "Node padding must be finite and non-negative.");
            if (_padding == value)
                return;
            _padding = value;
            Owner?.OnNodeMetricsChanged(this);
        }
    }

    private GraphSize? _minSize;

    /// <summary>
    /// A floor on this node's MEASURED footprint, or null for none, so a node that sets nothing gets
    /// exactly what its content measures. Unrelated to <see cref="MinWidth"/>/<see cref="MinHeight"/>,
    /// which bound the resize gesture and are deliberately left alone.
    /// </summary>
    public GraphSize? MinSize
    {
        get => _minSize;
        set
        {
            if (
                value is { } size
                && (!float.IsFinite(size.Width) || !float.IsFinite(size.Height) || size.Width < 0f || size.Height < 0f)
            )
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    size,
                    "A node minimum size must be finite and non-negative."
                );
            if (_minSize == value)
                return;
            _minSize = value;
            Owner?.OnNodeMetricsChanged(this);
        }
    }

    private bool? _labelInFootprint;

    /// <summary>Whether an outside caption is part of this node's footprint, or null to inherit.</summary>
    public bool? LabelInFootprint
    {
        get => _labelInFootprint;
        set
        {
            if (_labelInFootprint == value)
                return;
            _labelInFootprint = value;
            Owner?.OnNodeMetricsChanged(this);
        }
    }

    public object? Tag { get; set; }

    /// <summary>
    /// Items for the toolbar shown while this node is selected or hovered. The graph supplies this
    /// node as each command's parameter, so a single shared array can serve every node.
    /// </summary>
    public IReadOnlyList<MenuItem>? Toolbar { get; set; }

    /// <summary>
    /// Whether this node is in <see cref="NodeGraph.SelectedNodes"/>. Set only through
    /// <see cref="NodeGraph.SelectNode"/> and its siblings: a flag set from outside would paint a
    /// node the graph does not consider selected, and no <see cref="NodeGraph.ClearSelection"/> or
    /// <see cref="NodeGraph.DeleteSelection"/> could ever reach it.
    /// </summary>
    public bool Selected { get; internal set; }

    /// <summary>
    /// Whether the pointer is over this node (or one of its handles). Maintained by the graph's hover
    /// tracking, so custom node content can follow the same hover rules the host uses for its chrome.
    /// </summary>
    public bool Hovered { get; internal set; }

    private bool _showBackground = true;

    /// <summary>
    /// Whether the node paints its own surface. Off, a card template paints no fill and no border
    /// and a shape paints neither fill nor outline — only its content, decorations and label —
    /// until it is hovered or selected, when the border or ring returns so it stays discoverable.
    /// </summary>
    public bool ShowBackground
    {
        get => _showBackground;
        set
        {
            if (_showBackground == value)
                return;
            _showBackground = value;
            Owner?.OnNodeRestyled(this);
        }
    }

    public bool Draggable { get; set; } = true;

    public bool Selectable { get; set; } = true;

    private bool _connectable = true;

    /// <summary>
    /// Whether this node's handles may be connected from or to. The host paints handles only when
    /// it is set, so it notifies: leaving a handle painted after it stopped being connectable is
    /// exactly the "target the user can see and cannot grab" state handles are painted to avoid.
    /// </summary>
    public bool Connectable
    {
        get => _connectable;
        set
        {
            if (_connectable == value)
                return;
            _connectable = value;
            Owner?.OnNodeRestyled(this);
        }
    }

    /// <summary>
    /// Takes the dragged end of a reconnect even when not <see cref="Connectable"/>, so a consumer can let edges be
    /// re-pointed onto a node that must never start a connection of its own. Only a reconnect drop reads it; the
    /// <see cref="GraphInteractionOptions.AllowSelfReconnect"/> and
    /// <see cref="GraphInteractionOptions.ReconnectDropRadius"/> switches apply to such nodes only.
    /// </summary>
    public bool AcceptsReconnect { get; set; }

    public bool Deletable { get; set; } = true;

    private bool _resizable;

    /// <summary>Allow interactive resizing while this node is selected. Notifies for the same
    /// reason <see cref="Connectable"/> does — it decides whether the host paints resize grips.</summary>
    public bool Resizable
    {
        get => _resizable;
        set
        {
            if (_resizable == value)
                return;
            _resizable = value;
            Owner?.OnNodeRestyled(this);
        }
    }

    /// <summary>Lower bound for interactive resizing, in graph units.</summary>
    public float MinWidth { get; set; } = 20f;

    /// <summary>Lower bound for interactive resizing, in graph units.</summary>
    public float MinHeight { get; set; } = 20f;

    private bool _visible = true;

    public bool Visible
    {
        get => _visible;
        set
        {
            if (_visible == value)
                return;
            _visible = value;
            Owner?.OnNodeVisibilityChanged(this);
        }
    }

    private GraphRect? _relativeObstacle;

    /// <summary>
    /// Presentation clearance relative to the card's top-left. When set, routed edges avoid this
    /// rectangle instead of the card box; changing it drops cached routes because every corridor
    /// may change.
    /// </summary>
    public GraphRect? RelativeObstacle
    {
        get => _relativeObstacle;
        set
        {
            if (_relativeObstacle == value)
                return;
            _relativeObstacle = value;
            Owner?.OnNodeMoved(this);
        }
    }

    public GraphHandleCollection Handles { get; }

    /// <summary>
    /// Adding, removing or reordering a handle changes where the incident edges start and end —
    /// and which handle a null <see cref="GraphEdge.SourceHandleId"/> resolves to — so the cached
    /// edge geometry has to go.
    /// </summary>
    internal void OnHandlesChanged() => Owner?.OnNodeHandlesChanged(this);

    /// <summary>
    /// A handle changed something the host paints but nothing the route depends on, so unlike
    /// <see cref="OnHandlesChanged"/> this keeps the cached edge geometry.
    /// </summary>
    internal void OnHandleRestyled() => Owner?.OnNodeRestyled(this);

    /// <summary>Content-measured width in graph units, populated by the host once materialised.</summary>
    public float MeasuredWidth { get; internal set; }

    /// <summary>Content-measured height in graph units, populated by the host once materialised.</summary>
    public float MeasuredHeight { get; internal set; }

    internal NodeGraph? Owner { get; set; }

    /// <summary>Effective size in graph units: the explicit size when set, otherwise the measured size.</summary>
    internal float EffectiveWidth => Width ?? MeasuredWidth;

    internal float EffectiveHeight => Height ?? MeasuredHeight;

    /// <summary>The obstacle rectangle in graph coordinates used by corridor routing.</summary>
    internal GraphRect ObstacleBounds =>
        RelativeObstacle is { } relative
            ? new GraphRect(X + relative.X, Y + relative.Y, relative.Width, relative.Height)
            : new GraphRect(X, Y, EffectiveWidth, EffectiveHeight);
}
