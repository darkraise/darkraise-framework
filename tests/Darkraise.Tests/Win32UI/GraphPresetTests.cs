namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphPresetTests
{
    public GraphPresetTests() => ThemeManager.Initialize();

    [Fact]
    public void N8nIsFixedPortsBezierLinksAndANameBeneathTheBox()
    {
        var options = GraphOptions.N8n();

        Assert.Equal(GraphConnectMode.Ports, options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Bezier, options.Edges.Routing);
        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Below, options.Nodes.LabelPlacement);
        Assert.False(options.Nodes.LabelInFootprint);
        Assert.Equal(GraphHandleVisibility.Always, options.Nodes.HandleVisibility);
        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(16, 16), options.Viewport.SnapGrid);
    }

    [Fact]
    public void DrawIoConnectsFromTheOutlineAndRoutesWithRightAngles()
    {
        var options = GraphOptions.DrawIo();

        Assert.Equal(GraphConnectMode.PerimeterHover, options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Step, options.Edges.Routing);
        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
        Assert.False(options.Nodes.LabelInFootprint);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(10, 10), options.Viewport.SnapGrid);
        Assert.True(options.Interaction.AlignmentGuides);
    }

    [Fact]
    public void UmlMatchesDrawIoOnACoarserGrid()
    {
        var options = GraphOptions.Uml();

        Assert.Equal(GraphConnectMode.PerimeterHover, options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Step, options.Edges.Routing);
        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.True(options.Viewport.SnapToGrid);
        Assert.Equal(new Size(15, 15), options.Viewport.SnapGrid);
    }

    [Fact]
    public void RScriptConnectsFromTheCentreAndLeavesTheGridOff()
    {
        var options = GraphOptions.RScript();

        Assert.Equal(GraphConnectMode.Center, options.Interaction.ConnectMode);
        Assert.True(options.Nodes.LabelInFootprint);
        Assert.Equal(GraphHandleVisibility.OnHover, options.Nodes.HandleVisibility);
        Assert.False(options.Viewport.SnapToGrid);
    }

    /// <summary>
    /// The script canvas paints its own cards, its own labels and its own link style, so a preset
    /// that wrote them would override the app rather than configure it. Compared against a fresh
    /// instance rather than a hardcoded value: what matters is that the preset does not touch these,
    /// not what the framework's own default happens to be.
    /// </summary>
    [Fact]
    public void RScriptLeavesWhatTheAppOwnsAlone()
    {
        var options = GraphOptions.RScript();
        var untouched = new GraphOptions();

        Assert.Equal(untouched.Edges.Routing, options.Edges.Routing);
        Assert.Equal(untouched.Nodes.Chrome, options.Nodes.Chrome);
        Assert.Equal(untouched.Nodes.LabelPlacement, options.Nodes.LabelPlacement);
        Assert.Equal(untouched.Chrome.Background, options.Chrome.Background);
    }

    [Fact]
    public void RScriptSizesItsCentreDiscForASmallSquareCard()
    {
        Assert.Equal(8f, GraphOptions.RScript().Interaction.CenterGripRadius, 3);
    }

    /// <summary>
    /// A script card is 36 units square. The disc has to be small enough that the body around it is
    /// still a target — dragging a card is how a script's objects are positioned, and position is
    /// compiled semantics on that canvas.
    /// </summary>
    [Fact]
    public void TheRScriptDiscArmsAConnectionFromASquareCardsCentre()
    {
        var graph = SquareCardCanvas();
        var node = graph.Nodes["s"]!;

        // The centre of a 36-unit card at (100, 100).
        graph.OnHostPressedForTests(graph.HostFor(node)!, MouseButton.Left, 18, 18);

        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void TheRScriptDiscStillLeavesASquareCardAMarginToDragBy()
    {
        var graph = SquareCardCanvas();
        var node = graph.Nodes["s"]!;

        // Twelve units in from the top-left corner along the diagonal is 8.49 units from the
        // centre — just outside the eight-unit disc but inside the framework's twelve-unit
        // default, so this point actually discriminates the preset's radius rather than merely
        // landing in the much larger margin the corner itself provides. Still outside the
        // six-unit hit circles of the left and top ports and outside the corner resize grip.
        graph.OnHostPressedForTests(graph.HostFor(node)!, MouseButton.Left, 12, 12);

        Assert.Equal(NodeGraph.InteractionMode.PressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void EachCallReturnsAnIndependentInstance()
    {
        var first = GraphOptions.N8n();
        var second = GraphOptions.N8n();

        first.Viewport.SnapToGrid = false;

        Assert.True(second.Viewport.SnapToGrid);
    }

    /// <summary>
    /// The preset table has no attachment row: attachment is per node, and the shape builders that
    /// draw.io and UML diagrams are made of already set it. Pinned here so striking the row from the
    /// table does not leave the behaviour it stood for untested.
    /// </summary>
    [Fact]
    public void AShapeNodeAlreadyAttachesOnItsPerimeterWithoutAGraphDefault()
    {
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        graph.Options = GraphOptions.DrawIo();
        var node = new GraphNode
        {
            Id = "d",
            Type = "shape",
            X = 40f,
            Y = 40f,
            Width = 100f,
            Height = 60f,
        }
            .Shape(GraphShape.Diamond)
            .Perimeter();
        graph.Nodes.Add(node);

        Assert.Equal(EdgeAttachment.Perimeter, node.EdgeAttachment);
    }

    /// <summary>A 36-unit square card under the RScript preset, at graph (100, 100), zoom 1.</summary>
    private static NodeGraph SquareCardCanvas()
    {
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        graph.SetDragThresholdForTests(2, 2);
        graph.Options = GraphOptions.RScript();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "s",
                X = 100f,
                Y = 100f,
                Width = 36f,
                Height = 36f,
            }
        );
        return graph;
    }
}
