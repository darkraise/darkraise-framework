namespace Darkraise.Tests.Win32UI;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphToolbarTests
{
    public NodeGraphToolbarTests() => ThemeManager.Initialize();

    private static void Click(Button button) => button.Command!.Execute(button.CommandParameter);

    private static NodeGraph TwoNodes()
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

    // Copied from NodeGraphEdgeRenderingTests.TwoConnectedNodes: the edge toolbar tests need
    // connected nodes with a routable edge, which TwoNodes() above does not provide.
    private static NodeGraph TwoConnectedNodes()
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
                X = 300f,
                Y = 200f,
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
            }
        );
        return graph;
    }

    [Fact]
    public void SelectingANodeWithAToolbarMaterialisesIt()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];

        graph.SelectNode(node);

        Assert.NotNull(graph.ToolbarForTests(node));
    }

    [Fact]
    public void DeselectingTearsTheToolbarDown()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.SelectNode(node);

        graph.ClearSelection();

        Assert.Null(graph.ToolbarForTests(node));
    }

    /// <summary>
    /// The trap: tearing down when the pointer leaves the node would destroy the toolbar as the user
    /// reaches for it, and the button would never see its mouse-up. Hovering the toolbar itself keeps
    /// it alive.
    /// </summary>
    [Fact]
    public void HoveringTheToolbarKeepsItAliveAfterLeavingTheNode()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.UpdateHover(140, 120); // over the node
        var toolbar = graph.ToolbarForTests(node)!;

        graph.UpdateHover(toolbar.X + 2, toolbar.Y + 2);

        Assert.NotNull(graph.ToolbarForTests(node));
    }

    /// <summary>
    /// Spec 7.4: an unselected object shows a toolbar only while hovered. The pointer leaving the
    /// canvas ends the hover, so the toolbar must go with it — and it has to be ClearHover that
    /// tears it down, because re-entering over blank canvas goes all-null to all-null, which
    /// UpdateHover reads as "no change" and never syncs.
    /// </summary>
    [Fact]
    public void LeavingTheCanvasTearsDownAHoverOnlyNodeToolbar()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.UpdateHover(140, 120); // over the node
        Assert.NotNull(graph.ToolbarForTests(node));

        graph.OnMouseLeave();

        Assert.Null(graph.ToolbarForTests(node));
    }

    [Fact]
    public void LeavingTheCanvasTearsDownAHoverOnlyEdgeToolbar()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Toolbar = [new MenuItem { Text = "Cut" }];
        var pointOnPath = graph.PolylineFor(edge)[graph.PolylineFor(edge).Count / 2];
        var screen = graph.GraphToScreen(pointOnPath.X, pointOnPath.Y);
        graph.UpdateHover((int)screen.X, (int)screen.Y);
        Assert.NotNull(graph.EdgeToolbarForTests(edge));

        graph.OnMouseLeave();

        Assert.Null(graph.EdgeToolbarForTests(edge));
    }

    /// <summary>A selected object's toolbar is not hover-owned, so leaving the canvas must not
    /// take it down — the teardown above must key on hover, not fire indiscriminately.</summary>
    [Fact]
    public void LeavingTheCanvasKeepsASelectedNodesToolbar()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.SelectNode(node);
        graph.UpdateHover(140, 120);

        graph.OnMouseLeave();

        Assert.NotNull(graph.ToolbarForTests(node));
    }

    [Fact]
    public void ASelectedNodeKeepsItsToolbarRegardlessOfHover()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.SelectNode(node);

        graph.UpdateHover(700, 500); // blank canvas

        Assert.NotNull(graph.ToolbarForTests(node));
    }

    /// <summary>
    /// Spec 4: object-anchored chrome tracks its object through pan and zoom. Nothing else in the
    /// graph re-runs the toolbar sync during a pan — UpdateHover short-circuits when the pointer is
    /// over the same thing before and after — so without a re-anchor from SetViewport the toolbar
    /// detaches and stays at stale canvas pixels for the rest of the session.
    /// </summary>
    [Fact]
    public void PanningTheViewportCarriesALiveNodeToolbarWithIt()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.SelectNode(node);
        var toolbar = graph.ToolbarForTests(node)!;
        int x = toolbar.X;
        int y = toolbar.Y;

        graph.SetViewport(new GraphViewport(40f, 25f, 1f));

        Assert.Equal(x + 40, toolbar.X);
        Assert.Equal(y + 25, toolbar.Y);
    }

    [Fact]
    public void MovingANodeCarriesItsLiveToolbarWithIt()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.SelectNode(node);
        var toolbar = graph.ToolbarForTests(node)!;
        int x = toolbar.X;
        int y = toolbar.Y;

        node.SetPosition(node.X + 60f, node.Y + 30f);

        Assert.Equal(x + 60, toolbar.X);
        Assert.Equal(y + 30, toolbar.Y);
    }

    /// <summary>
    /// The edge toolbar sits at the label anchor, which lives in graph space — so a pan moves it
    /// by exactly the pan delta, and a node move re-routes the path under it. Asserting against a
    /// freshly resolved anchor rather than a hardcoded delta covers both.
    /// </summary>
    [Fact]
    public void PanningTheViewportCarriesALiveEdgeToolbarWithIt()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Toolbar = [new MenuItem { Text = "Cut" }];
        graph.SelectEdge(edge);
        var toolbar = graph.EdgeToolbarForTests(edge)!;
        int x = toolbar.X;

        graph.SetViewport(new GraphViewport(40f, 25f, 1f));

        Assert.Equal(x + 40, toolbar.X);
        var anchor = graph.GraphToScreen(graph.PathFor(edge)!.LabelAnchor.X, graph.PathFor(edge)!.LabelAnchor.Y);
        Assert.Equal((int)MathF.Round(anchor.X) - toolbar.Width / 2, toolbar.X);
    }

    [Fact]
    public void MovingAnEndpointNodeReanchorsTheEdgeToolbarOnTheReroutedPath()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Toolbar = [new MenuItem { Text = "Cut" }];
        graph.SelectEdge(edge);
        var toolbar = graph.EdgeToolbarForTests(edge)!;
        int x = toolbar.X;

        graph.Nodes["b"]!.SetPosition(500f, 200f);

        var anchor = graph.GraphToScreen(graph.PathFor(edge)!.LabelAnchor.X, graph.PathFor(edge)!.LabelAnchor.Y);
        Assert.NotEqual(x, toolbar.X);
        Assert.Equal((int)MathF.Round(anchor.X) - toolbar.Width / 2, toolbar.X);
    }

    [Fact]
    public void SelectingAnEdgeWithAToolbarMaterialisesItAtTheLabelAnchor()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Toolbar = [new MenuItem { Text = "Cut" }];

        graph.SelectEdge(edge);

        var toolbar = graph.EdgeToolbarForTests(edge);
        Assert.NotNull(toolbar);
        var anchor = graph.GraphToScreen(graph.PathFor(edge)!.LabelAnchor.X, graph.PathFor(edge)!.LabelAnchor.Y);
        Assert.Equal((int)MathF.Round(anchor.X) - toolbar!.Width / 2, toolbar.X);
    }

    [Fact]
    public void DeselectingTheEdgeTearsItsToolbarDown()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Toolbar = [new MenuItem { Text = "Cut" }];
        graph.SelectEdge(edge);

        graph.ClearSelection();

        Assert.Null(graph.EdgeToolbarForTests(edge));
    }

    /// <summary>A dangling edge — endpoint that never resolves — has no anchor, so PathFor returns
    /// null. SyncEdgeToolbars must not throw trying to dereference it, and must never materialise
    /// a toolbar with nowhere to sit.</summary>
    [Fact]
    public void ADanglingEdgeWithAToolbarNeverMaterialisesOne()
    {
        var graph = TwoConnectedNodes();
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "dangling",
                SourceId = "a",
                TargetId = "nope",
            }
        );
        var edge = graph.Edges["dangling"]!;
        edge.Toolbar = [new MenuItem { Text = "Cut" }];

        var exception = Record.Exception(() => graph.SelectEdge(edge));

        Assert.Null(exception);
        Assert.Null(graph.EdgeToolbarForTests(edge));
    }

    /// <summary>
    /// Same trap as HoveringTheToolbarKeepsItAliveAfterLeavingTheNode: tearing down the moment the
    /// pointer leaves the edge would destroy the toolbar as the user reaches for it. The toolbar's
    /// centre — not an arbitrary "+2" offset — is used for the second hover, because an unmeasured
    /// (0x0) toolbar is a degenerate rectangle that OverlayChildAt can never contain: any offset would
    /// vacuously "miss" it and this test would pass for the wrong reason. Asserting nonzero size
    /// first is the direct check that the measure step ran at all.
    /// </summary>
    [Fact]
    public void HoveringTheEdgeToolbarKeepsItAliveAfterLeavingTheEdge()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Toolbar = [new MenuItem { Text = "Cut" }];
        var pointOnPath = graph.PolylineFor(edge)[graph.PolylineFor(edge).Count / 2];
        var screen = graph.GraphToScreen(pointOnPath.X, pointOnPath.Y);
        graph.UpdateHover((int)screen.X, (int)screen.Y);
        var toolbar = graph.EdgeToolbarForTests(edge)!;
        Assert.True(toolbar.Width > 0 && toolbar.Height > 0);

        graph.UpdateHover(toolbar.X + toolbar.Width / 2, toolbar.Y + toolbar.Height / 2);

        Assert.NotNull(graph.EdgeToolbarForTests(edge));
    }

    /// <summary>
    /// Edges are removed by cascade whenever an incident node goes — unlike a node's own removal,
    /// nothing here selects or hovers the edge again to trigger SyncEdgeToolbars, so the toolbar
    /// would otherwise survive as a permanent orphan in the overlay. PruneOrphanedEdgeToolbars must
    /// catch it the next time anything actually changes the hover state. The follow-up hover has to
    /// land on a still-live node ("a"), not blank canvas: PruneHover already nulls _hoveredEdge as
    /// part of the cascade, so a blank-canvas hover would resolve to the same all-null state and
    /// never register as a change, never invoking SyncEdgeToolbars at all — that would make this
    /// test pass without ever exercising the prune.
    /// </summary>
    [Fact]
    public void DeletingANodeCascadesTheEdgeAwayAndPrunesItsOrphanedToolbar()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Toolbar = [new MenuItem { Text = "Cut" }];
        var pointOnPath = graph.PolylineFor(edge)[graph.PolylineFor(edge).Count / 2];
        var screen = graph.GraphToScreen(pointOnPath.X, pointOnPath.Y);
        graph.UpdateHover((int)screen.X, (int)screen.Y);
        Assert.NotNull(graph.EdgeToolbarForTests(edge));

        var exception = Record.Exception(() => graph.Nodes.Remove(graph.Nodes["b"]!));
        var overNodeA = graph.GraphToScreen(50f, 25f); // centre of node "a", which survives the cascade
        graph.UpdateHover((int)overNodeA.X, (int)overNodeA.Y);

        Assert.Null(exception);
        Assert.Null(graph.EdgeToolbarForTests(edge));
    }

    [Fact]
    public void EachItemBecomesAButtonCarryingTheGraphObjectAsItsParameter()
    {
        var node = new GraphNode { Id = "a" };
        GraphNode? received = null;
        var items = new MenuItem[]
        {
            new() { Text = "Go", Command = new RelayCommand<GraphNode>(n => received = n) },
        };

        var toolbar = new GraphObjectToolbar(items, node);
        var button = Assert.IsType<Button>(Assert.Single(toolbar.Children));
        Click(button);

        Assert.Same(node, received);
    }

    [Fact]
    public void SeparatorsBecomeDividers()
    {
        var items = new MenuItem[]
        {
            new() { Text = "A" },
            MenuItem.Separator(),
            new() { Text = "B" },
        };

        var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

        Assert.Equal(3, toolbar.Children.Count);
        Assert.IsType<Divider>(toolbar.Children[1]);
    }

    [Fact]
    public void DestructiveItemsGetTheDestructiveButtonVariant()
    {
        var items = new MenuItem[]
        {
            new() { Text = "Delete", Variant = SemanticVariant.Destructive },
        };

        var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

        Assert.Equal(ButtonVariant.Destructive, ((Button)toolbar.Children[0]).Variant);
    }

    [Fact]
    public void DisabledItemsProduceDisabledButtons()
    {
        var items = new MenuItem[]
        {
            new() { Text = "Nope", IsEnabled = false },
        };

        var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

        Assert.False(((Button)toolbar.Children[0]).Enabled);
    }

    /// <summary>
    /// SemanticVariant.Success has no ButtonVariant equivalent — a future editor might "helpfully"
    /// invent one, but the mapping deliberately falls back to Ghost rather than borrowing a colour
    /// (e.g. Primary) that means something else on a button.
    /// </summary>
    [Fact]
    public void SuccessItemsFallBackToGhostButtonVariant()
    {
        var items = new MenuItem[]
        {
            new() { Text = "Done", Variant = SemanticVariant.Success },
        };

        var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

        Assert.Equal(ButtonVariant.Ghost, ((Button)toolbar.Children[0]).Variant);
    }

    /// <summary>
    /// A child-bearing item's own Command is typically null (spec 7.4: it opens its Children in a
    /// ContextMenu instead of acting itself), so the button must not be built from item.Command
    /// directly — otherwise a submenu-parent item becomes an inert button with no way to reach its
    /// children.
    /// </summary>
    [Fact]
    public void ChildBearingItemsProduceANonInertButton()
    {
        var parent = new MenuItem { Text = "Parent" };
        parent.Children.Add(new MenuItem { Text = "Child" });
        var items = new MenuItem[] { parent };

        var toolbar = new GraphObjectToolbar(items, new GraphNode { Id = "a" });

        Assert.NotNull(((Button)toolbar.Children[0]).Command);
    }

    /// <summary>
    /// The invariant that matters most: the children living on a shared MenuItem[] must never be
    /// mutated to carry a per-node CommandParameter, or one node's identity leaks into every other
    /// node's menu. Exercising the same shared children through two different toolbars (two
    /// different graph objects) and asserting the originals are still untouched afterward is what
    /// actually proves the array stays shared-safe, not just that invoking it once doesn't throw.
    /// </summary>
    [Fact]
    public void ExecutingAChildMenuButtonDoesNotMutateTheSharedChildren()
    {
        var child = new MenuItem { Text = "Child", Command = new RelayCommand<GraphNode>(_ => { }) };
        var parent = new MenuItem { Text = "Parent" };
        parent.Children.Add(child);
        var items = new MenuItem[] { parent };

        var toolbarA = new GraphObjectToolbar(items, new GraphNode { Id = "a" });
        var exceptionA = Record.Exception(() => Click((Button)toolbarA.Children[0]));

        var toolbarB = new GraphObjectToolbar(items, new GraphNode { Id = "b" });
        var exceptionB = Record.Exception(() => Click((Button)toolbarB.Children[0]));

        Assert.Null(exceptionA);
        Assert.Null(exceptionB);
        Assert.Null(child.CommandParameter);
    }

    /// <summary>Regression guard: an item with no Children must still take the plain path — its own
    /// Command and the shared graph object as CommandParameter — exactly as before this fix.</summary>
    [Fact]
    public void ItemsWithoutChildrenStillGetTheSharedCommandAndParameter()
    {
        var command = new RelayCommand<GraphNode>(_ => { });
        var items = new MenuItem[]
        {
            new() { Text = "Solo", Command = command },
        };
        var node = new GraphNode { Id = "a" };

        var toolbar = new GraphObjectToolbar(items, node);
        var button = (Button)toolbar.Children[0];

        Assert.Same(command, button.Command);
        Assert.Same(node, button.CommandParameter);
    }

    /// <summary>
    /// A toolbar captures its object at construction but is stored under that object's id, so a
    /// same-id replacement kept the old toolbar looking correct while every command still carried
    /// the detached node — a Delete button whose Nodes.Remove is a silent no-op, because the
    /// collection compares by reference and the object it holds is gone.
    /// </summary>
    [Fact]
    public void ReplacingANodeSameId_RebuildsItsToolbarAgainstTheNewInstance()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.SelectNode(node);
        var before = graph.ToolbarForTests(node)!;

        var replacement = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Width = 100f,
            Height = 60f,
            Toolbar = [new MenuItem { Text = "Go" }],
        };
        graph.Nodes[0] = replacement;

        var after = graph.ToolbarForTests(replacement)!;
        Assert.NotSame(before, after);
        Assert.Same(replacement, ((Button)after.Children[0]).CommandParameter);
    }

    /// <summary>
    /// A hover-only toolbar for an object that is then removed from code used to hang around as a
    /// ghost: pruning the hover cleared the fields without syncing, after which ClearHover
    /// early-returned on already-null hover, a move over blank canvas resolved all-null to all-null
    /// and reported no change, and re-anchoring skipped ids that no longer resolve — so the toolbar
    /// stayed on screen, at a stale position, for an object that no longer existed.
    /// </summary>
    [Fact]
    public void RemovingAHoveredUnselectedNode_TearsDownItsToolbar()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Toolbar = [new MenuItem { Text = "Go" }];
        graph.UpdateHover(140, 120); // over the node, which is not selected
        Assert.NotNull(graph.ToolbarForTests(node));

        graph.Nodes.Remove(node);

        Assert.Null(graph.ToolbarForTests(node));
    }
}
