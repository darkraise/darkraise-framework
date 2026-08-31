namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphPerimeterHoverTests
{
    public NodeGraphPerimeterHoverTests() => ThemeManager.Initialize();

    [Fact]
    public void ABandPressArmsAConnectionAndTheInteriorStillDrags()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);

        NodeGraphCenterConnectTests.PressAt(graph, "a", 197f, 125f);
        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);

        graph.CancelActiveGestureForTests();

        NodeGraphCenterConnectTests.PressAt(graph, "a", 150f, 125f);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void ASelectedNodeStaysResizableBecauseGripsAreTestedFirst()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.PerimeterHover);
        var node = graph.Nodes["a"]!;
        node.Resizable = true;
        graph.SelectNodeForTests(node);

        // The bottom-right resize grip sits on the outline, which is inside the hover band.
        NodeGraphCenterConnectTests.PressAt(graph, "a", 200f, 150f);

        Assert.Equal(NodeGraph.InteractionMode.Resizing, graph.CurrentModeForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }
}
