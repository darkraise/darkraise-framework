namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// HandleKeyForTests drives the keyboard switch directly and so cannot catch a focus-wiring
// regression: a real WM_KEYDOWN only ever reaches NodeGraph through InputRouter.FocusedControl.
// These tests dispatch through a real InputRouter (the InputRouterFocusCaptureTests pattern) to
// prove a mouse press actually lands keyboard focus on the graph, not just its hit-tested target.
[Collection("ThemeManager")]
public class NodeGraphFocusRoutingTests
{
    public NodeGraphFocusRoutingTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, InputRouter Router) Arrange()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        window.Add(graph);
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 80f,
                Height = 40f,
            }
        );

        return (graph, router);
    }

    [Fact]
    public void PressingANode_FocusesTheGraphNotJustTheHost()
    {
        var (graph, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 110, 110); // inside node "a"

        Assert.Same(graph, router.FocusedControl);
    }

    [Fact]
    public void PressingBlankCanvas_FocusesTheGraph()
    {
        var (graph, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 500, 500); // outside every node

        Assert.Same(graph, router.FocusedControl);
    }

    [Fact]
    public void PressingANode_ThenPressingDeleteKey_RemovesIt()
    {
        var (graph, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 110, 110);
        router.HandleMouseUp(MouseButton.Left, 110, 110);
        router.HandleKeyDown(0x2E); // VK_DELETE

        Assert.Empty(graph.Nodes);
    }

    /// <summary>
    /// Keys bubble from the focused control through every ancestor, and a Button consumes neither
    /// Delete nor the arrows. Without the canvas checking that it actually holds focus, pressing
    /// Delete while a button inside a node has focus would delete the node hosting it.
    /// </summary>
    [Fact]
    public void KeysFromAControlInsideANode_DoNotReachTheCanvas()
    {
        var (graph, router) = Arrange();
        graph.RegisterNodeType("with-button", _ => new Button { Text = "Go" });
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                Type = "with-button",
                X = 300f,
                Y = 100f,
                Width = 80f,
                Height = 40f,
            }
        );
        graph.SelectNode(graph.Nodes["b"]!);
        var button = graph.HostFor(graph.Nodes["b"]!)!.Children[0];
        router.SetFocus(button, focusVisible: true);

        router.HandleKeyDown(0x2E); // VK_DELETE
        router.HandleKeyDown(0x27); // VK_RIGHT

        Assert.NotNull(graph.Nodes["b"]);
        Assert.Equal(300f, graph.Nodes["b"]!.X, 3);
    }
}
