namespace Darkraise.Win32UI.Tests;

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

    /// <summary>
    /// Every other hover test drives the UpdateHover seam, which cannot see how a move actually
    /// reaches the canvas. A real move over a node is delivered to that node's host and stops
    /// there, so before the host forwarded them no node could ever report itself hovered in a
    /// live window, however green the seam tests were.
    /// </summary>
    [Fact]
    public void MovingOverANode_HoversItThroughRealRouting()
    {
        var (graph, router) = Arrange();

        router.HandleMouseMove(110, 110); // inside node "a"

        Assert.Same(graph.Nodes["a"], graph.HoveredNode);
    }

    /// <summary>
    /// Leaving a node for something outside the canvas entirely reports the leave to the host, and
    /// the canvas gets no move of its own to recompute from — so without the host passing that on,
    /// the node would stay hovered after the pointer had gone. The sibling button is what makes
    /// this distinguishable from moving onto blank canvas, which the canvas would notice by itself.
    /// </summary>
    [Fact]
    public void MovingOffANodeOntoAControlOutsideTheCanvas_ClearsTheHover()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var graph = new NodeGraph
        {
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        window.Add(graph);
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));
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

        var outside = new Button
        {
            Text = "Elsewhere",
            X = 500,
            Y = 400,
            Width = 100,
            Height = 30,
        };
        window.Add(outside);

        router.HandleMouseMove(110, 110); // inside node "a"
        Assert.Same(graph.Nodes["a"], graph.HoveredNode);

        router.HandleMouseMove(550, 410); // onto the button, outside the canvas

        Assert.Null(graph.HoveredNode);
    }

    /// <summary>
    /// Spec 2 §7.4's central rule: a hover-shown toolbar has to outlive the pointer leaving its
    /// node, or the button is destroyed as the user reaches for it and never sees its mouse-up.
    /// Routing makes the toolbar's own button the hover target, which reports the canvas as left —
    /// so the rule only holds if the canvas can tell that hover moved onto something of its own.
    /// </summary>
    [Fact]
    public void ReachingAHoverToolbarThroughRealRouting_KeepsItAlive()
    {
        var (graph, router) = Arrange();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        router.HandleMouseMove(110, 110);
        var toolbar = graph.ToolbarForTests(node)!;

        router.HandleMouseMove(toolbar.X + 2, toolbar.Y + 2);

        Assert.NotNull(graph.ToolbarForTests(node));
    }

    /// <summary>
    /// The edge counterpart, and the one that exercises the canvas's own leave: an edge is painted
    /// by the canvas rather than hosted, so the canvas itself is the hover target while the pointer
    /// is on the edge, and moving onto the toolbar leaves the canvas rather than a host.
    /// </summary>
    [Fact]
    public void ReachingAHoveredEdgesToolbarThroughRealRouting_KeepsItAlive()
    {
        var (graph, router) = Arrange();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 100f,
                Width = 80f,
                Height = 40f,
            }
        );
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
            Toolbar = [new MenuItem { Text = "Go" }],
        };
        graph.Edges.Add(edge);
        router.HandleMouseMove(240, 120); // on the edge, between the two nodes
        var toolbar = graph.EdgeToolbarForTests(edge)!;

        router.HandleMouseMove(toolbar.X + 2, toolbar.Y + 2);

        Assert.NotNull(graph.EdgeToolbarForTests(edge));
    }

    /// <summary>
    /// The toolbar floats a gap above its node, so a pointer travelling between them crosses a
    /// strip over neither. Moves arrive every couple of pixels at a normal pointer speed, so that
    /// strip is sampled on almost every reach — and resolving it to "nothing hovered" disposed the
    /// toolbar before the pointer arrived. The seam is used deliberately here: the point under
    /// test is what a canvas-local coordinate in the gap resolves to.
    /// </summary>
    [Fact]
    public void AMoveSampledInTheGapBelowAToolbar_KeepsItAlive()
    {
        var (graph, _) = Arrange();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.UpdateHover(110, 110);
        var toolbar = graph.ToolbarForTests(node)!;

        graph.UpdateHover(toolbar.X + 2, toolbar.Y + toolbar.Height + 2);

        Assert.NotNull(graph.ToolbarForTests(node));
    }

    /// <summary>
    /// Hover resolved through the model list while painting and hit-testing both use the child
    /// list, and hosts are appended as they are materialised — so a node inserted at the front of
    /// the model painted on top while hover still reported whatever the model happened to visit
    /// first. Hovering one node and clicking another at the same pixel is the visible result.
    /// </summary>
    [Fact]
    public void AfterAnInsert_HoverAndPressAgreeOnTheTopmostNode()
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
                Width = 100f,
                Height = 60f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 110f,
                Y = 110f,
                Width = 100f,
                Height = 60f,
            }
        );
        graph.Nodes.Insert(
            0,
            new GraphNode
            {
                Id = "c",
                X = 120f,
                Y = 115f,
                Width = 100f,
                Height = 60f,
            }
        );

        graph.UpdateHover(150, 130); // inside all three
        var hovered = graph.HoveredNode;

        router.HandleMouseDown(MouseButton.Left, 150, 130);

        Assert.NotNull(hovered);
        Assert.Same(Assert.Single(graph.SelectedNodes), hovered);
    }

    /// <summary>
    /// The canvas reports the gesture rather than acting on it: what "open" means differs between a
    /// graph editor, an inspector and a drill-down, so the control has no business choosing.
    /// </summary>
    [Fact]
    public void DoubleClickingANode_RaisesNodeActivated()
    {
        var (graph, router) = Arrange();
        GraphNode? activated = null;
        graph.NodeActivated += (_, e) => activated = e.Node;

        router.HandleMouseDoubleClick(MouseButton.Left, 110, 110); // inside node "a"

        Assert.Same(graph.Nodes["a"], activated);
    }

    /// <summary>
    /// The position is reported in GRAPH space so a consumer placing a node where the user asked
    /// does not have to undo the viewport transform — and stays correct at any pan or zoom, which a
    /// screen-space report would not be. The viewport here is deliberately not the identity.
    /// </summary>
    [Fact]
    public void RightPressingBlankCanvas_ReportsTheGraphSpacePoint()
    {
        var (graph, _) = Arrange();
        graph.SetViewport(new GraphViewport(100f, 50f, 2f));
        GraphContextEventArgs? context = null;
        graph.ContextRequested += (_, e) => context = e;

        // Screen (600, 450) is graph (250, 200) under this viewport, and well clear of node "a",
        // which spans graph (100, 100) to (180, 140).
        // Spec 3 moved the menu from press to release-without-movement, so a right drag can pan.
        graph.OnMouseDownForTests(MouseButton.Right, 600, 450);
        Assert.Null(context);
        graph.OnMouseUpForTests(MouseButton.Right, 600, 450);

        Assert.NotNull(context);
        Assert.Equal(250f, context!.Position.X, 3);
        Assert.Equal(200f, context.Position.Y, 3);
        Assert.Null(context.Node);
        Assert.Null(context.Edge);
    }

    [Fact]
    public void RightPressingANode_ReportsThatNode()
    {
        var (graph, _) = Arrange();
        var node = graph.Nodes["a"]!;
        var host = graph.HostFor(node)!;
        GraphContextEventArgs? context = null;
        graph.ContextRequested += (_, e) => context = e;

        graph.OnHostPressedForTests(host, MouseButton.Right, 10, 10);
        Assert.Null(context);
        graph.OnMouseUpForTests(MouseButton.Right, host.X + 10, host.Y + 10);

        Assert.NotNull(context);
        Assert.Same(node, context!.Node);
    }

    /// <summary>A context request is not a selection gesture: it must not clear what is selected.
    /// The press arms a pan (a right drag pans since Spec 3); the click leaves no gesture behind.</summary>
    [Fact]
    public void RightClick_LeavesNoGestureAndKeepsTheSelection()
    {
        var (graph, _) = Arrange();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.OnMouseDownForTests(MouseButton.Right, 600, 500);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseUp(MouseButton.Right, 600, 500);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    /// <summary>
    /// A node's content covers the host that selects and drags it, and the router delivers a press
    /// to the deepest target with no bubbling — so content that claims the point swallows it and the
    /// node becomes ungrabbable except on whatever sliver of border the content leaves. Marking the
    /// non-interactive parts hit-test-invisible is what lets the press through, and it is why the
    /// framework's own default template does that to its label. This pins the contract every custom
    /// node template depends on.
    /// </summary>
    [Fact]
    public void PressingHitTestInvisibleNodeContent_ReachesTheHostAndSelectsTheNode()
    {
        var (graph, router) = Arrange();
        graph.RegisterNodeType("card", _ => new Label { Text = "Body", IsHitTestVisible = false });
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "c",
                Type = "card",
                X = 300f,
                Y = 100f,
                Width = 120f,
                Height = 60f,
            }
        );

        router.HandleMouseDown(MouseButton.Left, 340, 130); // over the content, not the border

        Assert.Same(graph.Nodes["c"], Assert.Single(graph.SelectedNodes));
    }

    /// <summary>The other half of the same contract, so the trap is documented rather than
    /// rediscovered: content that does claim the point keeps it, and the node is not selected.</summary>
    [Fact]
    public void PressingHitTestVisibleNodeContent_DoesNotReachTheHost()
    {
        var (graph, router) = Arrange();
        graph.RegisterNodeType("solid", _ => new Label { Text = "Body" });
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "s",
                Type = "solid",
                X = 300f,
                Y = 100f,
                Width = 120f,
                Height = 60f,
            }
        );

        router.HandleMouseDown(MouseButton.Left, 340, 130);

        Assert.Empty(graph.SelectedNodes);
    }
}
