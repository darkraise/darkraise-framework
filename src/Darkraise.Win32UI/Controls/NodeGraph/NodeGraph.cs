namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// An interactive node-graph canvas. Nodes are hosted as real child controls positioned from
/// float graph coordinates; edges are painted by the canvas itself.
/// </summary>
public partial class NodeGraph : ContainerControl
{
    [ThemeExempt("small screen-space overscan keeps node shadows and connection handles visible at a canvas edge")]
    private const int ViewportCullOverscan = 24;

    // NodeGraph chrome is hosted in GraphOverlayLayer and is not a window-level overlay. Modal
    // UI belongs to the owning Window, so scanning every node-card template for a dialog during
    // every pan frame is pure overhead on large documents.
    protected internal override bool MayContainTopmostOverlays => false;

    public NodeGraph()
    {
        InitialiseOptions();
        UsesBoxModel = true;
        Focusable = true;
        Nodes = new GraphNodeCollection(this);
        Edges = new GraphEdgeCollection(this);
        RegisterBuiltInNodeTypes();
        _ = Overlay;
    }

    public GraphNodeCollection Nodes { get; }

    public GraphEdgeCollection Edges { get; }

    private readonly Dictionary<string, GraphNodeHost> _hosts = [];

    private readonly NodeTypeRegistry _nodeTypes = new();

    internal GraphNodeHost? HostFor(GraphNode node) => _hosts.GetValueOrDefault(node.Id);

    /// <summary>
    /// A node's materialised custom content, or null before the node is hosted. A type with no
    /// registration is NOT null: it falls back to the built-in "default" template, so what comes
    /// back is the label card. Content is built exactly once per node and there is no re-templating path
    /// (see <see cref="MaterialiseContent"/>), so a host whose card reads a paint-time preference
    /// reaches the live instance through this rather than rebuilding the whole projection to get a
    /// card constructed with a different argument.
    /// </summary>
    public Control? ContentFor(GraphNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return HostFor(node) is { Children.Count: > 0 } host ? host.Children[0] : null;
    }

    /// <summary>
    /// Re-derive a node's footprint from its content. Content reached through <see cref="ContentFor"/>
    /// can change what it measures to in place (a badge appears, a title grows), which nothing here
    /// can see; without this an auto-sized node keeps the box it was first measured at and clips it.
    /// </summary>
    public void RemeasureNode(GraphNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (HostFor(node) is not null)
            OnNodeMetricsChanged(node);
    }

    /// <summary>
    /// Register a template that builds the content control for nodes of the given type. Content is
    /// arranged to fill the node's box: a consumer template measures and lays itself out exactly as
    /// it does today, and the graph-wide node padding never reaches it, because an inset it never
    /// asked for would squeeze content written to fill its own box the moment some unrelated option
    /// changed. An explicit per-node <see cref="GraphNode.Padding"/> write does reach it, though:
    /// writing it on one node is that consumer asking for the inset rather than inheriting it by
    /// accident. A template that wants the host to inset its content some other way builds the inset
    /// into the content, the way every other Win32UI control does.
    /// </summary>
    public void RegisterNodeType(
        string type,
        Func<GraphNode, Control> contentFactory,
        IReadOnlyList<GraphHandle>? defaultHandles = null
    ) => _nodeTypes.Register(type, contentFactory, defaultHandles, appliesPadding: false);

    private void RegisterPaddedNodeType(
        string type,
        Func<GraphNode, Control> contentFactory,
        IReadOnlyList<GraphHandle>? defaultHandles
    ) => _nodeTypes.Register(type, contentFactory, defaultHandles, appliesPadding: true);

    private void RegisterBuiltInNodeTypes()
    {
        RegisterPaddedNodeType(
            "default",
            BuildLabelCard,
            [
                new GraphHandle
                {
                    Id = "in",
                    Kind = HandleKind.Target,
                    Side = HandleSide.Left,
                },
                new GraphHandle
                {
                    Id = "out",
                    Kind = HandleKind.Source,
                    Side = HandleSide.Right,
                },
            ]
        );
        RegisterPaddedNodeType(
            "input",
            BuildLabelCard,
            [
                new GraphHandle
                {
                    Id = "out",
                    Kind = HandleKind.Source,
                    Side = HandleSide.Right,
                },
            ]
        );
        RegisterPaddedNodeType(
            "output",
            BuildLabelCard,
            [
                new GraphHandle
                {
                    Id = "in",
                    Kind = HandleKind.Target,
                    Side = HandleSide.Left,
                },
            ]
        );

        // No default handles: a shape node normally attaches edges on its perimeter, and a host
        // that wants fixed ports adds them explicitly.
        RegisterNodeType("shape", ShapeContent.For);
    }

