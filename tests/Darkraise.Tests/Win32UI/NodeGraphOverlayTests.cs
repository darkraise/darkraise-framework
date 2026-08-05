namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphOverlayTests
{
    public NodeGraphOverlayTests() => ThemeManager.Initialize();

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
    public void TheOverlayStaysLastInChildrenAsNodesAreAdded()
    {
        var graph = Canvas();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Width = 50f,
                Height = 20f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                Width = 50f,
                Height = 20f,
            }
        );

        Assert.Same(graph.OverlayForTests, graph.Children[^1]);
    }

    [Fact]
    public void TheOverlayPaintsOnTop()
    {
        var graph = Canvas();

        Assert.True(graph.OverlayForTests.PaintOnTop);
    }

    [Fact]
    public void TheOverlayFillsTheCanvasAndDoesNotScaleWithZoom()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(120f, 80f, 2.5f));

        var overlay = graph.OverlayForTests;
        Assert.Equal(0, overlay.X);
        Assert.Equal(0, overlay.Y);
        Assert.Equal(graph.Width, overlay.Width);
        Assert.Equal(graph.Height, overlay.Height);
    }
}
