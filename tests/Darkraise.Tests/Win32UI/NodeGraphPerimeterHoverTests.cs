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

        // On the top edge, well clear of the corner and top-mid resize grips and of both side
        // ports ("in" at 100,125 and "out" at 200,125) — a clean band press.
        NodeGraphCenterConnectTests.PressAt(graph, "a", 130f, 104f);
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