    /// <summary>
    /// Built-in card content must be passive: <see cref="GraphNodeHost"/> arranges it to fill the
    /// whole node body, so without this a click anywhere on a default node hits the label — which
    /// has no click handling of its own — and never reaches the host that selects the node.
    /// </summary>
    private Control BuildLabelCard(GraphNode node)
    {
        // No padding of its own: the host insets this control by the node's resolved padding, and a
        // second inset here would draw the name a container-padding further in than the box the
        // measurement reserved for it.
        var label = View.Label(node.Label ?? node.Id).Build();
        label.IsHitTestVisible = false;

        // Remembered so a later rename can reach it. Only labels THIS template made are tracked: a
        // custom template's content may well be a Label too, showing something that is not the
        // node's name, and rewriting that would be worse than not updating it at all.
        _builtInLabels[node.Id] = label;
        return label;
    }

    private readonly Dictionary<string, Label> _builtInLabels = [];

    /// <summary>
    /// What a node's content measures to. A built-in card whose caption has moved outside the box has
    /// nothing left in it — the label IS the content — so leaving it measured would reserve room for
    /// a name drawn somewhere else, and leaving it visible would draw that name twice. Only labels
    /// this graph's own template made are touched: a custom template's Label may well be showing
    /// something that is not the node's name.
    /// </summary>
    private Size MeasureNodeContent(GraphNode node, Control content)
    {
        if (!_builtInLabels.TryGetValue(node.Id, out var label) || !ReferenceEquals(label, content))
            return content.Measure(new Size(int.MaxValue, int.MaxValue));

        bool outside = HasOutsideLabel(node);
        label.Visible = !outside;
        return outside ? new Size(0, 0) : content.Measure(new Size(int.MaxValue, int.MaxValue));
    }

    /// <summary>
    /// Re-measure a node's content and re-derive the host's bounds from it. Only auto-sized nodes
    /// need this: an explicit size is the author's answer and content must not overrule it.
    /// </summary>
    private void RemeasureContent(GraphNode node)
    {
        if (HostFor(node) is not { } host || host.Children.Count == 0)
            return;

        var measured = MeasureNodeContent(node, host.Children[0]);
        ApplyMeasuredSize(node, measured);
        host.SyncBounds(this);
        InvalidateEdgeGeometryAround(node);
    }

    /// <summary>
    /// Raised after <see cref="GraphNode.Label"/> changes. The built-in template is updated by the
    /// graph itself; a custom template renders the name however it likes, so it gets told instead —
    /// content is built once per node and never re-templated.
    /// </summary>
    public event EventHandler<GraphNodeEventArgs>? NodeLabelChanged;

    internal void OnNodeLabelChanged(GraphNode node)
    {
        InvalidateMinimapGeometry();
        if (_builtInLabels.TryGetValue(node.Id, out var label))
        {
            label.Text = node.Label ?? node.Id;
            label.Invalidate();

            // An auto-sized node takes its size from its content, so a longer name has to be able to
            // make the node bigger. Left alone, the new name would be clipped by a box measured for
            // the old one.
            if (node.Width is null || node.Height is null)
                RemeasureContent(node);
        }

        NodeLabelChanged?.Invoke(this, new GraphNodeEventArgs(node));
        Invalidate();
    }

