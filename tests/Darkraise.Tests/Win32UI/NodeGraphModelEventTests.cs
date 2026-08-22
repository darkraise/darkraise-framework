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
}
