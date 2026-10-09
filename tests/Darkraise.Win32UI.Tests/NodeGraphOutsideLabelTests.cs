namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphOutsideLabelTests
{
    public NodeGraphOutsideLabelTests() => ThemeManager.Initialize();

    internal static (NodeGraph Graph, GraphNode Node) BelowCard(string label = "Fetch rows")
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        var node = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Label = label,
        };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    private static RecordingDrawingContext Painted(NodeGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return ctx;
    }

    [Fact]
    public void TheCaptionSitsBelowTheBoxAndOutsideTheFootprint()
    {
        var (graph, node) = BelowCard();
        var rect = graph.CaptionRect(node);

        Assert.True(graph.HasOutsideLabel(node));
        Assert.True(rect.Y >= node.EffectiveHeight, $"caption top {rect.Y} should clear the box height {node.EffectiveHeight}");
    }

    [Fact]
    public void AnAboveCaptionSitsOverTheBox()
    {
        var (graph, node) = BelowCard();
        node.Style.LabelPlacement = LabelPlacement.Above;

        Assert.True(graph.CaptionRect(node).Bottom <= 0f);
    }

    [Fact]
    public void TheHostPaintsTheCaptionOnceAndTheCardDrawsNoNameOfItsOwn()
    {
        var (graph, node) = BelowCard();
        var host = graph.HostFor(node)!;
        var ctx = Painted(graph);

        Assert.Equal(1, host.CaptionPaintCountForTests);
        Assert.Single(ctx.Texts, t => t.Text == "Fetch rows");
    }

    [Fact]
    public void AnOverlongCaptionIsDrawnElided()
    {
        const string full = "This name is far too long to fit inside a single caption strip";
        var (graph, node) = BelowCard(full);
        var host = graph.HostFor(node)!;

        var ctx = Painted(graph);
        var drawn = Assert.Single(ctx.Texts, t => t.Text.EndsWith('…'));

        Assert.Equal(1, host.CaptionPaintCountForTests);
        Assert.NotEqual(full, drawn.Text);
        Assert.StartsWith(drawn.Text[..^1], full);
    }

    [Fact]
    public void TheDisplacedNameLeavesNothingBehindToMeasure()
    {
        var (graph, node) = BelowCard();
        var content = graph.HostFor(node)!.Children[0];

        Assert.False(content.Visible);
        Assert.Equal((float)(ThemeManager.Current.ContainerPadding * 2), node.MeasuredWidth, 3);
    }

    [Fact]
    public void MovingTheNameBackInsideRestoresTheCard()
    {
        var (graph, node) = BelowCard();
        node.Style.LabelPlacement = LabelPlacement.Inside;
        var content = graph.HostFor(node)!.Children[0];

        Assert.True(content.Visible);
        Assert.True(node.MeasuredWidth > ThemeManager.Current.ContainerPadding * 2);
    }

    [Fact]
    public void AShapeKeepsPaintingItsOwnCaptionRatherThanGettingASecond()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.Rectangle,
            Label = "Decide",
        };
        graph.Nodes.Add(node);

        var ctx = Painted(graph);

        Assert.Equal(0, graph.HostFor(node)!.CaptionPaintCountForTests);
        Assert.Single(ctx.Texts, t => t.Text == "Decide");
    }

    [Fact]
    public void TheLabelEditorOpensOverTheCaptionRatherThanOverTheEmptyBox()
    {
        var (graph, node) = BelowCard();
        node.LabelEditable = true;

        graph.BeginLabelEdit(node);
        var editor = graph.LabelEditorForTests!;
        var caption = graph.CaptionRect(node);
        var topLeft = graph.GraphToScreen(node.X + caption.X, node.Y + caption.Y);

        Assert.Equal((int)MathF.Round(topLeft.X), editor.X);
        Assert.Equal((int)MathF.Round(topLeft.Y), editor.Y);
        graph.CancelLabelEdit();
    }

    [Fact]
    public void DoubleClickingTheCaptionOfAnEditableNodeOpensTheEditor()
    {
        var (graph, node) = BelowCard();
        node.LabelEditable = true;
        var caption = graph.CaptionRect(node);
        // The caption sits outside the host's own rectangle, so a real click there is routed to
        // the canvas, never the host — this drives the same seam a real double-click would reach.
        var point = graph.GraphToScreen(node.X + caption.X + caption.Width / 2f, node.Y + caption.Y + caption.Height / 2f);

        graph.OnMouseDownForTests(MouseButton.Left, (int)point.X, (int)point.Y);
        graph.OnMouseDoubleClickForTests(MouseButton.Left, (int)point.X, (int)point.Y);

        Assert.True(graph.IsEditingLabel);
        graph.CancelLabelEdit();
    }

    [Fact]
    public void ADoubleClickOnAnEdgeUnderANonEditableCaptionStillEditsTheEdge()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        var node = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Width = 100f,
            Height = 50f,
        };
        graph.Nodes.Add(node);
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 400f,
                Y = 400f,
                Width = 100f,
                Height = 50f,
            }
        );
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
            LabelEditable = true,
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(edge);

        // Two waypoints pin a straight run of the route across the caption strip, well clear of
        // both waypoint grips and the midpoint-insert grip between them, so the double-click can
        // land on the plain edge line rather than on a grip — the overlap is legal because
        // routing anchors to the plain footprint rather than the caption.
        var caption = graph.CaptionRect(node);
        float stripY = node.Y + caption.Y + caption.Height / 2f;
        edge.Waypoints.Add(new GraphPoint(node.X + caption.X + 10f, stripY));
        edge.Waypoints.Add(new GraphPoint(node.X + caption.X + caption.Width - 10f, stripY));
        var clickAt = new GraphPoint(node.X + caption.X + 40f, stripY);
        var point = graph.GraphToScreen(clickAt.X, clickAt.Y);

        Assert.False(node.LabelEditable);
        Assert.Same(node, graph.NodeAtForTests(point.X, point.Y));
        Assert.Same(edge, graph.EdgeAt(point.X, point.Y));

        // Win32 delivers the press before the double-click, and the press selects the edge under
        // the pointer — confirm the click point still isn't close enough to be mistaken for one of
        // the edge's now-visible waypoint or midpoint-insert grips, or RemoveWaypointAt would win.
        graph.OnMouseDownForTests(MouseButton.Left, (int)point.X, (int)point.Y);
        Assert.Null(graph.WaypointGripAtForTests(point.X, point.Y));

        graph.OnMouseDoubleClickForTests(MouseButton.Left, (int)point.X, (int)point.Y);

        Assert.True(graph.IsEditingLabel);
        graph.CancelLabelEdit();
    }

    [Fact]
    public void ReservingTheCaptionGrowsTheFootprintByTheBand()
    {
        var (graph, node) = BelowCard();
        float without = node.EffectiveHeight;

        graph.Options.Nodes.LabelInFootprint = true;

        Assert.Equal(without + graph.ReservedCaptionBand(node), node.EffectiveHeight, 3);
        Assert.True(graph.ReservedCaptionBand(node) > 0f);
    }

    [Fact]
    public void TheReservedCaptionSitsInsideTheFootprintRatherThanBeyondIt()
    {
        var (graph, node) = BelowCard();
        graph.Options.Nodes.LabelInFootprint = true;

        Assert.True(graph.CaptionRect(node).Bottom <= node.EffectiveHeight + 0.01f);
    }

    [Fact]
    public void TheContentGivesUpTheBandItReserved()
    {
        var (graph, node) = BelowCard();
        var host = graph.HostFor(node)!;
        int before = host.Children[0].Height;

        graph.Options.Nodes.LabelInFootprint = true;

        Assert.Equal(before, host.Children[0].Height);
        Assert.Equal(
            (int)MathF.Round(node.EffectiveHeight - graph.ReservedCaptionBand(node)) - ThemeManager.Current.ContainerPadding * 2,
            host.Children[0].Height
        );
    }

    [Fact]
    public void AnAboveCaptionPushesTheContentDownRatherThanShorteningItTwice()
    {
        var (graph, node) = BelowCard();
        node.Style.LabelPlacement = LabelPlacement.Above;
        graph.Options.Nodes.LabelInFootprint = true;

        var content = graph.HostFor(node)!.Children[0];

        Assert.Equal((int)MathF.Round(ThemeManager.Current.ContainerPadding + graph.ReservedCaptionBand(node)), content.Y);
    }

    [Fact]
    public void ReservingNothingHappensWhenTheNameIsInsideAnyway()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.Options.Nodes.LabelInFootprint = true;
        var (node, _) = NodeGraphPaddingTests.Card(graph);

        Assert.Equal(0f, graph.ReservedCaptionBand(node));
    }

    [Fact]
    public void AnExplicitlySizedNodeIsUnmovedByAnyOfThis()
    {
        var (graph, node) = BelowCard();
        node.Width = 200f;
        node.Height = 90f;

        graph.Options.Nodes.LabelInFootprint = true;

        Assert.Equal(200f, node.EffectiveWidth, 3);
        Assert.Equal(90f, node.EffectiveHeight, 3);
    }

    [Fact]
    public void AnExplicitHeightShorterThanTheBandStillClampsTheCaption()
    {
        var (graph, node) = BelowCard();
        graph.Options.Nodes.LabelInFootprint = true;
        node.Height = graph.ReservedCaptionBand(node) / 2f;

        var caption = graph.CaptionRect(node);

        Assert.True(caption.Height >= 0f);
        Assert.True(
            caption.Y >= 0f,
            $"caption Y {caption.Y} should not go negative when an explicit height overruns its own band"
        );
    }

    [Fact]
    public void ALabelLessIconNodeHasVisualBoundsEqualToItsFootprint()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.RegisterNodeType(
            "icon",
            _ => new Panel
            {
                Width = 24,
                Height = 24,
                IsVisualNode = true,
            }
        );
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        var node = new GraphNode { Id = "i", Type = "icon" };
        graph.Nodes.Add(node);

        var footprint = new GraphBounds(node.X, node.Y, node.EffectiveWidth, node.EffectiveHeight);

        Assert.Equal(footprint, graph.VisualBounds(node));
    }

    [Fact]
    public void ABuiltInCardWithANullLabelStillShowsItsIdOutside()
    {
        var (graph, node) = BelowCard(label: null!);
        var host = graph.HostFor(node)!;

        var ctx = Painted(graph);

        Assert.Equal(1, host.CaptionPaintCountForTests);
        Assert.Single(ctx.Texts, t => t.Text == node.Id);
    }

    [Fact]
    public void AnIconOnlyNodeIsExactlyItsIconWithNoChrome()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.RegisterNodeType(
            "icon",
            _ => new Panel
            {
                Width = 24,
                Height = 24,
                IsVisualNode = true,
            }
        );
        var node = new GraphNode
        {
            Id = "i",
            Type = "icon",
            Chrome = NodeChrome.None,
        };
        graph.Nodes.Add(node);

        Assert.Equal(24f, node.EffectiveWidth, 3);
        Assert.Equal(24f, node.EffectiveHeight, 3);
        Assert.Null(graph.HostFor(node)!.CurrentBoxStyle.Background);
    }

    [Fact]
    public void TheN8nShapeIsAnIconBoxWithTheNameBeneathIt()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.RegisterNodeType(
            "icon",
            _ => new Panel
            {
                Width = 24,
                Height = 24,
                IsVisualNode = true,
            }
        );
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        var node = new GraphNode
        {
            Id = "i",
            Type = "icon",
            Label = "HTTP Request",
        };
        graph.Nodes.Add(node);

        // The box is the icon; the name lives under it and only the visual bounds know about it.
        Assert.Equal(24f, node.EffectiveHeight, 3);
        Assert.True(graph.VisualBounds(node).Height > node.EffectiveHeight);
    }

    [Fact]
    public void ChangingTheGraphDefaultRestylesEveryNodeWithoutRebuildingTheGraph()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        var (first, _) = NodeGraphPaddingTests.Card(graph, "a");
        var (second, _) = NodeGraphPaddingTests.Card(graph, "b", "Something else");
        float beforeFirst = first.EffectiveWidth;
        float beforeSecond = second.EffectiveWidth;

        graph.Options.Nodes.Chrome = NodeChrome.None;

        Assert.True(first.EffectiveWidth < beforeFirst);
        Assert.True(second.EffectiveWidth < beforeSecond);
    }

    [Fact]
    public void APerNodeOverrideSurvivesAPresetAssignment()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        var (node, _) = NodeGraphPaddingTests.Card(graph);
        node.Chrome = NodeChrome.None;

        graph.Options = GraphOptions.DrawIo();

        Assert.Equal(NodeChrome.None, graph.ResolvedChrome(node));
    }

    [Fact]
    public void EachPresetPinsTheNodeMetricsItsTableDocuments()
    {
        var n8n = GraphOptions.N8n();
        Assert.Equal(NodeChrome.Box, n8n.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Below, n8n.Nodes.LabelPlacement);
        Assert.False(n8n.Nodes.LabelInFootprint);

        foreach (var options in new[] { GraphOptions.DrawIo(), GraphOptions.Uml() })
        {
            Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
            Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
            Assert.False(options.Nodes.LabelInFootprint);
        }
    }

    /// <summary>
    /// A preset reaches nodes that already exist: the graph replays its option side effects when the
    /// instance is assigned, so a card built before the preset arrives still ends up captioned.
    /// </summary>
    [Fact]
    public void AssigningTheN8nPresetMovesAnExistingCardsNameOutsideItsBox()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        var (node, _) = NodeGraphPaddingTests.Card(graph);

        graph.Options = GraphOptions.N8n();

        Assert.Equal(LabelPlacement.Below, graph.ResolvedLabelPlacement(node));
        Assert.True(graph.VisualBounds(node).Height > node.EffectiveHeight);
    }
}
