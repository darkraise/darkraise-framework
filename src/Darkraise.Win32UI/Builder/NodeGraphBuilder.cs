namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>Fluent builder for <see cref="NodeGraph"/>.</summary>
public class NodeGraphBuilder : ViewBuilder<NodeGraph, NodeGraphBuilder>
{
    public NodeGraphBuilder()
        : base(new NodeGraph()) { }

    /// <summary>
    /// Starts from a configured <see cref="GraphOptions"/> — a preset, usually. Taken here rather
    /// than offered as a fluent step because every other method on this builder writes INTO the
    /// options: a chain that assigned a whole instance halfway through would silently discard
    /// everything before it, and nothing at the call site would say so. Taken first, a later call
    /// refines the preset instead.
    /// </summary>
    public NodeGraphBuilder(GraphOptions options)
        : base(new NodeGraph { Options = options }) { }

    /// <summary>Add a node to the graph.</summary>
    public NodeGraphBuilder Node(GraphNode node)
    {
        Control.Nodes.Add(node);
        return this;
    }

    /// <summary>Add an edge to the graph.</summary>
    public NodeGraphBuilder Edge(GraphEdge edge)
    {
        Control.Edges.Add(edge);
        return this;
    }

    /// <summary>Add a perimeter-attached shape node of the built-in <c>"shape"</c> type.</summary>
    public NodeGraphBuilder ShapeNode(
        string id,
        GraphShape shape,
        string label,
        float x,
        float y,
        float? width = null,
        float? height = null
    )
    {
        Control.Nodes.Add(
            new GraphNode
            {
                Id = id,
                Type = "shape",
                Shape = shape,
                Label = label,
                X = x,
                Y = y,
                Width = width,
                Height = height,
                EdgeAttachment = EdgeAttachment.Perimeter,
            }
        );
        return this;
    }

    /// <summary>Register a template that builds content for nodes of the given type.</summary>
    public NodeGraphBuilder NodeType(
        string type,
        Func<GraphNode, Control> contentFactory,
        IReadOnlyList<GraphHandle>? defaultHandles = null
    )
    {
        Control.RegisterNodeType(type, contentFactory, defaultHandles);
        return this;
    }

    /// <summary>Enables snapping node positions to a grid, in graph units; the default cell size is 15 by 15.</summary>
    public NodeGraphBuilder Snap(bool enabled = true, int cellWidth = 15, int cellHeight = 15)
    {
        Control.Options.Viewport.SnapToGrid = enabled;
        Control.Options.Viewport.SnapGrid = new Size(cellWidth, cellHeight);
        return this;
    }

    /// <summary>
    /// Sets the minimum and maximum zoom, as multipliers of 1:1 scale. Throws if
    /// <paramref name="min"/> is not positive or the pair is transposed.
    /// </summary>
    public NodeGraphBuilder ZoomRange(float min, float max)
    {
        Control.SetZoomRange(min, max);
        return this;
    }

    /// <summary>Frames the whole graph in the viewport once it first has both a size and nodes.</summary>
    public NodeGraphBuilder FitOnLoad(bool fit = true)
    {
        Control.Options.Viewport.FitViewOnLoad = fit;
        return this;
    }

    /// <summary>Sets the canvas backdrop pattern; a null gap tracks the snap grid.</summary>
    public NodeGraphBuilder Background(GraphBackground background, float? gap = null)
    {
        Control.Options.Chrome.Background = background;
        Control.Options.Chrome.BackgroundGap = gap;
        return this;
    }

    /// <summary>Sets the path shape used to route edges.</summary>
    public NodeGraphBuilder ConnectionLine(GraphEdgeRouting routing)
    {
        Control.Options.Edges.Routing = routing;
        return this;
    }

    /// <summary>Sets the final veto over whether a proposed link may be created, run after structural checks.</summary>
    public NodeGraphBuilder ValidateConnection(Func<GraphConnection, bool> predicate)
    {
        Control.Options.Interaction.IsValidConnection = predicate;
        return this;
    }

    /// <summary>Invokes the handler when the selected nodes or edges change.</summary>
    public NodeGraphBuilder OnSelectionChanged(EventHandler<EventArgs> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }

    /// <summary>Handles the cancelable pre-creation event for a proposed connection; set <c>e.Cancel</c> to veto it.</summary>
    public NodeGraphBuilder OnConnectionCreating(EventHandler<GraphConnectionEventArgs> handler)
    {
        Control.ConnectionCreating += handler;
        return this;
    }

    /// <summary>Invokes the handler with the new edge after a connection is created.</summary>
    public NodeGraphBuilder OnConnectionCreated(EventHandler<GraphConnectionEventArgs> handler)
    {
        Control.ConnectionCreated += handler;
        return this;
    }

