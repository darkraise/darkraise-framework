namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphHostTests
{
    public NodeGraphHostTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph
        {
            Width = w,
            Height = h,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void HostBounds_TrackTheNodeScreenRectangle()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 20f,
            Y = 30f,
            Width = 120f,
            Height = 60f,
        };
        graph.Nodes.Add(node);

        var host = graph.HostFor(node);
        Assert.NotNull(host);
        Assert.Equal(20, host!.X);
        Assert.Equal(30, host.Y);
        Assert.Equal(120, host.Width);
        Assert.Equal(60, host.Height);
    }

    [Fact]
    public void HostBounds_ScaleAndTranslateWithTheViewport()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 20f,
            Y = 30f,
            Width = 120f,
            Height = 60f,
        };
        graph.Nodes.Add(node);

        graph.SetViewport(new GraphViewport(10f, -5f, 2f));

        var host = graph.HostFor(node)!;
        Assert.Equal(50, host.X); // 20 * 2 + 10
        Assert.Equal(55, host.Y); // 30 * 2 - 5
        Assert.Equal(240, host.Width);
        Assert.Equal(120, host.Height);
    }

    [Fact]
    public void HostBounds_RoundOnceSoFractionalPositionsDoNotDrift()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 10.4f,
            Y = 10.4f,
            Width = 100f,
            Height = 100f,
        };
        graph.Nodes.Add(node);
        graph.SetViewport(new GraphViewport(0f, 0f, 4f));

        // 10.4 * 4 = 41.6, which rounds to 42. Quantising the position first would give 40.
        Assert.Equal(42, graph.HostFor(node)!.X);
    }

    [Fact]
    public void Host_ExposesTheZoomAsItsChildRenderTransform()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 0f,
            Y = 0f,
            Width = 100f,
            Height = 50f,
        };
        graph.Nodes.Add(node);
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));

        var xf = graph.HostFor(node)!.GetChildRenderTransform();

        Assert.NotNull(xf);
        Assert.Equal(2f, xf!.Value.ScaleX, 3);
        Assert.Equal(2f, xf.Value.ScaleY, 3);
        Assert.Equal(0f, xf.Value.OffsetX, 3);
        Assert.Equal(0f, xf.Value.OffsetY, 3);
    }

    [Fact]
    public void HostChildren_StayArrangedAtLogicalSizeUnderZoom()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 0f,
            Y = 0f,
            Width = 100f,
            Height = 50f,
            Chrome = NodeChrome.None,
        };
        graph.Nodes.Add(node);
        var host = graph.HostFor(node)!;
        var content = new Panel { IsVisualNode = true };
        host.Add(content);

        graph.SetViewport(new GraphViewport(0f, 0f, 3f));
        host.PerformLayout();

        // The host is 300 x 150 on screen, but its content is still laid out at 100 x 50.
        Assert.Equal(300, host.Width);
        Assert.Equal(100, content.Width);
        Assert.Equal(50, content.Height);
    }

    [Fact]
    public void RemovingANode_DetachesItsHost()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            Width = 50f,
            Height = 50f,
        };
        graph.Nodes.Add(node);
        Assert.NotNull(graph.HostFor(node));

        graph.Nodes.Remove(node);

        Assert.Null(graph.HostFor(node));
        Assert.Same(graph.OverlayForTests, Assert.Single(graph.Children));
    }

    [Fact]
    public void HiddenNode_HasAnInvisibleHost()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            Width = 50f,
            Height = 50f,
            Visible = false,
        };
        graph.Nodes.Add(node);

        Assert.False(graph.HostFor(node)!.Visible);
    }

    [Fact]
    public void OffScreenNode_StaysLogicallyVisibleButIsCulledFromTheVisualTree()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "far-away",
            X = 10_000f,
            Y = 10_000f,
            Width = 120f,
            Height = 60f,
        };
        graph.Nodes.Add(node);

        var host = graph.HostFor(node)!;
        Assert.True(host.Visible);
        Assert.False(host.IsInViewport);
    }

    private static GraphNode AddNode(NodeGraph graph, string id, string? label, float? width = 120f, float? height = 50f)
    {
        var node = new GraphNode
        {
            Id = id,
            Label = label,
            X = 40f,
            Y = 40f,
            Width = width,
            Height = height,
        };
        graph.Nodes.Add(node);
        return node;
    }

    private static Label BuiltInLabel(NodeGraph graph, GraphNode node) => (Label)graph.HostFor(node)!.Children[0];

    /// <summary>
    /// Content is built once per node and there is no re-templating path, so a rename used to change
    /// the model while the node on screen kept its old name forever — the graph has to update the
    /// label it built itself.
    /// </summary>
    [Fact]
    public void RenamingANode_UpdatesTheBuiltInTemplatesLabel()
    {
        var graph = Canvas();
        var node = AddNode(graph, "a", "Before");

        node.Label = "After";

        Assert.Equal("After", BuiltInLabel(graph, node).Text);
    }

    [Fact]
    public void ClearingTheLabel_FallsBackToTheIdTheTemplateStartedWith()
    {
        var graph = Canvas();
        var node = AddNode(graph, "a", "Before");

        node.Label = null;

        Assert.Equal("a", BuiltInLabel(graph, node).Text);
    }

    /// <summary>A custom template renders the name however it likes, so it is told rather than
    /// rewritten — see the negative case below for why the graph must not guess.</summary>
    [Fact]
    public void RenamingANode_RaisesNodeLabelChanged()
    {
        var graph = Canvas();
        var node = AddNode(graph, "a", "Before");
        GraphNode? reported = null;
        graph.NodeLabelChanged += (_, e) => reported = e.Node;

        node.Label = "After";

        Assert.Same(node, reported);
    }

    /// <summary>
    /// A custom template's content may well be a Label too, showing something that is not the node's
    /// name. Rewriting it on rename would be worse than leaving it alone, so only labels the built-in
    /// template made are tracked.
    /// </summary>
    [Fact]
    public void RenamingANode_DoesNotRewriteACustomTemplatesOwnLabel()
    {
        var graph = Canvas();
        graph.RegisterNodeType("custom", _ => new Label { Text = "Not the name" });
        var node = new GraphNode
        {
            Id = "c",
            Type = "custom",
            Label = "Before",
            X = 0f,
            Y = 0f,
            Width = 120f,
            Height = 50f,
        };
        graph.Nodes.Add(node);

        node.Label = "After";

        Assert.Equal("Not the name", ((Label)graph.HostFor(node)!.Children[0]).Text);
    }

    /// <summary>
    /// An auto-sized node takes its size from its content, so a longer name has to be able to make
    /// the node bigger — left alone the new name is clipped by a box measured for the old one.
    /// </summary>
    [Fact]
    public void RenamingAnAutoSizedNode_ReMeasuresIt()
    {
        var graph = Canvas();
        var node = AddNode(graph, "a", "Hi", width: null, height: null);
        float before = node.MeasuredWidth;

        node.Label = "A considerably longer name than before";

        Assert.True(node.MeasuredWidth > before, $"expected the node to grow, was {before} and is {node.MeasuredWidth}");
    }

    /// <summary>An explicit size is the author's answer; content must not overrule it.</summary>
    [Fact]
    public void RenamingAnExplicitlySizedNode_LeavesItsSizeAlone()
    {
        var graph = Canvas();
        var node = AddNode(graph, "a", "Hi");

        node.Label = "A considerably longer name than before";

        Assert.Equal(120f, node.Width!.Value, 3);
        Assert.Equal(120, graph.HostFor(node)!.Width);
    }

    [Fact]
    public void SettingTheSameLabel_RaisesNothing()
    {
        var graph = Canvas();
        var node = AddNode(graph, "a", "Same");
        int raised = 0;
        graph.NodeLabelChanged += (_, _) => raised++;

        node.Label = "Same";

        Assert.Equal(0, raised);
    }
}
