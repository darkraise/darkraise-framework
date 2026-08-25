namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class NodeGraph
{
    private GraphOverlayLayer? _overlay;
    private readonly List<GraphPanel> _panels = [];

    internal GraphOverlayLayer Overlay => _overlay ??= CreateOverlay();

    internal GraphOverlayLayer OverlayForTests => Overlay;

    public IReadOnlyList<GraphPanel> Panels => _panels;

    private GraphOverlayLayer CreateOverlay()
    {
        var layer = new GraphOverlayLayer();
        _overlay = layer;
        Add(layer);
        return layer;
    }

    /// <summary>Pin a control to a canvas corner. Returns the panel so callers can set its inset.</summary>
    public GraphPanel AddPanel(GraphPanelPosition position, Control content)
    {
        var panel = new GraphPanel(position, content);
        _panels.Add(panel);
        Overlay.Add(panel);
        panel.PerformLayout();
        SyncPanelBounds(panel);
        Invalidate();
        return panel;
    }

    private GraphZoomControls? _zoomControls;
    private bool _showZoomControls;

    internal GraphZoomControls? ZoomControlsForTests => _zoomControls;

    /// <summary>Show the zoom in/out, fit-view and lock cluster. Default false.</summary>
    public bool ShowZoomControls
    {
        get => _showZoomControls;
        set
        {
            if (_showZoomControls == value)
                return;
            _showZoomControls = value;
            if (value)
            {
                _zoomControls = new GraphZoomControls(this);
                AddPanel(ZoomControlsPosition, _zoomControls);
            }
            else if (_zoomControls is not null)
            {
                RemovePanelHosting(_zoomControls);
                _zoomControls = null;
            }

            Invalidate();
        }
    }

    private GraphPanelPosition _zoomControlsPosition = GraphPanelPosition.BottomLeft;

    /// <summary>
    /// Which corner the zoom cluster pins to. Applies immediately: the position used to be read
    /// only while the cluster was being created, so writing it on a graph already showing one did
    /// nothing until the feature was toggled off and on again — while GraphPanel.Position, the same
    /// setting one level down, has always taken effect on the next layout.
    /// </summary>
    public GraphPanelPosition ZoomControlsPosition
    {
        get => _zoomControlsPosition;
        set
        {
            if (_zoomControlsPosition == value)
                return;
            _zoomControlsPosition = value;
            RepositionPanelHosting(_zoomControls, value);
        }
    }

    private GraphMinimap? _minimap;
    private bool _showMinimap;

    internal GraphMinimap? MinimapForTests => _minimap;

    /// <summary>Show the graph overview minimap. Default false.</summary>
    public bool ShowMinimap
    {
        get => _showMinimap;
        set
        {
            if (_showMinimap == value)
                return;
            _showMinimap = value;
            if (value)
            {
                _minimap = new GraphMinimap(this);
                AddPanel(MinimapPosition, _minimap);
            }
            else if (_minimap is not null)
            {
                RemovePanelHosting(_minimap);
                _minimap = null;
            }

            Invalidate();
        }
    }

    private GraphPanelPosition _minimapPosition = GraphPanelPosition.BottomRight;

    /// <summary>Which corner the minimap pins to. Applies immediately, as
    /// <see cref="ZoomControlsPosition"/> does.</summary>
    public GraphPanelPosition MinimapPosition
    {
        get => _minimapPosition;
        set
        {
            if (_minimapPosition == value)
                return;
            _minimapPosition = value;
            RepositionPanelHosting(_minimap, value);
        }
    }

    private void RepositionPanelHosting(Control? content, GraphPanelPosition position)
    {
        if (content is null)
            return;

        var panel = _panels.FirstOrDefault(p => ReferenceEquals(p.Content, content));
        if (panel is null)
            return;

        panel.Position = position;
        SyncPanelBounds(panel);
        Invalidate();
    }

    /// <summary>
    /// Retire a panel returned by <see cref="AddPanel"/>. Disposes the panel and, with it, the
    /// content that was handed in — the same semantics every other removal in this control has,
    /// since they all go through ContainerControl.Remove.
    /// </summary>
    public void RemovePanel(GraphPanel panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        if (!_panels.Remove(panel))
            return;

        Overlay.Remove(panel);
        Invalidate();
    }

    private void RemovePanelHosting(Control content)
    {
        var panel = _panels.FirstOrDefault(p => ReferenceEquals(p.Content, content));
        if (panel is null)
            return;
        _panels.Remove(panel);
        Overlay.Remove(panel);
    }

    private void SyncPanelBounds(GraphPanel panel)
    {
        panel.PerformLayout();
        int inset = panel.EffectiveInset;
        panel.X = panel.Position switch
        {
            GraphPanelPosition.TopLeft or GraphPanelPosition.BottomLeft => inset,
            GraphPanelPosition.TopRight or GraphPanelPosition.BottomRight => Width - panel.Width - inset,
            _ => (Width - panel.Width) / 2,
        };
        panel.Y = panel.Position switch
        {
            GraphPanelPosition.TopLeft or GraphPanelPosition.TopCenter or GraphPanelPosition.TopRight => inset,
            _ => Height - panel.Height - inset,
        };
    }

    /// <summary>
    /// The overlay spans the whole canvas so its children can be placed anywhere in canvas-local
    /// coordinates. It is re-raised to the end of Children because HitTestEngine picks in reverse
    /// insertion order and ignores PaintOnTop — a node host added later would otherwise be picked
    /// in front of chrome that paints above it.
    /// </summary>
    private void SyncOverlayBounds()
    {
        var overlay = Overlay;
        overlay.X = 0;
        overlay.Y = 0;
        overlay.Width = Width;
        overlay.Height = Height;
        BringToFront(overlay);

        foreach (var panel in _panels)
            SyncPanelBounds(panel);
    }

    /// <summary>
    /// Centre chrome horizontally over a node and sit it <paramref name="gap"/> units above the
    /// node's top edge, in canvas-local coordinates. The chrome's own size is never touched, so it
    /// stays legible at every zoom while the node it points at does not.
    /// </summary>
    internal void AnchorToNode(Control chrome, GraphNode node, int gap)
    {
        var topLeft = GraphToScreen(node.X, node.Y);
        float screenWidth = node.EffectiveWidth * Viewport.Zoom;
        chrome.X = (int)MathF.Round(topLeft.X + (screenWidth - chrome.Width) / 2f);
        chrome.Y = (int)MathF.Round(topLeft.Y) - chrome.Height - gap;
    }

    /// <summary>
    /// Centre chrome on a graph-space point — used by the edge toolbar at a label anchor. The
    /// horizontal centring is computed in float and rounded once at the final pixel, consistent
    /// with <see cref="AnchorToNode"/>.
    /// </summary>
    internal void AnchorToPoint(Control chrome, GraphPoint graphPoint, int gap)
    {
        var screen = GraphToScreen(graphPoint.X, graphPoint.Y);
        chrome.X = (int)MathF.Round(screen.X - chrome.Width / 2f);
        chrome.Y = (int)MathF.Round(screen.Y) - chrome.Height - gap;
    }

    [ThemeExempt("gap between a node's top edge and its toolbar, in logical units - chrome geometry")]
    private const int ToolbarGap = 8;

    /// <summary>
    /// Re-place the toolbars that are already up, after the viewport or a node moved. Deliberately
    /// NOT <see cref="SyncNodeToolbars"/>: that walks every node and edge deciding lifetime, which
    /// would put an O(nodes+edges) pass on every frame of a pan or a drag. Nothing here can change
    /// which toolbars exist, so iterating the two dictionaries — normally empty, at most a handful
    /// of entries — is the whole cost, and the count check makes the common case free.
    /// </summary>
    private void ReanchorToolbars()
    {
        // The inline label editor is overlay chrome anchored to graph content too, and it can be
        // up while no toolbar is.
        PlaceLabelEditor();

        if (_nodeToolbars.Count == 0 && _edgeToolbars.Count == 0)
            return;

        foreach (var (id, toolbar) in _nodeToolbars)
            if (Nodes[id] is { } node)
                AnchorToNode(toolbar, node, ToolbarGap);

        foreach (var (id, toolbar) in _edgeToolbars)
            if (Edges[id] is { } edge && PathFor(edge) is { } path)
                AnchorToPoint(toolbar, path.LabelAnchor, ToolbarGap);
    }

    private readonly Dictionary<string, GraphObjectToolbar> _nodeToolbars = [];

    internal GraphObjectToolbar? ToolbarForTests(GraphNode node) => _nodeToolbars.GetValueOrDefault(node.Id);

    /// <summary>
    /// Throw away a node's toolbar so the next sync builds a fresh one. A toolbar captures its
    /// object at construction but is stored under the object's id, so after a same-id replacement
    /// every later sync sees it as present and wanted and keeps it — while each of its commands
    /// still carries the detached instance, acting on an object no longer in the graph.
    /// </summary>
    private void DiscardNodeToolbar(string nodeId)
    {
        if (_nodeToolbars.Remove(nodeId, out var toolbar))
            Overlay.Remove(toolbar);
    }

    /// <summary>The edge counterpart of <see cref="DiscardNodeToolbar"/>.</summary>
    private void DiscardEdgeToolbar(string edgeId)
    {
        if (_edgeToolbars.Remove(edgeId, out var toolbar))
            Overlay.Remove(toolbar);
    }

    /// <summary>
    /// An edge object was swapped out. Its toolbar was built against the old object, so drop both
    /// ids' toolbars and let the next sync rebuild against whatever is in the graph now.
    /// </summary>
    internal void OnEdgeReplaced(string oldEdgeId, string newEdgeId)
    {
        DiscardEdgeToolbar(oldEdgeId);
        DiscardEdgeToolbar(newEdgeId);
        SyncEdgeToolbars();
    }

    /// <summary>
    /// A selected node keeps its toolbar until deselected. An unselected one shows it only while
    /// the pointer is over the node OR over the toolbar itself — leaving the node alone would tear
    /// the toolbar down as the user reached for it.
    /// </summary>
    internal void SyncNodeToolbars()
    {
        PruneOrphanedToolbars();

        foreach (var node in Nodes)
        {
            bool wanted = node.Toolbar is { Count: > 0 } && (node.Selected || IsToolbarPointerTarget(node));
            bool present = _nodeToolbars.ContainsKey(node.Id);

            if (wanted && !present)
            {
                var toolbar = new GraphObjectToolbar(node.Toolbar!, node);
                _nodeToolbars[node.Id] = toolbar;
                Overlay.Add(toolbar);

                // Stack/Inline arrange within an already-set size rather than sizing themselves —
                // the same reason GraphPanel.PerformLayout measures its Content before arranging it.
                // Without this the toolbar stays 0x0: invisible, and never hit by OverlayChildAt.
                var measured = toolbar.Measure(new Size(int.MaxValue, int.MaxValue));
                toolbar.Width = measured.Width;
                toolbar.Height = measured.Height;
                toolbar.PerformLayout();
            }
            else if (!wanted && present)
            {
                Overlay.Remove(_nodeToolbars[node.Id]);
                _nodeToolbars.Remove(node.Id);
            }

            if (_nodeToolbars.TryGetValue(node.Id, out var live))
            {
                live.RefreshItemState();
                AnchorToNode(live, node, ToolbarGap);
            }
        }

        BringToFront(Overlay);
    }

    private bool IsToolbarPointerTarget(GraphNode node) =>
        ReferenceEquals(HoveredNode, node)
        || (_nodeToolbars.TryGetValue(node.Id, out var toolbar) && ReferenceEquals(HoveredOverlayControl, toolbar));

    /// <summary>
    /// Drop toolbars whose node left the graph. <see cref="SyncNodeToolbars"/> otherwise only
    /// visits live <see cref="Nodes"/>, so a node removed while its toolbar was up (selected or
    /// hovered) would leave that toolbar as a permanent, un-anchored orphan in the overlay.
    /// </summary>
    private void PruneOrphanedToolbars()
    {
        if (_nodeToolbars.Count == 0)
            return;

        List<string>? orphaned = null;
        foreach (var id in _nodeToolbars.Keys)
            if (Nodes[id] is null)
                (orphaned ??= []).Add(id);

        if (orphaned is null)
            return;

        foreach (var id in orphaned)
        {
            Overlay.Remove(_nodeToolbars[id]);
            _nodeToolbars.Remove(id);
        }
    }

    private readonly Dictionary<string, GraphObjectToolbar> _edgeToolbars = [];

    internal GraphObjectToolbar? EdgeToolbarForTests(GraphEdge edge) => _edgeToolbars.GetValueOrDefault(edge.Id);

    /// <summary>
    /// Same lifecycle as <see cref="SyncNodeToolbars"/>, anchored at the edge's label anchor instead
    /// of above a node. A dangling edge — one whose <see cref="PathFor"/> resolves to null because an
    /// endpoint or handle no longer resolves — has nowhere to anchor, so it can never want a toolbar;
    /// an edge that already had one torn down the moment it goes dangling, the same as any other
    /// !wanted transition.
    /// </summary>
    internal void SyncEdgeToolbars()
    {
        PruneOrphanedEdgeToolbars();

        foreach (var edge in Edges)
        {
            var path = PathFor(edge);
            bool wanted = path is not null && edge.Toolbar is { Count: > 0 } && (edge.Selected || IsToolbarPointerTarget(edge));
            bool present = _edgeToolbars.ContainsKey(edge.Id);

            if (wanted && !present)
            {
                var toolbar = new GraphObjectToolbar(edge.Toolbar!, edge);
                _edgeToolbars[edge.Id] = toolbar;
                Overlay.Add(toolbar);

                var measured = toolbar.Measure(new Size(int.MaxValue, int.MaxValue));
                toolbar.Width = measured.Width;
                toolbar.Height = measured.Height;
                toolbar.PerformLayout();
            }
            else if (!wanted && present)
            {
                Overlay.Remove(_edgeToolbars[edge.Id]);
                _edgeToolbars.Remove(edge.Id);
            }

            if (path is not null && _edgeToolbars.TryGetValue(edge.Id, out var live))
                AnchorToPoint(live, path.LabelAnchor, ToolbarGap);
        }

        BringToFront(Overlay);
    }

    private bool IsToolbarPointerTarget(GraphEdge edge) =>
        ReferenceEquals(HoveredEdge, edge)
        || (_edgeToolbars.TryGetValue(edge.Id, out var toolbar) && ReferenceEquals(HoveredOverlayControl, toolbar));

    /// <summary>Drop toolbars whose edge left the graph — edges are removed by cascade whenever an
    /// incident node goes, so this orphan window opens at least as often as the node one.</summary>
    private void PruneOrphanedEdgeToolbars()
    {
        if (_edgeToolbars.Count == 0)
            return;

        List<string>? orphaned = null;
        foreach (var id in _edgeToolbars.Keys)
            if (Edges[id] is null)
                (orphaned ??= []).Add(id);

        if (orphaned is null)
            return;

        foreach (var id in orphaned)
        {
            Overlay.Remove(_edgeToolbars[id]);
            _edgeToolbars.Remove(id);
        }
    }
}