    /// <summary>Handles the cancelable pre-deletion event; set <c>e.Cancel</c> to veto the deletion.</summary>
    public NodeGraphBuilder OnDeleting(EventHandler<GraphDeletionEventArgs> handler)
    {
        Control.Deleting += handler;
        return this;
    }

    /// <summary>Invokes the handler with what was removed after nodes and edges are deleted.</summary>
    public NodeGraphBuilder OnDeleted(EventHandler<GraphDeletionEventArgs> handler)
    {
        Control.Deleted += handler;
        return this;
    }

    /// <summary>Invokes the handler with the before/after positions once a node drag completes.</summary>
    public NodeGraphBuilder OnNodeDragCompleted(EventHandler<GraphNodeDragEventArgs> handler)
    {
        Control.NodeDragCompleted += handler;
        return this;
    }

    /// <summary>Shows the zoom in/out, fit-view and lock cluster.</summary>
    public NodeGraphBuilder ZoomControls(bool show = true, GraphPanelPosition position = GraphPanelPosition.BottomLeft)
    {
        Control.Options.Chrome.ZoomControlsPosition = position;
        Control.Options.Chrome.ShowZoomControls = show;
        return this;
    }

    /// <summary>Shows the graph overview minimap.</summary>
    public NodeGraphBuilder Minimap(bool show = true, GraphPanelPosition position = GraphPanelPosition.BottomRight)
    {
        Control.Options.Chrome.MinimapPosition = position;
        Control.Options.Chrome.ShowMinimap = show;
        return this;
    }

    /// <summary>Invokes the handler with the before/after bounds once a node resize completes.</summary>
    public NodeGraphBuilder OnNodeResized(EventHandler<GraphNodeResizeEventArgs> handler)
    {
        Control.NodeResized += handler;
        return this;
    }

    /// <summary>Invokes the handler before an edge endpoint is repointed; the handler may veto it.</summary>
    public NodeGraphBuilder OnEdgeReconnecting(EventHandler<GraphEdgeReconnectEventArgs> handler)
    {
        Control.EdgeReconnecting += handler;
        return this;
    }

    /// <summary>Invokes the handler once an edge endpoint has been repointed.</summary>
    public NodeGraphBuilder OnEdgeReconnected(EventHandler<GraphEdgeReconnectEventArgs> handler)
    {
        Control.EdgeReconnected += handler;
        return this;
    }

    /// <summary>Invokes the handler whenever the hovered node, edge or handle changes.</summary>
    public NodeGraphBuilder OnHoverChanged(EventHandler<EventArgs> handler)
    {
        Control.HoverChanged += handler;
        return this;
    }

    /// <summary>Makes the canvas read-only: pan, zoom and the programmatic API keep working.</summary>
    public NodeGraphBuilder Interactive(bool interactive = true)
    {
        Control.Options.Interaction.Interactive = interactive;
        return this;
    }

    /// <summary>What a plain left drag on blank canvas does. Marquee is the default.</summary>
    public NodeGraphBuilder DragMode(CanvasDragMode mode)
    {
        Control.Options.Interaction.CanvasDragMode = mode;
        return this;
    }

    /// <summary>Alignment helper lines during node drag and resize. On by default.</summary>
    public NodeGraphBuilder Guides(bool enabled = true)
    {
        Control.Options.Interaction.AlignmentGuides = enabled;
        return this;
    }

    /// <summary>Scroll while a gesture sits at the canvas edge. On by default.</summary>
    public NodeGraphBuilder AutoPan(bool enabled = true)
    {
        Control.Options.Interaction.AutoPan = enabled;
        return this;
    }

    /// <summary>Invokes the handler when an inline label edit commits a different string.</summary>
    public NodeGraphBuilder OnLabelEdited(EventHandler<GraphLabelEditedEventArgs> handler)
    {
        Control.LabelEdited += handler;
        return this;
    }

    /// <summary>Invokes the handler with the rectangle a draw-annotation gesture swept out.</summary>
    public NodeGraphBuilder OnAnnotationDrawn(EventHandler<GraphAnnotationDrawnEventArgs> handler)
    {
        Control.AnnotationDrawn += handler;
        return this;
    }

    /// <summary>Invokes the handler once an annotation drag settles.</summary>
    public NodeGraphBuilder OnAnnotationMoved(EventHandler<GraphAnnotationBoundsEventArgs> handler)
    {
        Control.AnnotationMoved += handler;
        return this;
    }

    /// <summary>Invokes the handler once an annotation resize settles.</summary>
    public NodeGraphBuilder OnAnnotationResized(EventHandler<GraphAnnotationBoundsEventArgs> handler)
    {
        Control.AnnotationResized += handler;
        return this;
    }

    /// <summary>Invokes the handler once a z-order command changed the selection's ZIndex.</summary>
    public NodeGraphBuilder OnZOrderChanged(EventHandler<GraphZOrderEventArgs> handler)
    {
        Control.ZOrderChanged += handler;
        return this;
    }
}