    /// <summary>
    /// Builds and hosts a node's content on first materialisation. <see cref="GraphNode.Type"/> is
    /// init-only, so this runs exactly once per node — there is no re-templating path.
    /// </summary>
    private void MaterialiseContent(GraphNode node, GraphNodeHost host)
    {
        if (!_nodeTypes.TryGet(node.Type, out var registration) && !_nodeTypes.TryGet("default", out registration))
            return;

        // Clone rather than share: GraphHandle.Connectable is mutable, and sharing the
        // registration's instances would alias that state across every node of the type.
        if (node.Handles.Count == 0 && registration.DefaultHandles is { } defaults)
            foreach (var handle in defaults)
                node.Handles.Add(
                    new GraphHandle
                    {
                        Id = handle.Id,
                        Kind = handle.Kind,
                        Side = handle.Side,
                        Alignment = handle.Alignment,
                        Offset = handle.Offset,
                        Connectable = handle.Connectable,
                    }
                );

        var content = registration.Factory(node);
        content.IsVisualNode = true;

        // Measure before adding: Add() triggers the host's PerformLayout while its
        // logical size is still 0, which arranges content at 0 x 0 and, for a control
        // whose MeasureOverride reads its own current Width/Height (e.g. Panel's
        // explicit-size fast path), would stomp the size we're about to measure.
        var measured = MeasureNodeContent(node, content);
        ApplyMeasuredSize(node, measured);

        host.Add(content);

        // A host that is already below the detail floor will not announce a change, so content
        // arriving into one — a replacement, or a node added while zoomed out — has to be told
        // where it stands or it draws its detail at a zoom nothing can read.
        if (content is IGraphNodeDetail detailed)
            detailed.SetDetailVisible(host.IsDetailVisible);
    }

    /// <summary>
    /// Raised after a node joins the graph, however it got there. The gesture events
    /// (<see cref="NodeDragCompleted"/> and its siblings) report only what the user did with the
    /// pointer; these report the model itself changing, which is what a command stack has to
    /// observe to undo a programmatic edit.
    /// </summary>
    public event EventHandler<GraphNodeEventArgs>? NodeAdded;

    /// <summary>
    /// Raised after a node leaves the graph. Its incident edges are already gone and have already
    /// been announced by the time this fires, so a consumer replaying these events in reverse
    /// re-adds the node before the edges that need it to resolve.
    /// </summary>
    public event EventHandler<GraphNodeEventArgs>? NodeRemoved;

    /// <summary>Raised after a same-id replacement. See <see cref="GraphNodeReplacedEventArgs"/>.</summary>
    public event EventHandler<GraphNodeReplacedEventArgs>? NodeReplaced;

    internal void OnNodeAdded(GraphNode node)
    {
        InvalidateMinimapGeometry();
        InvalidateLastGeometryMetrics();
        var host = new GraphNodeHost(node);
        _hosts[node.Id] = host;

        // A node can arrive already attached — a document load sets ParentId before the node joins
        // the graph, so the property setter's own notification never ran for it.
        NoteAttachment(node);
        IndexAttachment(node, null);
        Add(host);
        MaterialiseContent(node, host);
        host.SyncBounds(this);
        if (node.ZIndex != 0)
            _hasZOrder = true;
        if (NeedsSortOnAdd)
            ResortHosts();

        // A new card is a new obstacle for every routed edge.
        if (Options.Edges.RouteAroundObstacles)
            InvalidateEdgeGeometry();
        TryFitViewOnLoad();
        Invalidate();
        NodeAdded?.Invoke(this, new GraphNodeEventArgs(node));
    }

    internal void OnNodeRemoved(GraphNode node)
    {
        InvalidateMinimapGeometry();
        InvalidateLastGeometryMetrics();
        UnindexAttachment(node);

        BeginSelectionBatch();
        try
        {
            for (int i = Edges.Count - 1; i >= 0; i--)
            {
                var edge = Edges[i];
                if (edge.SourceId == node.Id || edge.TargetId == node.Id)
                    Edges.RemoveAt(i);
            }

            if (Options.Edges.RouteAroundObstacles)
                InvalidateEdgeGeometry();

            // Remove already disposes the whole subtree; disposing again here only implied it did not.
            _builtInLabels.Remove(node.Id);
            _perimeterGrips.Remove(node.Id);
            if (_hosts.Remove(node.Id, out var host))
                Remove(host);

            Invalidate();
            PruneGesture();
            PruneSelection();
            PruneHover();

            // After the edge cascade, never before: the edges are announced as they go, and this
            // event closes the group. See the NodeRemoved doc comment for why that order is part
            // of the contract.
            NodeRemoved?.Invoke(this, new GraphNodeEventArgs(node));
        }
        finally
        {
            EndSelectionBatch();
        }
    }

