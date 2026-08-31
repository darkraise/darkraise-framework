namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphConnectModeResolutionTests
{
    public GraphConnectModeResolutionTests() => ThemeManager.Initialize();

    private static NodeGraph GraphWith(GraphConnectMode mode, float width, float height)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Options.Interaction.ConnectMode = mode;
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = width,
                Height = height,
            }
        );
        return graph;
    }

    [Fact]
    public void PortsStaysPortsWhateverTheNodeSize()
    {
        var graph = GraphWith(GraphConnectMode.Ports, 4f, 4f);

        Assert.Equal(GraphConnectMode.Ports, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));
    }

    [Fact]
    public void ACardSizedNodeCarriesTheCentreDisc()
    {
        var graph = GraphWith(GraphConnectMode.Center, 100f, 50f);

        Assert.Equal(GraphConnectMode.Center, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));
    }

    [Fact]
    public void TheDiscIsCappedSoATwentyUnitNodeKeepsADraggableMargin()
    {
        var graph = GraphWith(GraphConnectMode.Center, 20f, 20f);
        var node = graph.Nodes["a"]!;

        // 0.35 x 20 = 7, against a half-extent of 10: three units of body on every side stay
        // grabbable, which is the whole point of the cap.
        Assert.Equal(7f, graph.CenterGripRadiusForTests(node), 3);
        Assert.Equal(GraphConnectMode.Center, graph.EffectiveConnectModeForTests(node));
    }

    [Fact]
    public void ANodeTooSmallInGraphUnitsFallsBackToPorts()
    {
        // 0.35 x 16 = 5.6, under the six-unit floor.
        var graph = GraphWith(GraphConnectMode.Center, 16f, 16f);

        Assert.Equal(GraphConnectMode.Ports, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));
    }

    [Fact]
    public void ANodeLargeEnoughInGraphUnitsButNotOnScreenFallsBackToPorts()
    {
        var graph = GraphWith(GraphConnectMode.Center, 40f, 40f);
        var node = graph.Nodes["a"]!;
        Assert.Equal(GraphConnectMode.Center, graph.EffectiveConnectModeForTests(node));

        // 0.35 x 40 = 14 graph units, which at 0.05 zoom is 0.7 screen pixels: a connect trap on a
        // pixel the user can neither see nor aim at.
        graph.Options.Viewport.SetZoomRangeForTests(0.05f, 4f);
        graph.SetZoomForTests(0.05f);

        Assert.Equal(GraphConnectMode.Ports, graph.EffectiveConnectModeForTests(node));
    }

    [Fact]
    public void ThePerimeterBandIsSuppressedByTheInteriorItLeavesBehindNotByItsOwnWidth()
    {
        // min(w, h) / 2 - band = 10 - 8 = 2, under the six-unit floor: on a node this small the band
        // would be nearly the whole node, leaving no interior to drag by.
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 20f, 20f);
        Assert.Equal(GraphConnectMode.Ports, graph.EffectiveConnectModeForTests(graph.Nodes["a"]!));

        var roomy = GraphWith(GraphConnectMode.PerimeterHover, 100f, 50f);
        Assert.Equal(GraphConnectMode.PerimeterHover, roomy.EffectiveConnectModeForTests(roomy.Nodes["a"]!));
    }

    [Fact]
    public void TheDiscAnswersAtTheCentreAndNotAtTheCorner()
    {
        var graph = GraphWith(GraphConnectMode.Center, 100f, 50f);
        var node = graph.Nodes["a"]!;

        // The node spans (100,100)-(200,150) in graph units, and the identity viewport makes those
        // screen coordinates too.
        Assert.NotNull(graph.CenterGripAtForTests(node, 150f, 125f));
        Assert.Null(graph.CenterGripAtForTests(node, 105f, 105f));
    }

    [Fact]
    public void TheDiscEdgeIsInclusiveAndOneUnitFurtherIsNot()
    {
        var graph = GraphWith(GraphConnectMode.Center, 100f, 50f);
        var node = graph.Nodes["a"]!;
        float radius = graph.CenterGripRadiusForTests(node);

        Assert.NotNull(graph.CenterGripAtForTests(node, 150f + radius, 125f));
        Assert.Null(graph.CenterGripAtForTests(node, 150f + radius + 1f, 125f));
    }

    [Fact]
    public void ASuppressedNodeOffersNoDiscAtAll()
    {
        var graph = GraphWith(GraphConnectMode.Center, 16f, 16f);
        var node = graph.Nodes["a"]!;

        Assert.Null(graph.CenterGripAtForTests(node, node.X + 8f, node.Y + 8f));
    }

    [Fact]
    public void AnUnconnectableNodeOffersNoDisc()
    {
        var graph = GraphWith(GraphConnectMode.Center, 100f, 50f);
        var node = graph.Nodes["a"]!;
        node.Connectable = false;

        Assert.Null(graph.CenterGripAtForTests(node, 150f, 125f));
    }

    [Fact]
    public void TheGripIsTheSyntheticSourceHandleSoTheStateMachineHasSomethingToPin()
    {
        var graph = GraphWith(GraphConnectMode.Center, 100f, 50f);
        var node = graph.Nodes["a"]!;

        var grip = graph.CenterGripAtForTests(node, 150f, 125f);

        Assert.NotNull(grip);
        Assert.Equal("perimeter-out", grip.Id);
        Assert.Equal(HandleKind.Source, grip.Kind);
        Assert.Same(node, grip.Owner);
    }

    [Fact]
    public void TheBandHugsTheOutlineAndLeavesTheInteriorAlone()
    {
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 100f, 100f);
        var node = graph.Nodes["a"]!;

        // The node spans (100,100)-(200,200); the band is the default eight units inside the edge.
        Assert.True(graph.InPerimeterBandForTests(node, new GraphPoint(196f, 150f)));
        Assert.True(graph.InPerimeterBandForTests(node, new GraphPoint(150f, 104f)));
        Assert.False(graph.InPerimeterBandForTests(node, new GraphPoint(150f, 150f)));
        Assert.False(graph.InPerimeterBandForTests(node, new GraphPoint(180f, 150f)));
    }

    [Fact]
    public void APointOutsideTheOutlineIsNotInTheBand()
    {
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 100f, 100f);
        var node = graph.Nodes["a"]!;

        Assert.False(graph.InPerimeterBandForTests(node, new GraphPoint(210f, 150f)));
    }

    [Fact]
    public void AWiderBandReachesFurtherIn()
    {
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 100f, 100f);
        var node = graph.Nodes["a"]!;
        Assert.False(graph.InPerimeterBandForTests(node, new GraphPoint(180f, 150f)));

        graph.Options.Interaction.PerimeterHoverBand = 25f;

        Assert.True(graph.InPerimeterBandForTests(node, new GraphPoint(180f, 150f)));
    }

    [Fact]
    public void ABandPressOnASuppressedNodeYieldsNoGrip()
    {
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 20f, 20f);
        var node = graph.Nodes["a"]!;

        Assert.Null(graph.PerimeterBandGripAtForTests(node, 118f, 110f));
    }

    [Fact]
    public void ABandPressYieldsTheSameSyntheticSourceGripTheDiscDoes()
    {
        var graph = GraphWith(GraphConnectMode.PerimeterHover, 100f, 100f);
        var node = graph.Nodes["a"]!;

        var grip = graph.PerimeterBandGripAtForTests(node, 196f, 150f);

        Assert.NotNull(grip);
        Assert.Equal("perimeter-out", grip.Id);
        Assert.Equal(HandleKind.Source, grip.Kind);
        Assert.Same(node, grip.Owner);
    }
}
