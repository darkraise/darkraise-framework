namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphSelectionTests
{
    public NodeGraphSelectionTests() => ThemeManager.Initialize();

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
    public void SelectNode_ReplacesTheSelectionByDefault()
    {
        var graph = ThreeNodes();

        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
        Assert.False(graph.Nodes["a"]!.Selected);
    }

    [Fact]
    public void SelectNode_Additive_AccumulatesAndToggles()
    {
        var graph = ThreeNodes();

        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!, additive: true);
        Assert.Equal(2, graph.SelectedNodes.Count);

        graph.SelectNode(graph.Nodes["a"]!, additive: true);
        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
    }

    [Fact]
    public void CtrlClickOnANode_AddsItToTheSelectionWithoutStartingADrag()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);
        var host = graph.HostFor(graph.Nodes["b"]!)!;

        graph.OnHostPressedForTests(host, MouseButton.Left, 50, 10, control: true);

        Assert.Equal(2, graph.SelectedNodes.Count);
        Assert.True(graph.Nodes["a"]!.Selected);
        Assert.True(graph.Nodes["b"]!.Selected);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void CtrlClickOnASelectedNode_RemovesItFromTheSelection()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!, additive: true);
        var host = graph.HostFor(graph.Nodes["b"]!)!;

        graph.OnHostPressedForTests(host, MouseButton.Left, 50, 10, control: true);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("a", graph.SelectedNodes[0].Id);
        Assert.False(graph.Nodes["b"]!.Selected);
    }

    [Fact]
    public void CtrlClickOnAnEdge_TogglesItsMembership()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["c"]!);

        // Edge e runs straight from (100, 25) to (200, 25) in graph space.
        graph.OnMouseDownForTests(MouseButton.Left, 150, 25, control: true);

        Assert.Single(graph.SelectedEdges);
        Assert.Single(graph.SelectedNodes);

        graph.OnMouseDownForTests(MouseButton.Left, 150, 25, control: true);

        Assert.Empty(graph.SelectedEdges);
        Assert.Single(graph.SelectedNodes);
    }

    [Fact]
    public void UnselectableNodes_AreNeverSelected()
    {
        var graph = ThreeNodes();
        graph.Nodes["a"]!.Selectable = false;

        graph.SelectNode(graph.Nodes["a"]!);

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void SelectEdge_ClearsNodeSelection()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.SelectEdge(graph.Edges["e"]!);

        Assert.Empty(graph.SelectedNodes);
        Assert.Single(graph.SelectedEdges);
    }

    [Fact]
    public void ClearSelection_EmptiesBothSets()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectEdge(graph.Edges["e"]!, additive: true);

        graph.ClearSelection();

        Assert.Empty(graph.SelectedNodes);
        Assert.Empty(graph.SelectedEdges);
    }

    [Fact]
    public void SelectAll_TakesEveryNodeAndEdge()
    {
        var graph = ThreeNodes();

        graph.SelectAll();

        Assert.Equal(3, graph.SelectedNodes.Count);
        Assert.Single(graph.SelectedEdges);
    }

    [Fact]
    public void SelectionChanged_FiresOnceForEachRealChange()
    {
        var graph = ThreeNodes();
        int fired = 0;
        graph.SelectionChanged += (_, _) => fired++;

        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["a"]!);
        graph.ClearSelection();

        Assert.Equal(2, fired);
    }

    [Fact]
    public void PressingBlankCanvas_ClearsTheSelection()
    {
        var graph = ThreeNodes();
        graph.Options.Interaction.CanvasDragMode = CanvasDragMode.Pan;
        graph.SelectNode(graph.Nodes["a"]!);

        graph.OnMouseDownForTests(MouseButton.Left, 700, 500);
        graph.OnMouseUp(MouseButton.Left, 700, 500);

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void PressingAnEdge_SelectsIt()
    {
        var graph = ThreeNodes();

        // The straight edge runs from (100, 25) to (200, 25).
        graph.OnMouseDownForTests(MouseButton.Left, 150, 25);
        graph.OnMouseUp(MouseButton.Left, 150, 25);

        Assert.Single(graph.SelectedEdges);
        Assert.Equal("e", graph.SelectedEdges[0].Id);
    }

    [Fact]
    public void PressingANodeHost_SelectsItsNode()
    {
        var graph = ThreeNodes();
        var host = graph.HostFor(graph.Nodes["b"]!)!;

        host.OnMouseDown(MouseButton.Left, 10, 10);
        host.OnMouseUp(MouseButton.Left, 10, 10);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
    }

    [Fact]
    public void RealHitTesting_ClickOnADefaultNodesBody_ReachesTheHostAndSelectsIt()
    {
        var graph = ThreeNodes();
        var host = graph.HostFor(graph.Nodes["b"]!)!;

        // Node b's screen rectangle is (200, 0)-(300, 50) at the default 1:1 viewport; (250, 25) is
        // its centre, squarely over the built-in label card the "default" template materialises.
        var target = HitTestEngine.HitTest(graph, 250, 25);
        Assert.Same(host, target);

        target!.OnMouseDown(MouseButton.Left, 50, 25);
        target.OnMouseUp(MouseButton.Left, 50, 25);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
    }

    [Fact]
    public void PruningARemovedNode_ClearsItsSelectedFlagSoAReAddDoesNotPaintSelected()
    {
        var graph = ThreeNodes();
        var node = graph.Nodes["a"]!;
        graph.SelectNode(node);

        graph.Nodes.Remove(node);
        // GraphDeletionEventArgs deliberately keeps the removed instance alive for a future undo
        // stack, so re-adding the SAME object is an expected flow, not a contrived edge case.
        graph.Nodes.Add(node);

        Assert.False(node.Selected);
        Assert.Empty(graph.SelectedNodes);
        Assert.Equal(1f, graph.HostFor(node)!.CurrentBoxStyle.BorderWidth);
    }

    [Fact]
    public void SelectAll_DoesNotFireASecondTimeWhenAlreadyComplete()
    {
        var graph = ThreeNodes();
        graph.SelectAll();
        int fired = 0;
        graph.SelectionChanged += (_, _) => fired++;

        graph.SelectAll();

        Assert.Equal(0, fired);
    }

    [Fact]
    public void SelectAll_FiresWhenSelectableMembershipChangesButCountsCoincide()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectEdge(graph.Edges["e"]!, additive: true); // pins the edge count parity so only nodes vary below

        // Selectable is a plain mutable property with no notification back into NodeGraph, so
        // flipping it directly never prunes "a" from the selection. After this, the selectable
        // count (b only = 1) coincidentally equals the current selection count (a only = 1), even
        // though the two are now completely different nodes.
        graph.Nodes["a"]!.Selectable = false;
        graph.Nodes["c"]!.Selectable = false;

        int fired = 0;
        graph.SelectionChanged += (_, _) => fired++;

        graph.SelectAll();

        Assert.Equal(1, fired);
        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
        Assert.Single(graph.SelectedEdges);
    }

    [Fact]
    public void ReplacingASelectedNodeWithAnUnselectableOne_DropsItFromSelection()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        var replacement = new GraphNode
        {
            Id = "a",
            X = 0f,
            Y = 0f,
            Width = 100f,
            Height = 50f,
            Selectable = false,
        };
        graph.Nodes[0] = replacement;

        Assert.False(replacement.Selected);
        Assert.Empty(graph.SelectedNodes);
    }

    /// <summary>
    /// Removing a node cascades through its incident edges, and every one of those removals prunes
    /// the selection on its own. A consumer performed one delete and must be told once.
    /// </summary>
    [Fact]
    public void RemovingANode_RaisesSelectionChangedOnceDespiteTheEdgeCascade()
    {
        var graph = ThreeNodes();

        // Two incident edges, not one: the cascade removes them one at a time and each removal
        // prunes the selection, so a single edge cannot tell a coalesced run from an uncoalesced one.
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e2",
                SourceId = "a",
                TargetId = "c",
                Routing = GraphEdgeRouting.Straight,
            }
        );
        graph.SelectAll();
        int raised = 0;
        graph.SelectionChanged += (_, _) => raised++;

        graph.Nodes.Remove(graph.Nodes["a"]!);

        Assert.Equal(1, raised);
        Assert.Empty(graph.SelectedEdges);
        Assert.DoesNotContain(graph.SelectedNodes, n => n.Id == "a");
    }

    [Fact]
    public void DeleteSelection_RaisesSelectionChangedOnce()
    {
        var graph = ThreeNodes();
        graph.SelectAll();
        int raised = 0;
        graph.SelectionChanged += (_, _) => raised++;

        graph.DeleteSelection();

        Assert.Equal(1, raised);
        Assert.Empty(graph.Nodes);
        Assert.Empty(graph.SelectedNodes);
    }

    /// <summary>
    /// Replacing a node with another carrying the same id rewrites the selection in place, but the
    /// old path did it by hand and never announced it, so a consumer tracking SelectedNodes kept
    /// showing an object that was no longer in the graph. PruneSelection cannot cover for it: the
    /// entry has already been dealt with by the time it runs, so it finds nothing stale to re-raise.
    /// </summary>
    [Fact]
    public void ReplacingASelectedNodeWithAnUnselectableOne_AnnouncesTheChange()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);
        int raised = 0;
        graph.SelectionChanged += (_, _) => raised++;

        graph.Nodes[0] = new GraphNode { Id = "a", Selectable = false };

        Assert.Equal(1, raised);
        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void ReplacingASelectedNodeSameId_CarriesTheSelectionAndAnnouncesIt()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);
        int raised = 0;
        graph.SelectionChanged += (_, _) => raised++;

        var replacement = new GraphNode { Id = "a" };
        graph.Nodes[0] = replacement;

        Assert.Equal(1, raised);
        Assert.Same(replacement, Assert.Single(graph.SelectedNodes));
    }

    /// <summary>
    /// Selecting an object the graph does not hold put it into SelectedNodes painted nowhere,
    /// reachable by no ClearSelection the user can perform and deleted by nothing, until some
    /// unrelated mutation happened to run a prune.
    /// </summary>
    [Fact]
    public void SelectingANodeThatIsNotInTheGraph_DoesNothing()
    {
        var graph = ThreeNodes();

        graph.SelectNode(new GraphNode { Id = "stranger" });

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void SelectingAnEdgeThatIsNotInTheGraph_DoesNothing()
    {
        var graph = ThreeNodes();

        graph.SelectEdge(
            new GraphEdge
            {
                Id = "stranger",
                SourceId = "a",
                TargetId = "b",
            }
        );

        Assert.Empty(graph.SelectedEdges);
    }

    /// <summary>
    /// Spec 1 §7: SelectionChanged is raised once per user-level operation. Each node removal opens
    /// and closes a batch of its own, so clearing a graph whose selected edges hang off different
    /// nodes announced one event per cascade instead of one for the clear.
    /// </summary>
    [Fact]
    public void ClearingTheNodes_RaisesSelectionChangedOnce()
    {
        var graph = ThreeNodes();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "d",
                X = 600f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e1",
                SourceId = "a",
                TargetId = "b",
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e2",
                SourceId = "c",
                TargetId = "d",
            }
        );
        graph.SelectAll();
        int raised = 0;
        graph.SelectionChanged += (_, _) => raised++;

        graph.Nodes.Clear();

        Assert.Equal(1, raised);
        Assert.Empty(graph.SelectedNodes);
        Assert.Empty(graph.SelectedEdges);
    }

    /// <summary>
    /// Locking is meant to freeze the selection as it stands. Panning is deliberately not cancelled
    /// so a locked graph stays navigable, but the click-to-clear armed at press time is a selection
    /// change, and the release consulted no lock — so a lock applied mid-press still cleared.
    /// </summary>
    [Fact]
    public void LockingBetweenPressAndRelease_DoesNotClearTheSelection()
    {
        var graph = ThreeNodes();
        graph.Options.Interaction.CanvasDragMode = CanvasDragMode.Pan;
        graph.SelectNode(graph.Nodes["a"]!);

        graph.OnMouseDownForTests(MouseButton.Left, 700, 500); // blank canvas
        graph.Options.Interaction.Interactive = false;
        graph.OnMouseUp(MouseButton.Left, 700, 500);

        Assert.Single(graph.SelectedNodes);
    }

    [Fact]
    public void LockingBetweenPressAndRelease_CancelsTheMarquee()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.OnMouseDownForTests(MouseButton.Left, 700, 500); // blank canvas: marquee by default
        graph.Options.Interaction.Interactive = false;
        graph.OnMouseUp(MouseButton.Left, 700, 500);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void TheSelectionIsHandedOutReadOnly_AndStaysLive()
    {
        var graph = ThreeNodes();
        var nodes = graph.SelectedNodes;
        var edges = graph.SelectedEdges;

        graph.SelectNode(graph.Nodes["a"]!);

        Assert.True(((ICollection<GraphNode>)nodes).IsReadOnly);
        Assert.True(((ICollection<GraphEdge>)edges).IsReadOnly);
        Assert.Equal(new[] { graph.Nodes["a"]! }, nodes); // the reference taken before the change sees it
    }
}