    /// <summary>Raised after an edge joins the graph. See <see cref="NodeAdded"/> for why the
    /// model events exist beside the gesture events.</summary>
    public event EventHandler<GraphEdgeEventArgs>? EdgeAdded;

    /// <summary>
    /// Raised after an edge leaves the graph, including the cascade a node removal performs. Those
    /// cascaded removals are announced BEFORE the <see cref="NodeRemoved"/> that caused them.
    /// </summary>
    public event EventHandler<GraphEdgeEventArgs>? EdgeRemoved;

    /// <summary>Raised after a same-id edge replacement. Named to stay distinct from the internal
    /// <c>OnEdgeReplaced</c> cache bookkeeping, which it does not pair with.</summary>
    public event EventHandler<GraphEdgeReplacedEventArgs>? EdgeReplacedWith;

    // Separate from OnEdgeChanged on purpose: that hook is geometry invalidation and runs for
    // property writes too, so a consumer listening to it could not tell a reroute from a delete.
    internal void RaiseEdgeAdded(GraphEdge edge)
    {
        InvalidateLastGeometryMetrics();
        IndexEdgeEndpoints(edge);
        if (Options.Edges.SpreadStepEdges || Options.Edges.RouteAroundObstacles)
            InvalidateEdgeGeometry();
        EdgeAdded?.Invoke(this, new GraphEdgeEventArgs(edge));
    }

    internal void RaiseEdgeRemoved(GraphEdge edge)
    {
        InvalidateLastGeometryMetrics();
        UnindexEdgeEndpoints(edge);
        if (Options.Edges.SpreadStepEdges || Options.Edges.RouteAroundObstacles)
            InvalidateEdgeGeometry();
        EdgeRemoved?.Invoke(this, new GraphEdgeEventArgs(edge));
    }

    internal void RaiseEdgeReplaced(GraphEdge previous, GraphEdge current) =>
        EdgeReplacedWith?.Invoke(this, new GraphEdgeReplacedEventArgs(previous, current));

    internal void ReindexReplacedEdge(GraphEdge previous, GraphEdge current)
    {
        UnindexEdgeEndpoints(previous);
        IndexEdgeEndpoints(current);
    }

    internal void OnEdgeChanged(GraphEdge edge)
    {
        InvalidateLastGeometryMetrics();
        if (DeferGeometryChange())
            return;
        _edgePaths.Remove(edge.Id);
        _renderedPaths.Remove(edge.Id);
        RemoveStrokeGeometry(edge.Id);
        InvalidateStepChannelGroupOf(edge.Id);
        if (Options.Edges.RouteAroundObstacles)
            InvalidateEdgeGeometry();
        Invalidate();
        PruneGesture();
        PruneSelection();
        PruneHover();
    }

    /// <summary>
    /// A marker or label change: the route stays where it is, so only this edge's painted
    /// geometry goes — never the router's whole cache, which a label edit must not rebuild.
    /// </summary>
    internal void OnEdgeDecorated(GraphEdge edge)
    {
        _edgePaths.Remove(edge.Id);
        _renderedPaths.Remove(edge.Id);
        RemoveStrokeGeometry(edge.Id);
        Invalidate();
    }

    /// <summary>
    /// The retained stroke geometry is cut back under the marker heads by the edge's graph-unit
    /// stroke width, so a change to that width — the authored one, or the selection multiplier —
    /// has to rebuild it. The route itself stands; this is narrower than <see cref="OnEdgeDecorated"/>.
    /// </summary>
    internal void OnEdgeStrokeWidthChanged(GraphEdge edge) => RemoveStrokeGeometry(edge.Id);

    /// <summary>
    /// A paint-only change on an edge. Colour, the dash pattern and the label chip move no point of
    /// the route, so it stands — evicting it would make restyling an edge cost as much as rerouting
    /// it, on a path consumers drive from validation passes and hover effects. A width change also
    /// touches the retained stroke geometry, trimmed for the graph-unit stroke width; see
    /// <see cref="OnEdgeStrokeWidthChanged"/> for that half.
    /// </summary>
    internal void OnEdgeRestyled()
    {
        RestyleCountForTests++;
        Invalidate();
    }

