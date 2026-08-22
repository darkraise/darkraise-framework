namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphModelEventTests
{
    public NodeGraphModelEventTests() => ThemeManager.Initialize();

    private static NodeGraph EmptyGraph()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    private static GraphNode Node(string id, float x = 0f, float y = 0f) =>
        new()
        {
            Id = id,
            X = x,
            Y = y,
            Width = 80f,
            Height = 40f,
        };

    [Fact]
    public void AddingANodeAnnouncesIt()
    {
        var graph = EmptyGraph();
        List<string> added = [];
        graph.NodeAdded += (_, e) => added.Add(e.Node.Id);

        graph.Nodes.Add(Node("a"));

        Assert.Equal(["a"], added);
    }

    [Fact]
    public void RemovingANodeAnnouncesIt()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(Node("a"));
        List<string> removed = [];
        graph.NodeRemoved += (_, e) => removed.Add(e.Node.Id);

        graph.Nodes.Remove(graph.Nodes["a"]!);

        Assert.Equal(["a"], removed);
    }

    /// <summary>
    /// Clearing is one user-level operation but N model removals: a command stack that saw only a
    /// single "something changed" could not put the individual nodes back.
    /// </summary>
    [Fact]
    public void ClearingAnnouncesEveryNode()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(Node("a"));
        graph.Nodes.Add(Node("b"));
        List<string> removed = [];
        graph.NodeRemoved += (_, e) => removed.Add(e.Node.Id);

        graph.Nodes.Clear();

        Assert.Equal(2, removed.Count);
        Assert.Contains("a", removed);
        Assert.Contains("b", removed);
    }

    /// <summary>
    /// A same-id replace is neither an add nor a remove: the node's edges and its selection survive
    /// it. Reporting it as remove-then-add would make a consumer tear down state that never left.
    /// </summary>
    [Fact]
    public void ReplacingANodeWithTheSameIdIsAReplacement()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(Node("a"));
        int added = 0,
            removed = 0;
        GraphNodeReplacedEventArgs? replacement = null;
        graph.NodeAdded += (_, _) => added++;
        graph.NodeRemoved += (_, _) => removed++;
        graph.NodeReplaced += (_, e) => replacement = e;

        var current = Node("a", 50f, 50f);
        graph.Nodes[0] = current;

        Assert.Equal(0, added);
        Assert.Equal(0, removed);
        Assert.NotNull(replacement);
        Assert.Same(current, replacement!.Current);
        Assert.Equal("a", replacement.Previous.Id);
    }

    private static GraphEdge Edge(string id, string source, string target) =>
        new()
        {
            Id = id,
            SourceId = source,
            TargetId = target,
        };

    [Fact]
    public void AddingAndRemovingAnEdgeAnnouncesIt()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(Node("a"));
        graph.Nodes.Add(Node("b", 200f));
        List<string> added = [];
        List<string> removed = [];
        graph.EdgeAdded += (_, e) => added.Add(e.Edge.Id);
        graph.EdgeRemoved += (_, e) => removed.Add(e.Edge.Id);

        graph.Edges.Add(Edge("e", "a", "b"));
        graph.Edges.Remove(graph.Edges["e"]!);

        Assert.Equal(["e"], added);
        Assert.Equal(["e"], removed);
    }

    /// <summary>
    /// Removing a node cascades its edges away. A consumer replaying in reverse must re-add the
    /// node before the edges that reference it, so the edges have to be announced FIRST — the
    /// opposite of the order they are restored in.
    /// </summary>
    [Fact]
    public void RemovingANodeAnnouncesItsEdgesBeforeItself()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(Node("a"));
        graph.Nodes.Add(Node("b", 200f));
        graph.Nodes.Add(Node("c", 400f));
        graph.Edges.Add(Edge("ab", "a", "b"));
        graph.Edges.Add(Edge("bc", "b", "c"));

        List<string> order = [];
        graph.EdgeRemoved += (_, e) => order.Add($"edge:{e.Edge.Id}");
        graph.NodeRemoved += (_, e) => order.Add($"node:{e.Node.Id}");

        graph.Nodes.Remove(graph.Nodes["b"]!);

        Assert.Equal(3, order.Count);
        Assert.Equal("node:b", order[^1]);
        Assert.Contains("edge:ab", order);
        Assert.Contains("edge:bc", order);
    }

    [Fact]
    public void ClearingTheEdgesAnnouncesEveryEdge()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(Node("a"));
        graph.Nodes.Add(Node("b", 200f));
        graph.Edges.Add(Edge("e1", "a", "b"));
        graph.Edges.Add(Edge("e2", "b", "a"));
        List<string> removed = [];
        graph.EdgeRemoved += (_, e) => removed.Add(e.Edge.Id);

        graph.Edges.Clear();

        Assert.Equal(2, removed.Count);
    }

    [Fact]
    public void ReplacingAnEdgeAnnouncesAReplacement()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(Node("a"));
        graph.Nodes.Add(Node("b", 200f));
        graph.Edges.Add(Edge("e", "a", "b"));
        int added = 0,
            removed = 0;
        GraphEdgeReplacedEventArgs? replacement = null;
        graph.EdgeAdded += (_, _) => added++;
        graph.EdgeRemoved += (_, _) => removed++;
        graph.EdgeReplacedWith += (_, e) => replacement = e;

        var current = Edge("e", "b", "a");
        graph.Edges[0] = current;

        Assert.Equal(0, added);
        Assert.Equal(0, removed);
        Assert.NotNull(replacement);
        Assert.Same(current, replacement!.Current);
    }

    /// <summary>
    /// A swap under a DIFFERENT id is not a replacement — nothing about the old edge carries over.
    /// The node collection already reports that case as a removal plus an addition, and the two
    /// sides disagreeing would leave an id-keyed undo stack unable to reconcile them.
    /// </summary>
    [Fact]
    public void ReplacingAnEdgeUnderANewIdIsARemovalAndAnAddition()
    {
        var graph = EmptyGraph();
        graph.Nodes.Add(Node("a"));
        graph.Nodes.Add(Node("b", 200f));
        graph.Edges.Add(Edge("old", "a", "b"));
        List<string> added = [];
        List<string> removed = [];
        int replacements = 0;
        graph.EdgeAdded += (_, e) => added.Add(e.Edge.Id);
        graph.EdgeRemoved += (_, e) => removed.Add(e.Edge.Id);
        graph.EdgeReplacedWith += (_, _) => replacements++;

        graph.Edges[0] = Edge("new", "b", "a");

        Assert.Equal(["new"], added);
        Assert.Equal(["old"], removed);
        Assert.Equal(0, replacements);
    }
}
