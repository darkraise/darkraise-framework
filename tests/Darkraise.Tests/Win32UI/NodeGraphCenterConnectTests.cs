namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCenterConnectTests
{
    public NodeGraphCenterConnectTests() => ThemeManager.Initialize();

    /// <summary>Two 100x50 cards, "a" at (100,100) and "b" at (400,100), under the centre-disc mode.</summary>
    internal static NodeGraph TwoCards(GraphConnectMode mode = GraphConnectMode.Center)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(2, 2);
        graph.Options.Interaction.ConnectMode = mode;
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 400f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        return graph;
    }

    /// <summary>The host of a node, so a press can be routed the way the input router routes it.</summary>
    internal static GraphNodeHost HostOf(NodeGraph graph, string id) => graph.HostFor(graph.Nodes[id]!)!;

    /// <summary>Press a graph-space point on a node, converting to the host-local coordinates the router uses.</summary>
    internal static void PressAt(NodeGraph graph, string id, float graphX, float graphY, bool control = false)
    {
        var host = HostOf(graph, id);
        graph.OnHostPressedForTests(host, MouseButton.Left, (int)graphX - host.X, (int)graphY - host.Y, control);
    }

    [Fact]
    public void ACentrePressSelectsImmediatelyAndArmsRatherThanConnecting()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 150f, 125f);

        Assert.True(graph.Nodes["a"]!.Selected);
        Assert.Equal(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }

    [Fact]
    public void AClickInTheCentreConnectsNothing()
    {
        var graph = TwoCards();
        int edgesBefore = graph.Edges.Count;

        PressAt(graph, "a", 150f, 125f);
        graph.OnMouseUp(MouseButton.Left, 150, 125);

        Assert.Equal(edgesBefore, graph.Edges.Count);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }

    [Fact]
    public void LeavingTheToleranceRectanglePromotesTheArmToAConnection()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 150f, 125f);
        graph.OnMouseMove(260, 125);

        Assert.True(graph.IsConnectingForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void APressOffTheDiscStillDragsTheNode()
    {
        var graph = TwoCards();

        PressAt(graph, "a", 108f, 105f);
        graph.OnMouseMove(160, 160);

        Assert.False(graph.IsConnectingForTests);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.NotEqual(100f, graph.Nodes["a"]!.X);
    }

    [Fact]
    public void CtrlClickInTheCentreStillTogglesMembership()
    {
        var graph = TwoCards();
        graph.SelectNodeForTests(graph.Nodes["a"]!);

        PressAt(graph, "a", 150f, 125f, control: true);

        Assert.False(graph.Nodes["a"]!.Selected);
        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
    }

    [Fact]
    public void ARemovedNodeCancelsTheArmRatherThanConnectingFromNothing()
    {
        var graph = TwoCards();
        PressAt(graph, "a", 150f, 125f);

        graph.Nodes.Remove(graph.Nodes["a"]!);
        graph.OnMouseMove(260, 125);

        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }

    [Fact]
    public void EscapeCancelsAnArmedConnection()
    {
        var graph = TwoCards();
        PressAt(graph, "a", 150f, 125f);

        // The path a user actually takes: the real key handler, not the CancelActiveGesture seam.
        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);

        PressAt(graph, "a", 150f, 125f);

        graph.CancelActiveGestureForTests();

        Assert.NotEqual(NodeGraph.InteractionMode.ConnectPressPending, graph.CurrentModeForTests);
        Assert.False(graph.IsConnectingForTests);
    }
}