    internal int RestyleCountForTests { get; private set; }

    /// <summary>
    /// A paint-only change on a node: the flags deciding whether the host paints connection handles
    /// or resize grips. The host owns that chrome, so its box style has to be recomputed rather than
    /// merely repainted.
    /// </summary>
    internal void OnNodeRestyled(GraphNode node)
    {
        RestyleCountForTests++;
        HostFor(node)?.InvalidateBoxStyleForSelection();
        Invalidate();
    }

    /// <summary>
    /// A change that moves the node's perimeter or how edges meet it. Both the host's chrome and
    /// every incident edge's cached route depend on it.
    /// </summary>
    internal void OnNodeShapeChanged(GraphNode node)
    {
        InvalidateMinimapGeometry();
        InvalidateEdgeGeometryAround(node);
        OnNodeRestyled(node);
    }

    /// <summary>
    /// A node object was swapped for another carrying the same id. Its edges survive, and so does
    /// its selection — selection follows the id, exactly as edges resolve their endpoints by id.
    /// Unless the replacement opted out of selection entirely, in which case carrying the flag
    /// over would put an unselectable node in <see cref="SelectedNodes"/>.
    /// </summary>
    internal void OnNodeReplaced(GraphNode oldNode, GraphNode newNode)
    {
        InvalidateMinimapGeometry();
        InvalidateLastGeometryMetrics();
        BeginSelectionBatch();
        try
        {
            int index = _selectedNodes.IndexOf(oldNode);
            if (index >= 0)
            {
                oldNode.Selected = false;
                if (newNode.Selectable)
                {
                    newNode.Selected = true;
                    _selectedNodes[index] = newNode;
                }
                else
                {
                    _selectedNodes.RemoveAt(index);
                }

                // Announce it either way. The membership either shrank outright or swapped one
                // object for another, and a consumer tracking SelectedNodes — a properties panel,
                // say — otherwise keeps showing the detached instance with nothing to tell it
                // otherwise: PruneSelection finds nothing stale to re-raise for, because the entry
                // was already dealt with here.
                RaiseSelectionChanged();
            }

            UnindexAttachment(oldNode);
            NoteAttachment(newNode);
            IndexAttachment(newNode, null);

            DiscardNodeToolbar(oldNode.Id);

            _builtInLabels.Remove(oldNode.Id);
            _perimeterGrips.Remove(oldNode.Id);
            if (_hosts.Remove(oldNode.Id, out var oldHost))
                Remove(oldHost);

            var host = new GraphNodeHost(newNode);
            _hosts[newNode.Id] = host;
            Add(host);
            MaterialiseContent(newNode, host);
            host.SyncBounds(this);
            if (newNode.ZIndex != 0)
                _hasZOrder = true;
            if (NeedsSortOnAdd)
                ResortHosts();
            InvalidateEdgeGeometryAround(newNode);
            Invalidate();
            PruneGesture();
            PruneSelection();
            PruneHover();
            SyncNodeToolbars();
            NodeReplaced?.Invoke(this, new GraphNodeReplacedEventArgs(oldNode, newNode));
        }
        finally
        {
            EndSelectionBatch();
        }
    }

    /// <summary>
    /// Node hosts are positioned from the model, not by a layout manager. The inherited
    /// container layout fills every child to the slot origin, which would pin every host to
    /// (0, 0) on each Add or Remove.
    /// </summary>
    public override void PerformLayout()
    {
        if (_syncingHostBounds)
        {
            _hostBoundsResyncPending = true;
            return;
        }

        SyncNodeHostBounds();
        SyncOverlayBounds();
    }

    private bool _syncingHostBounds;

    private bool _hostBoundsResyncPending;

    /// <summary>How many times one sync will re-run when the pass itself asked for another. Detail
    /// visibility is a pure function of zoom, card height and the floor, none of which a pass can
    /// change, so the second pass settles it; the third exists only so a consumer that does move
    /// something cannot spin here forever.</summary>
    private const int MaxHostBoundsSyncPasses = 3;

    internal int HostBoundsSyncPassCountForTests { get; private set; }

