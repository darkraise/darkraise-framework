namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphNodeMetricsResolutionTests
{
    public GraphNodeMetricsResolutionTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas()
    {
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    private static GraphNode Card(NodeGraph graph, string id = "a")
    {
        var node = new GraphNode { Id = id, Label = "Hello" };
        graph.Nodes.Add(node);
        return node;
    }

    [Fact]
    public void ANullOverrideInheritsTheGraphDefault()
    {
        var graph = Canvas();
        var node = Card(graph);
        graph.Options.Nodes.Chrome = NodeChrome.None;
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        graph.Options.Nodes.LabelInFootprint = true;

        Assert.Equal(NodeChrome.None, graph.ResolvedChrome(node));
        Assert.Equal(LabelPlacement.Below, graph.ResolvedLabelPlacement(node));
        Assert.True(graph.ResolvedLabelInFootprint(node));
    }

    [Fact]
    public void APerNodeValueWinsOverTheGraphDefault()
    {
        var graph = Canvas();
        var node = Card(graph);
        graph.Options.Nodes.Chrome = NodeChrome.None;
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        node.Chrome = NodeChrome.Box;
        node.Style.LabelPlacement = LabelPlacement.Above;

        Assert.Equal(NodeChrome.Box, graph.ResolvedChrome(node));
        Assert.Equal(LabelPlacement.Above, graph.ResolvedLabelPlacement(node));
    }

    [Fact]
    public void APerNodeMinSizeWinsOverTheGraphDefault()
    {
        var graph = Canvas();
        var node = Card(graph);
        graph.Options.Nodes.MinSize = new GraphSize(120f, 60f);
        node.MinSize = new GraphSize(200f, 100f);

        Assert.Equal(new GraphSize(200f, 100f), graph.ResolvedMinSize(node));
    }

    [Fact]
    public void APerNodeLabelInFootprintWinsOverTheGraphDefault()
    {
        var graph = Canvas();
        var node = Card(graph);
        graph.Options.Nodes.LabelInFootprint = true;
        node.LabelInFootprint = false;

        Assert.False(graph.ResolvedLabelInFootprint(node));
    }

    [Fact]
    public void ABuiltInCardTakesTheThemesContainerPaddingWhenNothingOverridesIt()
    {
        var graph = Canvas();
        var node = Card(graph);

        Assert.Equal(ThemeManager.Current.ContainerPadding, graph.ResolvedPadding(node), 3);
    }

    [Fact]
    public void AConsumerRegisteredTemplateGetsNoPaddingWhateverTheGraphSays()
    {
        var graph = Canvas();
        graph.RegisterNodeType(
            "custom",
            _ => new Panel
            {
                Width = 40,
                Height = 20,
                IsVisualNode = true,
            }
        );
        graph.Options.Nodes.Padding = 24f;

        var node = new GraphNode { Id = "c", Type = "custom" };
        graph.Nodes.Add(node);

        Assert.Equal(0f, graph.ResolvedPadding(node));
    }

    [Fact]
    public void AnUnregisteredTypeResolvesPaddingLikeTheDefaultTemplate()
    {
        var graph = Canvas();
        var knownDefault = Card(graph, "known");
        var unregistered = new GraphNode { Id = "unregistered", Type = "no-such-type" };
        graph.Nodes.Add(unregistered);

        // MaterialiseContent already falls back to the "default" template to render this node's
        // content, so the padding answer has to follow that template rather than the type string
        // that failed to resolve.
        Assert.Equal(graph.ResolvedPadding(knownDefault), graph.ResolvedPadding(unregistered));
    }

    [Fact]
    public void AShapeGetsNoPaddingBecauseItsOutlineIsItsBox()
    {
        var graph = Canvas();
        graph.Options.Nodes.Padding = 24f;

        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.Rectangle,
        };
        graph.Nodes.Add(node);

        Assert.Equal(0f, graph.ResolvedPadding(node));
    }

    [Fact]
    public void ChromeNoneZeroesBothThePaddingAndTheMinimum()
    {
        var graph = Canvas();
        var node = Card(graph);
        graph.Options.Nodes.Padding = 24f;
        graph.Options.Nodes.MinSize = new GraphSize(120f, 60f);
        node.Chrome = NodeChrome.None;

        Assert.Equal(0f, graph.ResolvedPadding(node));
        Assert.Equal(new GraphSize(0f, 0f), graph.ResolvedMinSize(node));
    }

    [Fact]
    public void AnExplicitPaddingOfZeroIsHonouredRatherThanTreatedAsAbsent()
    {
        var graph = Canvas();
        var node = Card(graph);
        node.Padding = 0f;

        Assert.Equal(0f, graph.ResolvedPadding(node));
    }

    [Fact]
    public void APerNodeMetricWriteNotifiesTheGraphSoTheNodeCanBeReMeasured()
    {
        var graph = Canvas();
        var node = Card(graph);
        int before = graph.RestyleCountForTests;

        node.Chrome = NodeChrome.None;

        Assert.True(graph.RestyleCountForTests > before);
    }

    [Fact]
    public void ALabelPlacementWriteRemeasuresRatherThanOnlyRestyling()
    {
        var graph = Canvas();
        var a = Card(graph, "a");
        var b = Card(graph, "b");
        b.X = 300f;
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
        };
        graph.Edges.Add(edge);

        // A restyle (e.g. Fill or Stroke) never touches this cache, so populating it and watching
        // it get rebuilt is the one observable that tells a remeasure apart from a plain repaint:
        // OnNodeMetricsChanged's RemeasureContent calls InvalidateEdgeGeometryAround, which evicts
        // the cached route for every edge touching the node; OnNodeRestyled alone does not.
        graph.PathFor(edge);
        int before = graph.EdgeGeometryRebuildCountForTests;

        a.Style.LabelPlacement = LabelPlacement.Below;
        graph.PathFor(edge);

        Assert.Equal(before + 1, graph.EdgeGeometryRebuildCountForTests);
    }

    [Fact]
    public void ANodeMetricRejectsAValueThatCouldNotBeAnInset()
    {
        var graph = Canvas();
        var node = Card(graph);

        Assert.Throws<ArgumentOutOfRangeException>(() => node.Padding = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => node.MinSize = new GraphSize(float.NaN, 0f));
    }
}
