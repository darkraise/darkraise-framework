namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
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
}
