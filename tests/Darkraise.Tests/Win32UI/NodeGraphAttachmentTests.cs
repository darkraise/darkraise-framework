namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphAttachmentTests
{
    public NodeGraphAttachmentTests() => ThemeManager.Initialize();

    internal static NodeGraph Graph(params string[] ids)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        float x = 0f;
        foreach (string id in ids)
        {
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = id,
                    X = x,
                    Y = 0f,
                    Width = 80f,
                    Height = 40f,
                }
            );
            x += 120f;
        }

        return graph;
    }

    [Fact]
    public void AttachingResolvesTheParentAndTheChildren()
    {
        var graph = Graph("root", "child", "other");
        graph.Nodes["child"]!.ParentId = "root";

        Assert.Same(graph.Nodes["root"], graph.ParentOf(graph.Nodes["child"]!));
        Assert.Equal(["child"], graph.ChildrenOf(graph.Nodes["root"]!).Select(n => n.Id));
        Assert.Empty(graph.ChildrenOf(graph.Nodes["other"]!));
    }

    [Fact]
    public void DescendantsReachThroughEveryLevel()
    {
        var graph = Graph("root", "child", "grandchild", "loose");
        graph.Nodes["child"]!.ParentId = "root";
        graph.Nodes["grandchild"]!.ParentId = "child";

        var descendants = graph.DescendantsOf(graph.Nodes["root"]!).Select(n => n.Id).ToArray();

        Assert.Equal(2, descendants.Length);
        Assert.Contains("child", descendants);
        Assert.Contains("grandchild", descendants);
    }

    [Fact]
    public void ANodeCannotBeItsOwnParent()
    {
        var graph = Graph("root");

        Assert.Throws<InvalidOperationException>(() => graph.Nodes["root"]!.ParentId = "root");
    }

    [Fact]
    public void AnAttachmentThatWouldCloseALoopIsRefused()
    {
        var graph = Graph("a", "b", "c");
        graph.Nodes["b"]!.ParentId = "a";
        graph.Nodes["c"]!.ParentId = "b";

        Assert.Throws<InvalidOperationException>(() => graph.Nodes["a"]!.ParentId = "c");
        Assert.Null(graph.Nodes["a"]!.ParentId);
    }

    /// <summary>
    /// Removing a parent leaves the child in place reading as unattached, WITHOUT clearing its
    /// parent id. Undoing the removal re-adds the parent and the attachment comes back on its own;
    /// clearing the id would make that undo silently lossy.
    /// </summary>
    [Fact]
    public void RemovingAParentLeavesADanglingIdThatResolvesToNothing()
    {
        var graph = Graph("root", "child");
        var child = graph.Nodes["child"]!;
        child.ParentId = "root";

        graph.Nodes.Remove(graph.Nodes["root"]!);

        Assert.Equal("root", child.ParentId);
        Assert.Null(graph.ParentOf(child));
        Assert.Empty(graph.DescendantsOf(child));

        graph.Nodes.Add(
            new GraphNode
            {
                Id = "root",
                Width = 80f,
                Height = 40f,
            }
        );

        Assert.Same(graph.Nodes["root"], graph.ParentOf(child));
    }

    /// <summary>
    /// The event has to carry the PREVIOUS parent id: by the time a handler runs the node already
    /// holds the new value, so an event carrying only the node announces the change without saying
    /// what to restore — which is the one thing a command stack needs from it.
    /// </summary>
    [Fact]
    public void AttachingAnnouncesTheChangeAndWhatItReplaced()
    {
        var graph = Graph("root", "child");
        List<GraphNodeAttachmentChangedEventArgs> changed = [];
        graph.NodeAttachmentChanged += (_, e) => changed.Add(e);

        graph.Nodes["child"]!.ParentId = "root";
        graph.Nodes["child"]!.ParentId = "root";
        graph.Nodes["child"]!.ParentId = null;

        Assert.Equal(2, changed.Count);
        Assert.Equal("child", changed[0].Node.Id);
        Assert.Null(changed[0].PreviousParentId);
        Assert.Equal("root", changed[0].CurrentParentId);
        Assert.Equal("root", changed[1].PreviousParentId);
        Assert.Null(changed[1].CurrentParentId);
    }

    /// <summary>
    /// A detached node has no graph to check against, so the cycle guard cannot run — this is the
    /// path a document load takes, where a parent legitimately arrives after its child.
    /// </summary>
    [Fact]
    public void ADetachedNodeAcceptsAParentIdWithoutValidation()
    {
        var node = new GraphNode { Id = "child", ParentId = "not-in-any-graph" };

        Assert.Equal("not-in-any-graph", node.ParentId);
    }

    private const int VkRight = 0x27;

    /// <summary>
    /// The cascade runs on every position write, and a drag writes one per mouse move per node. A
    /// full node-list scan per descendant found makes that quadratic in the wide-and-shallow shape
    /// the corpus actually has, which is what the scale measurement caught.
    /// </summary>
    [Fact]
    public void DescendantsAreFoundWithoutRescanningEveryNode()
    {
        var graph = Graph();
        for (int i = 0; i < 400; i++)
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = $"n{i}",
                    Width = 10f,
                    Height = 10f,
                }
            );
        for (int i = 1; i < 200; i++)
            graph.Nodes[$"n{i}"]!.ParentId = "n0";

        var root = graph.Nodes["n0"]!;
        Assert.Equal(199, graph.DescendantsOf(root).Count);

        int before = graph.NodeScansForTests;
        graph.DescendantsOf(root);
        int scanned = graph.NodeScansForTests - before;

        // The index makes this proportional to the subtree, not to the graph. The old
        // implementation scanned 400 nodes per node found: 200 * 400 = 80,000.
        Assert.True(scanned <= 400, $"descendant lookup touched {scanned} nodes for a 199-node subtree");
    }

    /// <summary>
    /// Removing a parent and adding it back is what undoing a deletion does, and the children never
    /// left — their parent ids still name it. An index that dropped the parent's child list on
    /// removal would bring it back childless: ChildrenOf would report none, and a drag would leave
    /// them behind. Neither failure raises anything, and the existing dangling-id test does not
    /// catch it because it asserts through ParentOf, which is an id lookup rather than the index.
    /// </summary>
    [Fact]
    public void ReAddingARemovedParentRestoresItsChildren()
    {
        var graph = Graph("root", "child");
        graph.Nodes["child"]!.ParentId = "root";

        graph.Nodes.Remove(graph.Nodes["root"]!);
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "root",
                Width = 80f,
                Height = 40f,
            }
        );

        var restored = graph.Nodes["root"]!;
        Assert.Equal(["child"], graph.ChildrenOf(restored).Select(n => n.Id));
        Assert.Equal(["child"], graph.DescendantsOf(restored).Select(n => n.Id));

        // And the cascade has to follow, or a drag of the restored parent strands its children.
        restored.SetPosition(100f, 0f);
        Assert.Equal(220f, graph.Nodes["child"]!.X, 3);
    }

    /// <summary>
    /// A same-id replacement keeps every relationship, by the collection's own contract — identity
    /// in this model is the id string. The children list is keyed by that id, so it must survive.
    /// </summary>
    [Fact]
    public void ReplacingAParentWithTheSameIdKeepsItsChildren()
    {
        var graph = Graph("root", "child");
        graph.Nodes["child"]!.ParentId = "root";

        graph.Nodes[0] = new GraphNode
        {
            Id = "root",
            Width = 80f,
            Height = 40f,
        };

        Assert.Equal(["child"], graph.ChildrenOf(graph.Nodes["root"]!).Select(n => n.Id));
    }

    /// <summary>
    /// The incident-edge index decides which cached geometry a move evicts. Too few and an edge
    /// renders from a stale path — drawn to where its node used to be, with nothing to say so; the
    /// failure is silent and visual, which no timing test would catch.
    /// </summary>
    [Fact]
    public void MovingANodeInvalidatesEveryEdgeTouchingIt()
    {
        var graph = Graph("a", "b", "c");
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "ab",
                SourceId = "a",
                TargetId = "b",
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "bc",
                SourceId = "b",
                TargetId = "c",
            }
        );

        // Route everything once so there is cached geometry to evict.
        graph.PolylineFor(graph.Edges["ab"]!);
        graph.PolylineFor(graph.Edges["bc"]!);
        int routed = graph.EdgeGeometryRebuildCountForTests;

        graph.Nodes["b"]!.SetPosition(500f, 500f);
        graph.PolylineFor(graph.Edges["ab"]!);
        graph.PolylineFor(graph.Edges["bc"]!);

        // Both edges touch b, so both had to be re-routed.
        Assert.Equal(routed + 2, graph.EdgeGeometryRebuildCountForTests);
    }

    /// <summary>
    /// Reconnection repoints an endpoint in place, which neither the add nor the remove path sees.
    /// An index that missed it would keep evicting the old node's geometry and stop evicting the
    /// new one's — stale exactly where the user just edited.
    /// </summary>
    [Fact]
    public void ReconnectingAnEdgeMovesItInTheIndex()
    {
        var graph = Graph("a", "b", "c");
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
        };
        graph.Edges.Add(edge);
        graph.PolylineFor(edge);

        edge.TargetId = "c";
        graph.PolylineFor(edge);
        int routed = graph.EdgeGeometryRebuildCountForTests;

        // b no longer touches the edge, so moving it must evict nothing.
        graph.Nodes["b"]!.SetPosition(700f, 700f);
        graph.PolylineFor(edge);
        Assert.Equal(routed, graph.EdgeGeometryRebuildCountForTests);

        // c does, so moving it must.
        graph.Nodes["c"]!.SetPosition(800f, 800f);
        graph.PolylineFor(edge);
        Assert.Equal(routed + 1, graph.EdgeGeometryRebuildCountForTests);
    }

    [Fact]
    public void ReparentingIsReflectedImmediately()
    {
        var graph = Graph("a", "b", "c");
        graph.Nodes["b"]!.ParentId = "a";
        Assert.Equal(["b"], graph.ChildrenOf(graph.Nodes["a"]!).Select(n => n.Id));

        graph.Nodes["b"]!.ParentId = "c";
        Assert.Empty(graph.ChildrenOf(graph.Nodes["a"]!));
        Assert.Equal(["b"], graph.ChildrenOf(graph.Nodes["c"]!).Select(n => n.Id));

        graph.Nodes.Remove(graph.Nodes["b"]!);
        Assert.Empty(graph.ChildrenOf(graph.Nodes["c"]!));
    }

    [Fact]
    public void MovingAParentMovesEveryDescendantByTheSameDelta()
    {
        var graph = Graph("root", "child", "grandchild");
        graph.Nodes["child"]!.ParentId = "root";
        graph.Nodes["grandchild"]!.ParentId = "child";

        graph.Nodes["root"]!.SetPosition(50f, 30f);

        Assert.Equal(170f, graph.Nodes["child"]!.X, 3);
        Assert.Equal(30f, graph.Nodes["child"]!.Y, 3);
        Assert.Equal(290f, graph.Nodes["grandchild"]!.X, 3);
        Assert.Equal(30f, graph.Nodes["grandchild"]!.Y, 3);
    }

    [Fact]
    public void MovingAChildLeavesItsParentWhereItWas()
    {
        var graph = Graph("root", "child");
        graph.Nodes["child"]!.ParentId = "root";

        graph.Nodes["child"]!.SetPosition(500f, 500f);

        Assert.Equal(0f, graph.Nodes["root"]!.X, 3);
        Assert.Equal(0f, graph.Nodes["root"]!.Y, 3);
    }

    [Fact]
    public void LocalPositionIsMeasuredFromTheParent()
    {
        var graph = Graph("root", "child");
        graph.Nodes["root"]!.SetPosition(100f, 100f);
        graph.Nodes["child"]!.ParentId = "root";
        graph.Nodes["child"]!.SetPosition(140f, 160f);

        Assert.Equal(40f, graph.Nodes["child"]!.LocalX, 3);
        Assert.Equal(60f, graph.Nodes["child"]!.LocalY, 3);

        graph.Nodes["child"]!.LocalX = 10f;
        graph.Nodes["child"]!.LocalY = 20f;

        Assert.Equal(110f, graph.Nodes["child"]!.X, 3);
        Assert.Equal(120f, graph.Nodes["child"]!.Y, 3);
    }

    [Fact]
    public void LocalPositionOfAnUnattachedNodeIsItsWorldPosition()
    {
        var graph = Graph("loose");
        graph.Nodes["loose"]!.SetPosition(70f, 90f);

        Assert.Equal(70f, graph.Nodes["loose"]!.LocalX, 3);
        Assert.Equal(90f, graph.Nodes["loose"]!.LocalY, 3);
    }

    /// <summary>
    /// A child selected together with its parent is moved by the parent's cascade. Left in the drag
    /// list as well it would take the delta twice and race ahead of the parent by exactly the drag
    /// distance — a bug that only appears when the user happens to select both.
    /// </summary>
    [Fact]
    public void DraggingAParentWithTheChildSelectedMovesTheChildOnce()
    {
        var graph = Graph("root", "child");
        graph.Nodes["child"]!.ParentId = "root";
        graph.SelectNode(graph.Nodes["root"]!);
        graph.SelectNode(graph.Nodes["child"]!, additive: true);

        graph.BeginNodeDragForTests(graph.Nodes["root"]!, 10, 10);
        graph.OnMouseMove(60, 40);
        graph.OnMouseUp(MouseButton.Left, 60, 40);

        Assert.Equal(50f, graph.Nodes["root"]!.X, 3);
        Assert.Equal(170f, graph.Nodes["child"]!.X, 3);
        Assert.Equal(30f, graph.Nodes["child"]!.Y, 3);
    }

    [Fact]
    public void CancellingADragRestoresTheDescendantsToo()
    {
        var graph = Graph("root", "child");
        graph.Nodes["child"]!.ParentId = "root";

        graph.BeginNodeDragForTests(graph.Nodes["root"]!, 10, 10);
        graph.OnMouseMove(200, 200);
        graph.CancelDragForTests();

        Assert.Equal(0f, graph.Nodes["root"]!.X, 3);
        Assert.Equal(120f, graph.Nodes["child"]!.X, 3);
        Assert.Equal(0f, graph.Nodes["child"]!.Y, 3);
    }

    /// <summary>
    /// The keyboard path has the same double-move hazard as the drag path, and no existing keyboard
    /// test has attachments — so without this the bug ships silently and only shows up as an undo
    /// stack that overshoots.
    /// </summary>
    [Fact]
    public void NudgingAParentWithTheChildSelectedMovesTheChildOnce()
    {
        var graph = Graph("root", "child");
        graph.Nodes["child"]!.ParentId = "root";
        graph.SelectNode(graph.Nodes["root"]!);
        graph.SelectNode(graph.Nodes["child"]!, additive: true);
        GraphNodeDragEventArgs? completed = null;
        graph.NodeDragCompleted += (_, e) => completed = e;

        graph.HandleKeyForTests(VkRight, shift: true);

        Assert.Equal(10f, graph.Nodes["root"]!.X, 3);
        Assert.Equal(130f, graph.Nodes["child"]!.X, 3);
        Assert.NotNull(completed);
        Assert.Single(completed!.Nodes);
    }

    /// <summary>
    /// A top or left resize grip writes X/Y, so it moves the node's origin — and moving a parent
    /// moves its children. Deliberate, and pinned here because nothing else would catch it changing.
    /// </summary>
    [Fact]
    public void ResizingAParentFromTheTopLeftMovesItsChild()
    {
        var graph = Graph("root", "child");
        graph.Nodes["root"]!.Resizable = true;
        graph.Nodes["child"]!.ParentId = "root";
        float childBefore = graph.Nodes["child"]!.X;

        graph.Nodes["root"]!.SetPosition(graph.Nodes["root"]!.X - 20f, graph.Nodes["root"]!.Y);

        Assert.Equal(childBefore - 20f, graph.Nodes["child"]!.X, 3);
    }
}
