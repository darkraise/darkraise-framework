namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphConnectAffordancePaintTests
{
    public NodeGraphConnectAffordancePaintTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphNodeHost Host) Painted(GraphConnectMode mode, bool selected)
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(mode);
        var node = graph.Nodes["a"]!;
        if (selected)
            graph.SelectNodeForTests(node);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        return (graph, host);
    }

    [Fact]
    public void ASelectedCentreModeNodePaintsItsRingAndNotItsPorts()
    {
        var (_, host) = Painted(GraphConnectMode.Center, selected: true);

        Assert.Equal(1, host.CenterGripPaintCountForTests);
        Assert.Equal(0, host.HandlePaintCountForTests);
    }

    [Fact]
    public void AnUnhoveredUnselectedNodePaintsNothingUnderOnHoverVisibility()
    {
        var (_, host) = Painted(GraphConnectMode.Center, selected: false);

        Assert.Equal(0, host.CenterGripPaintCountForTests);
    }

    [Fact]
    public void AlwaysVisibilityPaintsTheRingWithoutSelection()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        graph.Options.Nodes.HandleVisibility = GraphHandleVisibility.Always;

        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(1, host.CenterGripPaintCountForTests);
    }

    [Fact]
    public void PortsComeBackWhileAConnectionIsInFlightBecauseTheyAreTheDropTargets()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var source = graph.Nodes["a"]!;
        graph.BeginConnectionForTests(source, source.Handles.First(h => h.Kind == HandleKind.Source), 150, 125);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "b");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.True(host.HandlePaintCountForTests > 0);
    }

    [Fact]
    public void ASuppressedNodePaintsNoRingAndKeepsItsPorts()
    {
        var graph = NodeGraphCenterConnectTests.TwoCards(GraphConnectMode.Center);
        var node = graph.Nodes["a"]!;
        node.Width = 16f;
        node.Height = 16f;
        graph.SelectNodeForTests(node);

        var host = NodeGraphCenterConnectTests.HostOf(graph, "a");
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(0, host.CenterGripPaintCountForTests);
        Assert.True(host.HandlePaintCountForTests > 0);
    }

    [Fact]
    public void PerimeterHoverLeavesTheHandlePaintingAlone()
    {
        var (_, host) = Painted(GraphConnectMode.PerimeterHover, selected: true);

        Assert.Equal(0, host.CenterGripPaintCountForTests);
        Assert.True(host.HandlePaintCountForTests > 0);
    }
}
