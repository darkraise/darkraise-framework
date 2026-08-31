namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphPaddingTests
{
    public NodeGraphPaddingTests() => ThemeManager.Initialize();

    internal static NodeGraph Canvas()
    {
        var graph = new NodeGraph { IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    internal static (GraphNode Node, Control Content) Card(NodeGraph graph, string id = "a", string label = "Hello")
    {
        var node = new GraphNode { Id = id, Label = label };
        graph.Nodes.Add(node);
        return (node, graph.HostFor(node)!.Children[0]);
    }

    private static int Pad => ThemeManager.Current.ContainerPadding;

    [Fact]
    public void ABuiltInCardIsItsContentPlusThePaddingOnEverySide()
    {
        var graph = Canvas();
        var (node, content) = Card(graph);
        var measured = content.Measure(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal((float)(measured.Width + Pad * 2), node.MeasuredWidth, 3);
        Assert.Equal((float)(measured.Height + Pad * 2), node.MeasuredHeight, 3);
    }

    [Fact]
    public void TheTemplateNoLongerCarriesItsOwnPaddingSoNothingIsInsetTwice()
    {
        var graph = Canvas();
        var (_, content) = Card(graph);

        Assert.Equal(Padding.Zero, content.Padding);
    }

    [Fact]
    public void TheContentIsArrangedInsideThePaddingRatherThanFillingTheBox()
    {
        var graph = Canvas();
        var (node, content) = Card(graph);

        Assert.Equal(Pad, content.X);
        Assert.Equal(Pad, content.Y);
        Assert.Equal((int)MathF.Round(node.EffectiveWidth) - Pad * 2, content.Width);
        Assert.Equal((int)MathF.Round(node.EffectiveHeight) - Pad * 2, content.Height);
    }

    [Fact]
    public void AConsumerTemplateKeepsMeasuringExactlyAsItDoesToday()
    {
        var graph = Canvas();
        graph.RegisterNodeType(
            "custom",
            _ => new Panel
            {
                Width = 140,
                Height = 70,
                IsVisualNode = true,
            }
        );
        var node = new GraphNode { Id = "c", Type = "custom" };
        graph.Nodes.Add(node);

        Assert.Equal(140f, node.MeasuredWidth, 3);
        Assert.Equal(70f, node.MeasuredHeight, 3);
        Assert.Equal(0, graph.HostFor(node)!.Children[0].X);
    }

    [Fact]
    public void AShapeKeepsItsGeometrysDefaultSize()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.Rectangle,
        };
        graph.Nodes.Add(node);

        Assert.Equal(120f, node.MeasuredWidth, 3);
        Assert.Equal(60f, node.MeasuredHeight, 3);
    }

    [Fact]
    public void ChromeNoneShrinksTheNodeToExactlyItsContent()
    {
        var graph = Canvas();
        var (node, content) = Card(graph);
        var measured = content.Measure(new Size(int.MaxValue, int.MaxValue));

        node.Chrome = NodeChrome.None;

        Assert.Equal((float)measured.Width, node.MeasuredWidth, 3);
        Assert.Equal((float)measured.Height, node.MeasuredHeight, 3);
    }

    [Fact]
    public void TheMinimumFloorsTheMeasurementWithoutTouchingTheResizeFloor()
    {
        var graph = Canvas();
        var (node, _) = Card(graph);

        graph.Options.Nodes.MinSize = new GraphSize(200f, 100f);

        Assert.Equal(200f, node.MeasuredWidth, 3);
        Assert.Equal(100f, node.MeasuredHeight, 3);
        Assert.Equal(20f, node.MinWidth, 3);
        Assert.Equal(20f, node.MinHeight, 3);
    }

    [Fact]
    public void AGraphWidePaddingChangeReMeasuresEveryNodeRatherThanOnlyRepainting()
    {
        var graph = Canvas();
        var (node, content) = Card(graph);
        var measured = content.Measure(new Size(int.MaxValue, int.MaxValue));

        graph.Options.Nodes.Padding = 4f;

        Assert.Equal((float)(measured.Width + 8), node.MeasuredWidth, 3);
    }

    [Fact]
    public void AnExplicitSizeStillOverrulesTheMeasurement()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "e",
            Label = "Hello",
            Width = 300f,
            Height = 120f,
        };
        graph.Nodes.Add(node);

        Assert.Equal(300f, node.EffectiveWidth, 3);
        Assert.Equal(120f, node.EffectiveHeight, 3);
        Assert.Equal(300 - Pad * 2, graph.HostFor(node)!.Children[0].Width);
    }

    [Fact]
    public void ALongerNameStillGrowsAnAutoSizedNode()
    {
        var graph = Canvas();
        var (node, _) = Card(graph);
        float before = node.MeasuredWidth;

        node.Label = "A considerably longer name than before";

        Assert.True(node.MeasuredWidth > before, $"expected the node to grow, was {before} and is {node.MeasuredWidth}");
    }
}