    /// <summary>
    /// Position every host from the model, at most once at a time.
    /// <para/>
    /// The re-entrancy guard is load-bearing, not defensive. A host's <see cref="GraphNodeHost.SyncBounds"/>
    /// writes <c>Visible</c> and tells its content whether the card still clears the detail floor;
    /// both reach <see cref="Control.Visible"/>, whose setter calls <c>RequestHostLayout</c>, which
    /// walks to the nearest non-visual ancestor — this graph — and calls <see cref="PerformLayout"/>
    /// on it synchronously. Without the guard that restarts the loop from the top, the next host to
    /// flip restarts it again, and the nesting is one level per flipping node: a 241-node script
    /// crossing the floor on one zoom step recursed 241 deep and overflowed the stack. Coalescing
    /// into one more pass is what makes a flip storm cost two passes instead of N frames.
    /// </summary>
    private void SyncNodeHostBounds()
    {
        if (_syncingHostBounds)
        {
            _hostBoundsResyncPending = true;
            return;
        }

        _syncingHostBounds = true;
        try
        {
            for (int pass = 0; pass < MaxHostBoundsSyncPasses; pass++)
            {
                _hostBoundsResyncPending = false;
                HostBoundsSyncPassCountForTests++;
                foreach (var host in _hosts.Values)
                    host.SyncBounds(this);
                if (!_hostBoundsResyncPending)
                    break;
            }
        }
        finally
        {
            _syncingHostBounds = false;
            _hostBoundsResyncPending = false;
        }
    }

    internal void ResetHostBoundsSyncPassCountForTests() => HostBoundsSyncPassCountForTests = 0;

    private void SyncNodeHostBounds(GraphNode node)
    {
        if (_syncingHostBounds)
        {
            _hostBoundsResyncPending = true;
            return;
        }

        if (!_hosts.TryGetValue(node.Id, out var host))
            return;

        _syncingHostBounds = true;
        try
        {
            host.SyncBounds(this);
        }
        finally
        {
            _syncingHostBounds = false;
        }

        // One host's sync can still ask the graph to lay out again — its content flipped something
        // whose setter reports upward. Answer that once, over the whole graph, rather than leaving
        // the request dropped.
        if (_hostBoundsResyncPending)
        {
            _hostBoundsResyncPending = false;
            SyncNodeHostBounds();
        }
    }

    /// <summary>
    /// Tests a node host's already-rounded canvas-space rectangle against the visible canvas. The
    /// overscan prevents a one-frame pop at the edge and leaves enough room for node chrome that
    /// deliberately overhangs its card.
    /// </summary>
    internal bool IntersectsViewport(int x, int y, int width, int height) =>
        x + width >= -ViewportCullOverscan
        && x <= Width + ViewportCullOverscan
        && y + height >= -ViewportCullOverscan
        && y <= Height + ViewportCullOverscan;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceSunken,
            ClipChildren = true,
            FocusRing = IsFocusVisible ? InsetFocusRing(Tokens) : null,
        };

    /// <summary>
    /// The §6 ring drawn inside the canvas's edge: a canvas fills its pane, which clips anything outside it. The halo
    /// abuts the 1px ring from within, offset by -InnerWidth as the outward recipe's offset abuts it from without.
    /// </summary>
    private static FocusRing InsetFocusRing(ThemeTokens tokens)
    {
        var ring = FocusRing.Default(tokens);
        return new FocusRing(ring.Color, ring.Width, -ring.InnerWidth, ring.InnerColor, ring.InnerWidth);
    }

    private bool _fitViewApplied;

    public override void ArrangeOverride(Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        TryFitViewOnLoad();
    }

    /// <summary>
    /// Both the initial arrange and every subsequent <see cref="OnNodeAdded"/> reach this — nodes
    /// populated asynchronously, after the canvas already has a size, must still get their fit.
    /// The latch is only consumed when <see cref="FitView"/> actually adjusted the viewport, so a
    /// canvas whose only nodes are hidden keeps waiting for one that is visible.
    /// </summary>
    private void TryFitViewOnLoad()
    {
        if (!Options.Viewport.FitViewOnLoad || _fitViewApplied || Nodes.Count == 0 || Width <= 0 || Height <= 0)
            return;

        if (FitView())
            _fitViewApplied = true;
    }
}
