namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphShapeContentTests
{
    public NodeGraphShapeContentTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphNode Node) ShapeNode(GraphShape shape, float? width = 120f, float? height = 60f)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = shape,
            Label = "Hello",
            X = 100f,
            Y = 100f,
            Width = width,
            Height = height,
        };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    [Fact]
    public void AShapeNodePaintsAFillAndAStrokeOfItsOutline()
    {
        var (graph, _) = ShapeNode(GraphShape.Diamond);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "FillPath" && r.W > 100f);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.W > 100f);
        Assert.Contains(ctx.Texts, t => t.Text == "Hello");
    }

    [Fact]
    public void AShapeNodeHostPaintsNoCardChrome()
    {
        var (graph, _) = ShapeNode(GraphShape.Ellipse);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        // The host's rounded card would be a FillRoundedRect of the node's exact size.
        Assert.DoesNotContain(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && MathF.Abs(r.W - 120f) < 0.5f && MathF.Abs(r.H - 60f) < 0.5f
        );
    }

    [Fact]
    public void ATextShapePaintsOnlyItsLabel()
    {
        var (graph, _) = ShapeNode(GraphShape.Text);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.DoesNotContain(ctx.Rects, r => r.Op is "FillPath" or "StrokePath");
        Assert.Contains(ctx.Texts, t => t.Text == "Hello");
    }

    [Fact]
    public void AnUnsizedShapeNodeTakesItsGeometryDefault()
    {
        var (_, node) = ShapeNode(GraphShape.Cylinder, null, null);
        Assert.Equal(100f, node.MeasuredWidth);
        Assert.Equal(90f, node.MeasuredHeight);
    }

    [Fact]
    public void ASelectedShapePaintsAnAccentOutline()
    {
        var (graph, node) = ShapeNode(GraphShape.Rectangle);
        graph.SelectNode(node);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.Primary.Base);
    }

    [Fact]
    public void ABelowLabelIsPaintedUnderTheShape()
    {
        var (graph, node) = ShapeNode(GraphShape.Rectangle);
        node.Style.LabelPlacement = LabelPlacement.Below;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var text = Assert.Single(ctx.Texts, t => t.Text == "Hello");
        Assert.True(text.Y >= 160f, $"label at y={text.Y} should be below the 100..160 box");
    }

    [Fact]
    public void AStyledFillIsUsedVerbatim()
    {
        var (graph, node) = ShapeNode(GraphShape.Hexagon);
        node.Style.Fill = new Color(200, 10, 10);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "FillPath" && r.Color == new Color(200, 10, 10));
    }
}
