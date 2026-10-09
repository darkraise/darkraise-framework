namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBuilderTests
{
    private const int VkDelete = 0x2E;

    public NodeGraphBuilderTests() => ThemeManager.Initialize();

    private static (GraphNode Node, GraphHandle Handle) SourceOf(NodeGraph graph, string id)
    {
        var node = graph.Nodes[id]!;
        return (node, node.Handles.First(h => h.Kind == HandleKind.Source));
    }

    [Fact]
    public void Builder_AddsNodesAndEdges()
    {
        var graph = View.NodeGraph()
            .Node(
                new GraphNode
                {
                    Id = "a",
                    X = 0f,
                    Y = 0f,
                    Width = 50f,
                    Height = 50f,
                }
            )
            .Node(
                new GraphNode
                {
                    Id = "b",
                    X = 200f,
                    Y = 0f,
                    Width = 50f,
                    Height = 50f,
                }
            )
            .Edge(
                new GraphEdge
                {
                    Id = "e",
                    SourceId = "a",
                    TargetId = "b",
                }
            )
            .Build();

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Single(graph.Edges);
    }

    [Fact]
    public void Builder_ConfiguresSnapping()
    {
        var graph = View.NodeGraph().Snap(true, 20, 25).Build();

        Assert.True(graph.Options.Viewport.SnapToGrid);
        Assert.Equal(20, graph.Options.Viewport.SnapGrid.Width);
        Assert.Equal(25, graph.Options.Viewport.SnapGrid.Height);
    }

    [Fact]
    public void BackgroundBuilderSetsTheVariant()
    {
        var graph = View.NodeGraph().Background(GraphBackground.Cross).Build();

        Assert.Equal(GraphBackground.Cross, graph.Options.Chrome.Background);
    }

    [Fact]
    public void Builder_ConfiguresZoomRangeAndFitOnLoad()
    {
        var graph = View.NodeGraph().ZoomRange(0.5f, 3f).FitOnLoad().Build();

        Assert.Equal(0.5f, graph.Options.Viewport.MinZoom, 3);
        Assert.Equal(3f, graph.Options.Viewport.MaxZoom, 3);
        Assert.True(graph.Options.Viewport.FitViewOnLoad);
    }

    [Fact]
    public void Builder_RegistersCustomNodeTypes()
    {
        var graph = View.NodeGraph()
            .NodeType("custom", _ => View.Label("x").Build())
            .Node(new GraphNode { Id = "a", Type = "custom" })
            .Build();

        Assert.NotEmpty(graph.HostFor(graph.Nodes["a"]!)!.Children);
    }

    [Fact]
    public void Builder_SetsTheConnectionLineRoutingAndValidator()
    {
        var graph = View.NodeGraph().ConnectionLine(GraphEdgeRouting.SmoothStep).ValidateConnection(_ => false).Build();

        Assert.Equal(GraphEdgeRouting.SmoothStep, graph.Options.Edges.Routing);
        Assert.NotNull(graph.Options.Interaction.IsValidConnection);
    }

    [Fact]
    public void Builder_RegistersNodeTypesBeforeAddingNodes()
    {
        // Nodes.Add materialises content synchronously (GraphNodeCollection.InsertItem -> OnNodeAdded),
        // before the later NodeType call runs, so a node declared first falls back to the "default"
        // template while one declared after the registration picks it up. Asserting the fallback and
        // the registered template land differently is what makes this more than a smoke test: the
        // old version asserted only that the node existed, which no templating change could break.
        var graph = View.NodeGraph()
            .Node(new GraphNode { Id = "early", Type = "late" })
            .NodeType("late", _ => new Button { Text = "y" })
            .Node(new GraphNode { Id = "after", Type = "late" })
            .Build();

        Assert.NotNull(graph.Nodes["early"]);
        Assert.IsNotType<Button>(graph.HostFor(graph.Nodes["early"]!)!.Children[0]);
        Assert.IsType<Button>(graph.HostFor(graph.Nodes["after"]!)!.Children[0]);
    }

    [Fact]
    public void Builder_OnSelectionChanged_FiresWhenANodeIsSelected()
    {
        int fired = 0;
        var graph = View.NodeGraph().Node(new GraphNode { Id = "a" }).OnSelectionChanged((_, _) => fired++).Build();

        graph.SelectNode(graph.Nodes["a"]!);

        Assert.Equal(1, fired);
    }

    [Fact]
    public void Builder_OnConnectionCreating_FiresBeforeTheEdgeExists()
    {
        GraphConnectionEventArgs? captured = null;
        var graph = View.NodeGraph()
            .Width(800)
            .Height(600)
            .Node(
                new GraphNode
                {
                    Id = "a",
                    X = 100f,
                    Y = 100f,
                    Width = 100f,
                    Height = 50f,
                }
            )
            .Node(
                new GraphNode
                {
                    Id = "b",
                    X = 400f,
                    Y = 100f,
                    Width = 100f,
                    Height = 50f,
                }
            )
            .OnConnectionCreating((_, e) => captured = e)
            .Build();
        graph.IsVisualNode = true;
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(400, 125);
        graph.OnMouseUp(MouseButton.Left, 400, 125);

        Assert.NotNull(captured);
        Assert.Null(captured!.Edge);
    }

    [Fact]
    public void Builder_OnConnectionCreated_CarriesTheNewEdge()
    {
        GraphConnectionEventArgs? captured = null;
        var graph = View.NodeGraph()
            .Width(800)
            .Height(600)
            .Node(
                new GraphNode
                {
                    Id = "a",
                    X = 100f,
                    Y = 100f,
                    Width = 100f,
                    Height = 50f,
                }
            )
            .Node(
                new GraphNode
                {
                    Id = "b",
                    X = 400f,
                    Y = 100f,
                    Width = 100f,
                    Height = 50f,
                }
            )
            .OnConnectionCreated((_, e) => captured = e)
            .Build();
        graph.IsVisualNode = true;
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var (node, handle) = SourceOf(graph, "a");

        graph.BeginConnectionForTests(node, handle, 200, 125);
        graph.OnMouseMove(400, 125);
        graph.OnMouseUp(MouseButton.Left, 400, 125);

        Assert.NotNull(captured);
        Assert.Same(graph.Edges[0], captured!.Edge);
    }

    [Fact]
    public void Builder_OnDeleting_CanVetoTheDeletion()
    {
        var graph = View.NodeGraph()
            .Node(
                new GraphNode
                {
                    Id = "a",
                    X = 100f,
                    Y = 100f,
                    Width = 80f,
                    Height = 40f,
                }
            )
            .OnDeleting((_, e) => e.Cancel = true)
            .Build();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.Single(graph.Nodes);
    }

    [Fact]
    public void Builder_OnDeleted_ReportsWhatWasRemoved()
    {
        GraphDeletionEventArgs? captured = null;
        var graph = View.NodeGraph()
            .Node(
                new GraphNode
                {
                    Id = "a",
                    X = 100f,
                    Y = 100f,
                    Width = 80f,
                    Height = 40f,
                }
            )
            .OnDeleted((_, e) => captured = e)
            .Build();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.HandleKeyForTests(VkDelete, shift: false);

        Assert.NotNull(captured);
        Assert.Single(captured!.Nodes);
        Assert.Equal("a", captured.Nodes[0].Id);
    }

    [Fact]
    public void Builder_OnNodeDragCompleted_FiresAfterADrag()
    {
        GraphNodeDragEventArgs? captured = null;
        var graph = View.NodeGraph()
            .Width(800)
            .Height(600)
            .Node(
                new GraphNode
                {
                    Id = "a",
                    X = 100f,
                    Y = 100f,
                    Width = 80f,
                    Height = 40f,
                }
            )
            .OnNodeDragCompleted((_, e) => captured = e)
            .Build();
        graph.IsVisualNode = true;
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 110);
        graph.OnMouseUp(MouseButton.Left, 150, 110);

        Assert.NotNull(captured);
        Assert.Single(captured!.Nodes);
    }

    [Fact]
    public void InteractionHelpersConfigureTheGraph()
    {
        var graph = View.NodeGraph().DragMode(CanvasDragMode.Pan).Guides(false).Build();
        Assert.Equal(CanvasDragMode.Pan, graph.Options.Interaction.CanvasDragMode);
        Assert.False(graph.Options.Interaction.AlignmentGuides);
    }

    [Fact]
    public void NodeAndEdgeExtensionsSetTheFlags()
    {
        var node = new GraphNode().ZIndex(3).LabelEditable();
        Assert.Equal(3, node.ZIndex);
        Assert.True(node.LabelEditable);
        Assert.True(
            new GraphEdge { SourceId = "a", TargetId = "b" }
                .LabelEditable()
                .LabelEditable
        );
        var annotation = new GraphAnnotation().Locked();
        Assert.False(annotation.Movable);
        Assert.False(annotation.Resizable);
    }

    [Fact]
    public void EventHelpersSubscribe()
    {
        int hits = 0;
        var graph = View.NodeGraph()
            .OnLabelEdited((_, _) => hits++)
            .OnAnnotationDrawn((_, _) => hits++)
            .OnAnnotationMoved((_, _) => hits++)
            .OnAnnotationResized((_, _) => hits++)
            .OnZOrderChanged((_, _) => hits++)
            .Node(
                new GraphNode
                {
                    Id = "a",
                    Label = "A",
                    LabelEditable = true,
                    Width = 80f,
                    Height = 40f,
                }
            )
            .Build();
        graph.Width = 800;
        graph.Height = 600;
        graph.IsVisualNode = true;
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        graph.BeginLabelEdit(graph.Nodes["a"]!);
        graph.LabelEditorForTests!.Text = "B";
        graph.LabelEditorForTests!.RaiseSubmittedForTest();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.BringToFront();

        Assert.Equal(2, hits);
    }
}
