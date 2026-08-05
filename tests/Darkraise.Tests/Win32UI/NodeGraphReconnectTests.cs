namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphReconnectTests
{
    public NodeGraphReconnectTests() => ThemeManager.Initialize();

    private static NodeGraph ThreeNodes()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 200f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "c",
                X = 400f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.Straight,
            }
        );
        return graph;
    }

    [Fact]
    public void DraggingAnEdgeEndOntoAnotherHandleRepointsIt()
    {
        var graph = ThreeNodes(); // a(0,0) b(200,0) c(400,0), edge "e" a->b
        var edge = graph.Edges["e"]!;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

        graph.OnMouseDown(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Equal("c", edge.TargetId);
        Assert.Equal("a", edge.SourceId);
    }

    [Fact]
    public void DroppingOnNothingRevertsTheEdge()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );

        graph.OnMouseDown(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove(700, 500);
        graph.OnMouseUp(MouseButton.Left, 700, 500);

        Assert.Equal("b", edge.TargetId);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void CancellingTheReconnectingEventRevertsTheEdge()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        graph.EdgeReconnecting += (_, e) => e.Cancel = true;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );
        var cHandle = graph.HandlePosition(graph.Nodes["c"]!, graph.Nodes["c"]!.Handles.First(h => h.Kind == HandleKind.Target));

        graph.OnMouseDown(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove((int)cHandle.X, (int)cHandle.Y);
        graph.OnMouseUp(MouseButton.Left, (int)cHandle.X, (int)cHandle.Y);

        Assert.Equal("b", edge.TargetId);
    }

    [Fact]
    public void ANonReconnectableEdgeIsSelectedInsteadOfDetached()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        edge.Reconnectable = false;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );

        graph.OnMouseDown(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);

        Assert.NotEqual(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
    }

    [Fact]
    public void EscapeMidReconnectRevertsTheEdge()
    {
        var graph = ThreeNodes();
        var edge = graph.Edges["e"]!;
        var targetHandle = graph.HandlePosition(
            graph.Nodes["b"]!,
            graph.Nodes["b"]!.Handles.First(h => h.Kind == HandleKind.Target)
        );

        graph.OnMouseDown(MouseButton.Left, (int)targetHandle.X, (int)targetHandle.Y);
        graph.OnMouseMove(600, 400);
        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal("b", edge.TargetId);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }
}
