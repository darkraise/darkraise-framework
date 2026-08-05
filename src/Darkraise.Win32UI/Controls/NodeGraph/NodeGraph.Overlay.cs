namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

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

    public GraphPanelPosition ZoomControlsPosition { get; set; } = GraphPanelPosition.BottomLeft;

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

    public GraphPanelPosition MinimapPosition { get; set; } = GraphPanelPosition.BottomRight;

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
}
