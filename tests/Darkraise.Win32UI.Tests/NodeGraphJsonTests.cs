namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphJsonTests
{
    public NodeGraphJsonTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas()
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

    private static NodeGraph Populated()
    {
        var graph = Canvas();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Type = "task",
                Label = "First",
                X = 10f,
                Y = 20f,
                Width = 120f,
                Height = 60f,
                Resizable = true,
                MinWidth = 40f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                Label = "Second",
                X = 300f,
                Y = 140f,
                Width = 100f,
                Height = 50f,
                Draggable = false,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.SmoothStep,
                Label = "then",
                MarkerEnd = GraphMarker.Arrow,
                StrokeWidth = 3f,
                Stroke = new Color(200, 100, 50),
            }
        );
        return graph;
    }

    [Fact]
    public void ARoundTripPreservesTheModel()
    {
        var source = Populated();
        source.SetViewport(new GraphViewport(15f, -25f, 1.5f));

        var loaded = Canvas();
        loaded.LoadJson(source.ToJson());

        Assert.Equal(2, loaded.Nodes.Count);
        var a = loaded.Nodes["a"]!;
        Assert.Equal("task", a.Type);
        Assert.Equal("First", a.Label);
        Assert.Equal(10f, a.X, 3);
        Assert.Equal(20f, a.Y, 3);
        Assert.Equal(120f, a.Width!.Value, 3);
        Assert.True(a.Resizable);
        Assert.Equal(40f, a.MinWidth, 3);
        Assert.False(loaded.Nodes["b"]!.Draggable);

        var edge = Assert.Single(loaded.Edges);
        Assert.Equal("e", edge.Id);
        Assert.Equal("a", edge.SourceId);
        Assert.Equal("b", edge.TargetId);
        Assert.Equal(GraphEdgeRouting.SmoothStep, edge.Routing);
        Assert.Equal("then", edge.Label);
        Assert.Equal(GraphMarker.Arrow, edge.MarkerEnd);
        Assert.Equal(3f, edge.StrokeWidth, 3);
        Assert.Equal(new Color(200, 100, 50), edge.Stroke);

        Assert.Equal(15f, loaded.Viewport.X, 3);
        Assert.Equal(-25f, loaded.Viewport.Y, 3);
        Assert.Equal(1.5f, loaded.Viewport.Zoom, 3);
    }

    /// <summary>
    /// A null width means "measure the content", which is a different node from one pinned to
    /// whatever size that measurement produced. Writing the measured number instead would silently
    /// convert every auto-sized node to a fixed one on the first save.
    /// </summary>
    [Fact]
    public void AnAutoSizedNodeStaysAutoSized()
    {
        var source = Canvas();
        source.Nodes.Add(
            new GraphNode
            {
                Id = "auto",
                Label = "Auto",
                X = 5f,
                Y = 5f,
            }
        );

        var loaded = Canvas();
        loaded.LoadJson(source.ToJson());

        Assert.Null(loaded.Nodes["auto"]!.Width);
        Assert.Null(loaded.Nodes["auto"]!.Height);
    }

    /// <summary>
    /// The registry only supplies its default handles to a node that has none, so handles restored
    /// after the node joined the graph would leave it carrying both sets — the round trip would grow
    /// a node's handles every time it was saved and loaded.
    /// </summary>
    [Fact]
    public void HandlesRoundTripWithoutDuplicating()
    {
        var source = Populated();
        int handleCount = source.Nodes["a"]!.Handles.Count;
        Assert.True(handleCount > 0);

        var once = Canvas();
        once.LoadJson(source.ToJson());
        var twice = Canvas();
        twice.LoadJson(once.ToJson());

        Assert.Equal(handleCount, once.Nodes["a"]!.Handles.Count);
        Assert.Equal(handleCount, twice.Nodes["a"]!.Handles.Count);
    }

    [Fact]
    public void HandleDetailSurvivesTheRoundTrip()
    {
        var source = Canvas();
        var node = new GraphNode
        {
            Id = "n",
            X = 0f,
            Y = 0f,
            Width = 80f,
            Height = 40f,
        };
        node.Handles.Add(
            new GraphHandle
            {
                Id = "custom",
                Kind = HandleKind.Target,
                Side = HandleSide.Bottom,
                Alignment = 0.25f,
                Offset = new GraphPoint(3f, -4f),
                Connectable = false,
            }
        );
        source.Nodes.Add(node);

        var loaded = Canvas();
        loaded.LoadJson(source.ToJson());

        var handle = Assert.Single(loaded.Nodes["n"]!.Handles);
        Assert.Equal("custom", handle.Id);
        Assert.Equal(HandleKind.Target, handle.Kind);
        Assert.Equal(HandleSide.Bottom, handle.Side);
        Assert.Equal(0.25f, handle.Alignment, 3);
        Assert.Equal(3f, handle.Offset.X, 3);
        Assert.Equal(-4f, handle.Offset.Y, 3);
        Assert.False(handle.Connectable);
    }

    /// <summary>
    /// A half-applied load is worse than a refused one: the user would be left with a canvas that is
    /// neither what they had nor what they asked for, and no way back.
    /// </summary>
    [Theory]
    [InlineData("not json at all")]
    [InlineData("[]")]
    [InlineData("{\"nodes\":[{\"type\":\"task\"}]}")]
    [InlineData("{\"nodes\":[{\"id\":\"a\"}],\"edges\":[{\"id\":\"e\",\"source\":\"a\"}]}")]
    [InlineData("{\"version\":999}")]
    [InlineData("{\"nodes\":[{\"id\":\"a\",\"x\":\"over there\"}]}")]
    [InlineData("{\"edges\":[{\"id\":\"e\",\"source\":\"a\",\"target\":\"b\",\"routing\":\"Squiggle\"}]}")]
    public void AnUnusableDocumentIsRefusedAndChangesNothing(string json)
    {
        var graph = Populated();

        Assert.Throws<ArgumentException>(() => graph.LoadJson(json));

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Single(graph.Edges);
        Assert.NotNull(graph.Nodes["a"]);
    }

    [Fact]
    public void LoadingReplacesTheExistingGraphRatherThanMergingIntoIt()
    {
        var graph = Populated();
        var replacement = Canvas();
        replacement.Nodes.Add(
            new GraphNode
            {
                Id = "only",
                X = 0f,
                Y = 0f,
            }
        );

        graph.LoadJson(replacement.ToJson());

        Assert.Single(graph.Nodes);
        Assert.NotNull(graph.Nodes["only"]);
        Assert.Empty(graph.Edges);
    }

    /// <summary>One load is one user-level operation, however many objects it clears and adds.</summary>
    [Fact]
    public void LoadingRaisesSelectionChangedOnce()
    {
        var graph = Populated();
        graph.SelectAll();
        int raised = 0;
        graph.SelectionChanged += (_, _) => raised++;

        graph.LoadJson(Canvas().ToJson());

        Assert.Equal(1, raised);
        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void AnEmptyGraphRoundTrips()
    {
        var loaded = Canvas();

        loaded.LoadJson(Canvas().ToJson());

        Assert.Empty(loaded.Nodes);
        Assert.Empty(loaded.Edges);
    }

    [Fact]
    public void TheIndentedFormIsTheSameDocument()
    {
        var source = Populated();

        var compact = Canvas();
        compact.LoadJson(source.ToJson());
        var indented = Canvas();
        indented.LoadJson(source.ToJson(indented: true));

        Assert.Equal(compact.ToJson(), indented.ToJson());
    }
}
